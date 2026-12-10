using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using PubNet.SDK.Abstractions;
using PubNet.SDK.Exceptions;
using PubNet.SDK.Generated;
using PubNet.SDK.Generated.Authentication.Self;
using PubNet.SDK.Generated.Models;

namespace PubNet.SDK.Services;

internal sealed class ApiAuthenticationService(
	PubNetApiClient apiClient,
	ILoginTokenStorage loginTokenStorage,
	ILogger<ApiAuthenticationService> logger
) : IAuthenticationService
{
	private AuthorDto? _self;

	public async Task<bool> GetRegistrationsEnabledAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			return await apiClient.Authentication.RegistrationsEnabled.GetAsync(cancellationToken: cancellationToken) ??
				throw new UnexpectedResponseException("Unable to deserialize registrations enabled response");
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task<bool> IsAuthenticatedAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			return await loginTokenStorage.GetTokenAsync(cancellationToken) is not null;
		}
		catch (Exception e) when (e is not OperationCanceledException)
		{
			// callers treat this as a predicate and use it to decide what to render, so an unreadable store
			// has to answer "not authenticated" rather than throw. Log it, because otherwise a broken token
			// store looks exactly like a logged out user.
			logger.LogWarning(e, "Unable to read the login token, treating the caller as unauthenticated");

			return false;
		}
	}

	public async Task<JsonWebTokenResponseDto> LoginAsync(string email, string password,
		CancellationToken cancellationToken = default)
	{
		var request = new LoginRequestDto
		{
			Email = email,
			Password = password,
		};

		try
		{
			var response =
				await apiClient.Authentication.Login.PostAsync(request, cancellationToken: cancellationToken);

			return response ?? throw new UnexpectedResponseException("Unable to deserialize login response");
		}
		catch (EmailNotFoundErrorDto e)
		{
			throw new InvalidLoginCredentialsException($"E-mail not found: {email}", e);
		}
		catch (InvalidPasswordErrorDto e)
		{
			throw new InvalidLoginCredentialsException("Wrong password", e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
	{
		var request = new ForgotPasswordRequestDto
		{
			Email = email,
		};

		try
		{
			await apiClient.Authentication.ForgotPassword.PostAsync(request, cancellationToken: cancellationToken);
		}
		catch (EmailNotFoundErrorDto e)
		{
			throw new EmailNotFoundException(email, e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task ResetPasswordAsync(string token, string password, CancellationToken cancellationToken = default)
	{
		var request = new ResetPasswordRequestDto
		{
			Token = token,
			Password = password,
		};

		try
		{
			await apiClient.Authentication.ResetPassword.PostAsync(request, cancellationToken: cancellationToken);
		}
		catch (InvalidPasswordResetTokenErrorDto e)
		{
			throw new InvalidPasswordResetTokenException(e);
		}
		catch (InvalidPasswordErrorDto e)
		{
			throw new InvalidPasswordException(e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task LogoutAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			await loginTokenStorage.DeleteTokenAsync(cancellationToken);
		}
		finally
		{
			InvalidateSelf();
		}
	}

	public void InvalidateSelf()
	{
		_self = null;
	}

	public async Task<AuthorDto> RegisterAsync(string email, string name, string password, string username,
		string? website = null, CancellationToken cancellationToken = default)
	{
		var request = new RegisterRequestDto
		{
			Email = email,
			Name = name,
			Password = password,
			Username = username,
			Website = website,
		};

		try
		{
			var response =
				await apiClient.Authentication.Register.PostAsync(request, cancellationToken: cancellationToken);

			return response ?? throw new UnexpectedResponseException("Unable to deserialize register response");
		}
		catch (MissingRegistrationDataErrorDto e)
		{
			throw new MissingRegistrationDataException(e);
		}
		catch (RegistrationsDisabledErrorDto e)
		{
			throw new RegistrationsDisabledException(e);
		}
		catch (UsernameAlreadyInUseErrorDto e)
		{
			throw new UsernameAlreadyRegisteredException(username, e);
		}
		catch (EmailAlreadyInUseErrorDto e)
		{
			throw new EmailAlreadyRegisteredException(email, e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task<AuthorDto> GetSelfAsync(bool forceLoad = false, CancellationToken cancellationToken = default)
	{
		if (!await IsAuthenticatedAsync(cancellationToken))
			throw new AuthenticationRequiredException("Not authenticated");

		if (!forceLoad && _self is not null)
			return _self;

		try
		{
			var maybeAuthor = await apiClient.Authentication.Self.GetAsync(cancellationToken: cancellationToken);

			return _self = maybeAuthor ??
				throw new UnexpectedResponseException("Failed to deserialize self response");
		}
		catch (AuthorDto401Error e)
		{
			// token probably expired
			await LogoutAsync(CancellationToken.None);

			throw new AuthenticationRequiredException("Not authenticated", e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task ChangePasswordAsync(
		string currentPassword,
		string newPassword,
		CancellationToken cancellationToken = default)
	{
		var request = new ChangePasswordRequestDto
		{
			OldPassword = currentPassword,
			NewPassword = newPassword,
		};

		try
		{
			await apiClient.Authentication.ChangePassword.PostAsync(
				request,
				cancellationToken: cancellationToken);
		}
		catch (InvalidPasswordErrorDto e)
		{
			throw new InvalidPasswordException(e);
		}
		catch (InvalidNewPasswordErrorDto e)
		{
			throw new InvalidNewPasswordException(e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}
}
