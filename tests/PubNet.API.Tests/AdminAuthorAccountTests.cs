using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PubNet.API.Controllers;
using PubNet.API.DTO.Admin;
using PubNet.API.Interfaces;
using PubNet.API.Services;
using PubNet.Database.Models;

namespace PubNet.API.Tests;

public class AdminAuthorAccountTests
{
	private static readonly IOptions<FrontendOptions> Frontend =
		Options.Create(new FrontendOptions { BaseUrl = "https://pubnet.example.test" });

	[TestCase(true)]
	[TestCase(false)]
	public async Task CreateAccountReturnsTheSameOneTimeLinkEvenWhenMailFails(bool mailWorks)
	{
		using var env = new TestEnvironment();
		env.Configuration["OpenRegistration"] = "false";
		var registration = new AuthorRegistrationService(env.Db, env.Passwords);
		var mail = new Mock<INotificationService>(MockBehavior.Strict);
		string? mailedToken = null;
		mail.Setup(m => m.SendPasswordResetNotificationAsync(It.IsAny<Author>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.Callback<Author, string, CancellationToken>((_, token, _) => mailedToken = token)
			.Returns(() => mailWorks ? Task.CompletedTask : Task.FromException(new InvalidOperationException("Mail unavailable")));

		var response = await Controller(env).CreateAuthorAsync(new("new-user", "New User", "new@example.test", "https://example.test"),
			registration, env.PasswordResets, mail.Object, Frontend);

		var result = (response as CreatedAtActionResult)?.Value as AdminAuthorPasswordLinkDto;
		Assert.That(result, Is.Not.Null);
		Assert.That(result!.EmailSent, Is.EqualTo(mailWorks));
		Assert.That(result.Url, Is.EqualTo($"https://pubnet.example.test/reset-password?token={mailedToken}"));
		Assert.That(env.Configuration["OpenRegistration"], Is.EqualTo("false"));
		Assert.That(await env.GetSettingAsync("OpenRegistration"), Is.Null);

		var author = env.Db.Authors.Single();
		Assert.That(author.Role, Is.EqualTo(Role.Default));
		Assert.That(author.PasswordHash, Is.Null);
		Assert.That(await env.Passwords.IsValid(env.Db, author, "initial-password"), Is.False);
		Assert.That(await env.PasswordResets.ResetPasswordAsync(mailedToken!, "new-password"), Is.SameAs(author));
		Assert.That(await env.Passwords.IsValid(env.Db, author, "new-password"), Is.True);
		await Assert.ThrowsAsync<InvalidPasswordResetTokenException>(() => env.PasswordResets.ResetPasswordAsync(mailedToken!, "again"));
	}

	[Test]
	public async Task ResetLinksCannotBeIssuedForAdminsOrRedeemedAfterPromotion()
	{
		using var env = new TestEnvironment();
		var author = await env.AddAuthorAsync("author", Role.Default);
		var admin = await env.AddAuthorAsync("admin", Role.Admin);
		var controller = Controller(env);

		var forbidden = await controller.CreateAuthorPasswordResetLinkAsync(admin.UserName!, env.PasswordResets, Frontend);
		Assert.That((forbidden as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
		Assert.That(env.Db.PasswordResetTokens, Is.Empty);

		var created = await controller.CreateAuthorPasswordResetLinkAsync(author.UserName!, env.PasswordResets, Frontend);
		var link = (created as OkObjectResult)?.Value as AdminAuthorPasswordLinkDto;
		Assert.That(link, Is.Not.Null);

		var token = new Uri(link!.Url).Query["?token=".Length..];
		await env.Roles.SetRoleAsync(author, Role.Admin);
		await Assert.ThrowsAsync<InvalidPasswordResetTokenException>(() => env.PasswordResets.ResetPasswordAsync(token, "forbidden"));

		var selfServiceToken = await env.PasswordResets.GenerateTokenAsync(author);
		Assert.That(await env.PasswordResets.ResetPasswordAsync(selfServiceToken, "my-new-password"), Is.SameAs(author));
	}

	private static AdminController Controller(TestEnvironment env) =>
		new(env.Settings, env.Roles, env.Db, NullLogger<AdminController>.Instance);
}
