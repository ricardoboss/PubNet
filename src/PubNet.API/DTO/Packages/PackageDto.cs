using System.Text.Json.Serialization;
using JetBrains.Annotations;
using PubNet.API.DTO.Authors;
using PubNet.API.Services;
using Semver;
using PubNet.Database.Models;

namespace PubNet.API.DTO.Packages;

[PublicAPI]
public class PackageDto
{
	public string Name { get; init; } = null!;

	public List<PackageVersionDto>? Versions { get; init; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool IsDiscontinued { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public string? ReplacedBy { get; init; }

	public PackageVersionDto? Latest { get; init; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public AuthorDto? Author { get; init; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Mirrored { get; set; }

	public static PackageDto FromPackage(Package package) => FromPackage(package, null, false);

	public static PackageDto FromPackage(Package package, PackageDto? upstream, bool applyUpstreamOverrides)
	{
		var upstreamVersions = upstream?.Versions;
		var versions = new List<PackageVersionDto>();
		foreach (var version in package.Versions)
		{
			if (!applyUpstreamOverrides || version.UseUpstream is not true)
			{
				versions.Add(PackageVersionDto.FromPackageVersion(version));
				continue;
			}

			var candidate = upstreamVersions?.Find(v => v.Version == version.Version &&
				v.PubSpec?.Name == package.Name);
			if (UpstreamVersionSelection.Select(true, candidate is not null, true) == PackageVersionSource.Upstream &&
				candidate is not null)
			{
				candidate.Mirrored = true;
				versions.Add(candidate);
			}
		}

		var latestDto = package.Latest is null ? null : applyUpstreamOverrides
			? versions.Find(v => v.Version == package.Latest.Version)
			: PackageVersionDto.FromPackageVersion(package.Latest);
		if (applyUpstreamOverrides && package.Latest is not null &&
			(latestDto is null || latestDto is { Mirrored: true, Retracted: true }))
		{
			latestDto = null;
			SemVersion? latestSemVer = null;
			foreach (var version in versions)
			{
				if (version.Retracted || !SemVersion.TryParse(version.Version, SemVersionStyles.Any, out var semVer))
					continue;

				if (latestSemVer is not null && semVer.ComparePrecedenceTo(latestSemVer) <= 0)
					continue;

				latestSemVer = semVer;
				latestDto = version;
			}
		}

		var authorDto = AuthorDto.FromAuthor(package.Author, true);

		return new()
		{
			Name = package.Name,
			Versions = versions,
			IsDiscontinued = package.IsDiscontinued,
			ReplacedBy = package.ReplacedBy,
			Latest = latestDto,
			Author = authorDto,
			Mirrored = false,
		};
	}
}
