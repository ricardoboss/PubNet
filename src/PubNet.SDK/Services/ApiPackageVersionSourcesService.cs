using Microsoft.Kiota.Abstractions;
using PubNet.SDK.Abstractions;
using PubNet.SDK.Exceptions;
using PubNet.SDK.Generated;
using PubNet.SDK.Generated.Models;

namespace PubNet.SDK.Services;

internal sealed class ApiPackageVersionSourcesService(PubNetApiClient apiClient) : IPackageVersionSourcesService
{
	public async Task EnableLocalPatchesAsync(string package, CancellationToken cancellationToken = default)
	{
		try
		{
			await apiClient.Packages[package].LocalPatches.PostAsync(cancellationToken: cancellationToken);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task<IReadOnlyList<PackageVersionSourceDto>> GetAsync(string package,
		CancellationToken cancellationToken = default)
	{
		try
		{
			var value = await apiClient.Packages[package].VersionSources.GetAsync(cancellationToken: cancellationToken);
			return value?.Versions ?? [];
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}

	public async Task SetAsync(string package, string version, bool useUpstream, string? expectedUpstreamSha256,
		CancellationToken cancellationToken = default)
	{
		try
		{
			await apiClient.Packages[package].Versions[version].Source.PatchAsync(new SetPackageVersionSourceDto
			{
				UseUpstream = useUpstream,
				ExpectedUpstreamSha256 = expectedUpstreamSha256,
			}, cancellationToken: cancellationToken);
		}
		catch (ApiException e)
		{
			throw new UnexpectedResponseException(e);
		}
	}
}
