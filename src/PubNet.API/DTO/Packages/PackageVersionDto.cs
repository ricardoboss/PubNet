using System.Text.Json.Serialization;
using JetBrains.Annotations;
using PubNet.Database.Models;

namespace PubNet.API.DTO.Packages;

[PublicAPI]
public class PackageVersionDto
{
	public string Version { get; init; } = null!;

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Retracted { get; set; }

	[JsonPropertyName("archive_url")]
	public string ArchiveUrl { get; init; } = null!;

	[JsonPropertyName("archive_sha256")]
	public string ArchiveSha256 { get; init; } = null!;

	public DateTimeOffset Published { get; init; }

	/// <summary>Publication date of the other archive when both sources have this exact version.</summary>
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public DateTimeOffset? AlternatePublished { get; private set; }

	internal PackageVersionDto WithAlternatePublication(DateTimeOffset published, bool mirrored)
	{
		var copy = (PackageVersionDto)MemberwiseClone();
		copy.AlternatePublished = published;
		copy.Mirrored = mirrored;
		return copy;
	}

	[JsonPropertyName("pubspec")]
	public PubSpec PubSpec { get; init; } = null!;

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public bool Mirrored { get; set; }

	public static PackageVersionDto FromPackageVersion(PackageVersion version)
	{
		return new()
		{
			Version = version.Version,
			Retracted = version.Retracted,
			ArchiveUrl = version.ArchiveUrl,
			ArchiveSha256 = version.ArchiveSha256.ToLowerInvariant(),
			Published = version.PublishedAtUtc,
			PubSpec = version.PubSpec,
			Mirrored = false,
		};
	}
}
