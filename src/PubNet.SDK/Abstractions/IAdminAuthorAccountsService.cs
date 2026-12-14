using PubNet.SDK.Generated.Models;

namespace PubNet.SDK.Abstractions;

public interface IAdminAuthorAccountsService
{
	Task<AdminAuthorPasswordLinkDto> CreateAsync(CreateAdminAuthorRequestDto author,
		CancellationToken cancellationToken = default);

	Task<AdminAuthorPasswordLinkDto> CreatePasswordResetLinkAsync(string username,
		CancellationToken cancellationToken = default);
}
