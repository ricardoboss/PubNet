using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PubNet.API.DTO.Authentication.Errors;
using PubNet.API.Authorization;
using PubNet.API.DTO.Admin;
using PubNet.API.DTO.Authors;
using PubNet.API.DTO.Authors.Errors;
using PubNet.API.DTO.Settings;
using PubNet.API.DTO.Settings.Errors;
using PubNet.API.Interfaces;
using PubNet.API.Services;
using PubNet.Database;
using PubNet.Database.Models;

namespace PubNet.API.Controllers;

/// <summary>
/// Configures the instance and manages its authors. Packages are managed through the regular
/// <see cref="PackagesController"/> endpoints, which accept admins for packages they do not own.
/// </summary>
[ApiController]
[Route("admin")]
[Authorize(Policies.Admin)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public class AdminController(
	ISettingsService settingsService,
	IAuthorRoleService authorRoleService,
	PubNetContext db,
	ILogger<AdminController> logger
) : BaseController
{
	[HttpGet("settings")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(IEnumerable<SettingDescriptorDto>))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public IReadOnlyList<SettingDescriptorDto> GetSettings()
	{
		return settingsService.GetAll();
	}

	[HttpPatch("settings")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status490UnknownSetting, Type = typeof(UnknownSettingErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status491InvalidSettingValue, Type = typeof(InvalidSettingValueErrorDto))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<IActionResult> UpdateSettingsAsync([FromBody] UpdateSettingsRequestDto dto,
		CancellationToken cancellationToken = default)
	{
		try
		{
			await settingsService.ApplyAsync(dto.Settings, cancellationToken);
		}
		catch (UnknownSettingException e)
		{
			return Error<UnknownSettingErrorDto>(PubNetStatusCodes.Status490UnknownSetting,
				$"'{e.Key}' is not a configurable setting");
		}
		catch (InvalidSettingValueException e)
		{
			return Error<InvalidSettingValueErrorDto>(PubNetStatusCodes.Status491InvalidSettingValue,
				$"The value for '{e.Key}' is invalid: {e.Reason}");
		}

		return NoContent();
	}

	[HttpGet("authors")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(AdminAuthorsResponseDto))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<AdminAuthorsResponseDto> GetAuthorsAsync(CancellationToken cancellationToken = default)
	{
		var authors = await db.Authors
			.OrderByDescending(a => a.RegisteredAtUtc)
			.ToListAsync(cancellationToken);

		return new(authors.Select(a => AuthorDto.FromAuthor(a, true, true)!));
	}

	[HttpPost("authors")]
	[ProducesResponseType(StatusCodes.Status201Created, Type = typeof(AdminAuthorPasswordLinkDto))]
	[ProducesResponseType(PubNetStatusCodes.Status400BadRequest, Type = typeof(MissingRegistrationDataErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status463UsernameAlreadyInUse, Type = typeof(UsernameAlreadyInUseErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status464EmailAlreadyInUse, Type = typeof(EmailAlreadyInUseErrorDto))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<IActionResult> CreateAuthorAsync(CreateAdminAuthorRequestDto dto,
		[FromServices] IAuthorRegistrationService registration,
		[FromServices] IPasswordResetService passwordResets,
		[FromServices] INotificationService notifications,
		[FromServices] IOptions<FrontendOptions> frontendOptions,
		CancellationToken cancellationToken = default)
	{
		Author author;
		string token;
		await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
		{
			try
			{
				author = await registration.RegisterWithoutPasswordAsync(new()
				{
					Username = dto.Username,
					Name = dto.Name,
					Email = dto.Email,
					Website = dto.Website,
				}, cancellationToken);
			}
			catch (AuthorRegistrationException e)
			{
				return RegistrationError(e);
			}

			token = await passwordResets.GenerateAdminIssuedTokenAsync(author, cancellationToken);
			await transaction.CommitAsync(cancellationToken);
		}

		var emailSent = true;
		try
		{
			await notifications.SendPasswordResetNotificationAsync(author, token, cancellationToken);
		}
		catch (Exception)
		{
			emailSent = false;
			logger.LogWarning("Unable to send account setup email for author {AuthorId}", author.Id);
		}

		return CreatedAtAction("Get", "Authors", new { username = author.UserName },
			PasswordLink(frontendOptions.Value, token, emailSent));
	}

	[HttpPost("authors/{username}/password-reset-link")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(AdminAuthorPasswordLinkDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(AuthorNotFoundErrorDto))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	public async Task<IActionResult> CreateAuthorPasswordResetLinkAsync(string username,
		[FromServices] IPasswordResetService passwordResets,
		[FromServices] IOptions<FrontendOptions> frontendOptions,
		CancellationToken cancellationToken = default)
	{
		var author = await db.Authors.FirstOrDefaultAsync(a => a.UserName == username, cancellationToken);
		if (author is null)
			return Error<AuthorNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, "Author not found: " + username);

		if (author.Role == Role.Admin)
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden,
				"Reset links cannot be generated for administrators.");

		var token = await passwordResets.GenerateAdminIssuedTokenAsync(author, cancellationToken);
		return Ok(PasswordLink(frontendOptions.Value, token, emailSent: false));
	}

	private static AdminAuthorPasswordLinkDto PasswordLink(FrontendOptions frontend, string token, bool emailSent) =>
		new(new Uri(new Uri(frontend.BaseUrl), $"/reset-password?token={Uri.EscapeDataString(token)}").AbsoluteUri,
			emailSent);

	[HttpPost("authors/{username}/role")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(AuthorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(AuthorNotFoundErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status480LastAdmin, Type = typeof(LastAdminErrorDto))]
	[ProducesResponseType(StatusCodes.Status401Unauthorized)]
	[ProducesResponseType(StatusCodes.Status403Forbidden)]
	public async Task<IActionResult> SetRoleAsync(string username, [FromBody] SetAuthorRoleRequestDto dto,
		CancellationToken cancellationToken = default)
	{
		var author = await db.Authors.FirstOrDefaultAsync(a => a.UserName == username, cancellationToken);
		if (author is null)
			return Error<AuthorNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				"Author not found: " + username);

		try
		{
			await authorRoleService.SetRoleAsync(author, dto.IsAdmin == true ? Role.Admin : Role.Default, cancellationToken);
		}
		catch (LastAdminException)
		{
			logger.LogWarning("Refused to demote {Username} (author {AuthorId}), who is the last admin",
				author.UserName, author.Id);

			return Error<LastAdminErrorDto>(PubNetStatusCodes.Status480LastAdmin);
		}

		return Ok(AuthorDto.FromAuthor(author, true, true));
	}
}
