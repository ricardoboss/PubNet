using JetBrains.Annotations;

namespace PubNet.API.DTO.Packages;

[PublicAPI]
public record PackageVersionSourcesDto(List<PackageVersionSourceDto> Versions);

[PublicAPI]
public record PackageVersionSourceDto(string Version, bool UseUpstream, string LocalSha256, string? UpstreamSha256);

[PublicAPI]
public record SetPackageVersionSourceDto(bool UseUpstream, string? ExpectedUpstreamSha256);
