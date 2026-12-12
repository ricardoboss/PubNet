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

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool LocalPatchesEnabled { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool HasLocalAndUpstreamVersions { get; init; }

	public static PackageDto FromPackage(Package package) => FromPackage(package, null, false);

	public static PackageDto FromPackage(Package package, PackageDto? upstream, bool applyUpstreamOverrides)
	{
		var upstreamVersions = upstream?.Versions;
		var versions = new List<PackageVersionDto>();
		foreach (var version in package.Versions)
		{
			var candidate = applyUpstreamOverrides
				? upstreamVersions?.Find(v => v.Version == version.Version && v.PubSpec?.Name == package.Name)
				: null;
			if (!applyUpstreamOverrides || version.UseUpstream is not true)
			{
				var local = PackageVersionDto.FromPackageVersion(version);
				versions.Add(candidate is null ? local : local.WithAlternatePublication(candidate.Published, mirrored: false));
			}
			else if (candidate is not null)
			{
				versions.Add(candidate.WithAlternatePublication(version.PublishedAtUtc, mirrored: true));
			}
		}

		if (applyUpstreamOverrides && upstreamVersions is not null)
		{
			var localNumbers = package.Versions.Select(v => v.Version).ToHashSet(StringComparer.Ordinal);
			foreach (var candidate in upstreamVersions.Where(v => !localNumbers.Contains(v.Version) &&
				         v.PubSpec?.Name == package.Name).DistinctBy(v => v.Version))
			{
				candidate.Mirrored = true;
				versions.Add(candidate);
			}
		}

		var latestDto = package.Latest is null ? null : applyUpstreamOverrides
			? versions.Find(v => v.Version == package.Latest.Version)
			: PackageVersionDto.FromPackageVersion(package.Latest);
		if (applyUpstreamOverrides)
		{
			latestDto = null;
			SemVersion? latestSemVer = null;
			foreach (var version in versions)
			{
				if (version.Retracted || !SemVersion.TryParse(version.Version, SemVersionStyles.Any, out var semVer))
					continue;

				if (latestSemVer is not null)
				{
					// Prefer a stable release when one exists, then use semantic version precedence.
					if ((!latestSemVer.IsPrerelease && semVer.IsPrerelease) ||
						(latestSemVer.IsPrerelease == semVer.IsPrerelease && semVer.ComparePrecedenceTo(latestSemVer) <= 0))
						continue;
				}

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
			LocalPatchesEnabled = applyUpstreamOverrides,
			HasLocalAndUpstreamVersions = versions.Any(v => v.Mirrored) && versions.Any(v => !v.Mirrored),
		};
	}
}
