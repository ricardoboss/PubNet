using PubNet.SDK.Generated.Models;

namespace PubNet.SDK.Abstractions;

public interface IPackageVersionSourcesService
{
	Task EnableLocalPatchesAsync(string package, CancellationToken cancellationToken = default);

	Task DisableLocalPatchesAsync(string package, CancellationToken cancellationToken = default);

	Task<IReadOnlyList<PackageVersionSourceDto>> GetAsync(string package, CancellationToken cancellationToken = default);

	Task SetAsync(string package, string version, bool useUpstream, string? expectedUpstreamSha256,
		CancellationToken cancellationToken = default);
}
