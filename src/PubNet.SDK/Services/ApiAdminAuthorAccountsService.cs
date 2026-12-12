using Microsoft.Kiota.Abstractions;
using PubNet.SDK.Abstractions;
using PubNet.SDK.Exceptions;
using PubNet.SDK.Generated;
using PubNet.SDK.Generated.Models;

namespace PubNet.SDK.Services;

internal sealed class ApiAdminAuthorAccountsService(PubNetApiClient apiClient) : IAdminAuthorAccountsService
{
	public async Task<AdminAuthorPasswordLinkDto> CreateAsync(CreateAdminAuthorRequestDto author,
		CancellationToken cancellationToken = default)
	{
		try
		{
			var result = await apiClient.Admin.Authors.PostAsync(author, cancellationToken: cancellationToken);
			return result ?? throw new PubNetSdkException("PubNet did not return an account setup link.");
		}
		catch (UsernameAlreadyInUseErrorDto e)
		{
			throw new UsernameAlreadyRegisteredException(author.Username!, e);
		}
		catch (EmailAlreadyInUseErrorDto e)
		{
			throw new EmailAlreadyRegisteredException(author.Email!, e);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task<AdminAuthorPasswordLinkDto> CreatePasswordResetLinkAsync(string username,
		CancellationToken cancellationToken = default)
	{
		try
		{
			var result = await apiClient.Admin.Authors[username].PasswordResetLink
				.PostAsync(cancellationToken: cancellationToken);
			return result ?? throw new PubNetSdkException("PubNet did not return a password reset link.");
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}
}
