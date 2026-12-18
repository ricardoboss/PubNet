using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using PubNet.API.DTO.Authentication.Errors;
using PubNet.API.DTO.Packages;
using PubNet.API.DTO.Packages.Errors;
using PubNet.API.Extensions;
using PubNet.API.Interfaces;
using PubNet.API.Services;
using PubNet.Common.Extensions;
using PubNet.Common.Interfaces;
using PubNet.Database;
using PubNet.Database.Models;

namespace PubNet.API.Controllers;

[Authorize]
[ApiController]
[Route("packages")]
public class PackagesController(
	ILogger<PackagesController> logger,
	PubNetContext db,
	IPackageStorageProvider storageProvider,
	PubDevPackageProvider pubDevPackageProvider
) : BaseController
{
	private readonly FileExtensionContentTypeProvider _fileTypeProvider = new()
	{
		Mappings =
		{
			["dart"] = "text/plain",
		},
	};

	[HttpGet("")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(SearchPackagesResponseDto))]
	[ProducesResponseType(PubNetStatusCodes.Status400BadRequest, Type = typeof(InvalidQueryErrorDto))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public IActionResult Get([FromQuery] string? q = null, [FromQuery] long? before = null,
		[FromQuery] int? limit = null, [FromQuery] string? search = null)
	{
		const int maxLimit = 1000;

		IQueryable<Package> packages = db.Packages.OrderByDescending(p => p.Latest!.PublishedAtUtc);

		if (q != null) packages = packages.Where(p => p.Name.StartsWith(q));
		if (search is not null) packages = ApplyKeywordSearch(packages, search);

		if (before.HasValue)
		{
			if (!limit.HasValue)
				return Error<InvalidQueryErrorDto>(PubNetStatusCodes.Status400BadRequest,
					"When before is set, a limit must also be set");

			var publishedAtUpperLimit = DateTimeOffset.FromUnixTimeMilliseconds(before.Value);

			packages = packages.Where(p => p.Latest!.PublishedAtUtc < publishedAtUpperLimit);
		}

		if (limit.HasValue)
		{
			var resultLimit = Math.Min(limit.Value, maxLimit);

			packages = packages.Take(resultLimit);
		}

		return Ok(new SearchPackagesResponseDto(packages.Include(p => p.Author).ToList().Select(p =>
			new SearchResultPackageDto(p.Name, p.ReplacedBy, p.IsDiscontinued, p.Author?.UserName, p.Latest?.Version,
				p.Latest?.PublishedAtUtc))));
	}

	internal static IQueryable<Package> ApplyKeywordSearch(IQueryable<Package> packages, string search)
	{
		foreach (var keyword in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
		{
			var escaped = keyword.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
			var pattern = $"%{escaped}%";
			packages = packages.Where(p => EF.Functions.ILike(p.Name, pattern, @"\") ||
				(p.Latest != null && p.Latest.PubSpec.Description != null &&
				 EF.Functions.ILike(p.Latest.PubSpec.Description, pattern, @"\")));
		}

		return packages;
	}

	[HttpGet("{name}")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PackageDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageNotFoundErrorDto))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetByName(string name, [FromQuery] bool includeAuthor = false,
		CancellationToken cancellationToken = default)
	{
		var packageQuery = db.Packages
			.Include(p => p.Versions)
			.Where(p => p.Name == name);

		if (includeAuthor)
			packageQuery = packageQuery.Include(p => p.Author);

		var package = await packageQuery.FirstOrDefaultAsync(cancellationToken);

		PackageDto dto;
		if (package is not null)
		{
			if (await LocalPatchesEnabledAsync(name, cancellationToken))
			{
				var upstream = await pubDevPackageProvider.TryGetPackage(name, cancellationToken, useCache: false);
				dto = PackageDto.FromPackage(package, upstream, applyUpstreamOverrides: true);
			}
			else
			{
				dto = PackageDto.FromPackage(package);
			}
		}
		else
		{
			var pubDevPackage = await pubDevPackageProvider.TryGetPackage(name, cancellationToken);
			if (pubDevPackage is null)
				return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					"Package not found: " + name);

			dto = pubDevPackage;
			dto.LocalPatchesEnabled = await LocalPatchesEnabledAsync(name, cancellationToken);
		}

		return Ok(dto);
	}

	private Task<bool> LocalPatchesEnabledAsync(string name, CancellationToken token)
	{
		return db.LocalPatchPackages.AnyAsync(p => p.Name == name, token);
	}

	[HttpPost("{name}/local-patches")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status400BadRequest, Type = typeof(InvalidQueryErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageNotFoundErrorDto))]
	public async Task<IActionResult> EnableLocalPatches(string name, [FromServices] ApplicationRequestContext context,
		CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);
		if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[a-z][a-z0-9_]*\z"))
			return Error<InvalidQueryErrorDto>(PubNetStatusCodes.Status400BadRequest, "Invalid package name.");

		var local = await db.Packages.FirstOrDefaultAsync(p => p.Name == name, cancellationToken);
		if (local is not null && !author.CanManage(local))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		if (await LocalPatchesEnabledAsync(name, cancellationToken))
			return NoContent();

		var upstream = await pubDevPackageProvider.TryGetPackage(name, cancellationToken, useCache: false);
		if (upstream?.Name != name)
			return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"The configured upstream does not serve {name}.");

		var link = new LocalPatchPackage { Name = name };
		db.LocalPatchPackages.Add(link);
		try
		{
			await db.SaveChangesAsync(cancellationToken);
		}
		catch (DbUpdateException)
		{
			db.Entry(link).State = EntityState.Detached;
			if (!await LocalPatchesEnabledAsync(name, cancellationToken))
				throw;
		}

		return NoContent();
	}

	[HttpDelete("{name}/local-patches")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	public async Task<IActionResult> DisableLocalPatches(string name, [FromServices] ApplicationRequestContext context,
		CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		var link = await db.LocalPatchPackages.FindAsync([name], cancellationToken);
		if (link is null)
			return NoContent();

		var package = await db.Packages
			.Include(p => p.Versions)
			.FirstOrDefaultAsync(p => p.Name == name, cancellationToken);

		if (package is not null && !author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		db.LocalPatchPackages.Remove(link);
		if (package is null)
			await db.SaveChangesAsync(cancellationToken);
		else
			await DeleteLocalPackageRecordsAsync(package, cancellationToken);

		await transaction.CommitAsync(cancellationToken);

		if (package is not null)
			await DeleteLocalPackageStorageAsync(name, cancellationToken);

		return NoContent();
	}

	[HttpPatch("{name}/discontinue")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PackageDto))]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageNotFoundErrorDto))]
	public async Task<IActionResult> DiscontinueByName(string name, [FromBody] SetDiscontinuedDto dto,
		[FromServices] ApplicationRequestContext context, CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		var package = await db.Packages
			.Where(p => p.Name == name)
			.Include(p => p.Versions)
			.FirstOrDefaultAsync(cancellationToken);

		if (package is null)
			return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, "Package not found: " + name);

		if (!author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		package.IsDiscontinued = true;
		package.ReplacedBy = dto.Replacement;

		await db.SaveChangesAsync(cancellationToken);
		await db.Entry(package).ReloadAsync(cancellationToken);

		return Ok(PackageDto.FromPackage(package));
	}

	[HttpDelete("{name}")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageNotFoundErrorDto))]
	public async Task<IActionResult> DeleteByName(string name, [FromServices] ApplicationRequestContext context,
		CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		var package = await db.Packages
			.Where(p => p.Name == name)
			.Include(p => p.Versions)
			.FirstOrDefaultAsync(cancellationToken);

		if (package is null)
			return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, "Package not found: " + name);

		if (!author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		await DeleteLocalPackageRecordsAsync(package, cancellationToken);
		await DeleteLocalPackageStorageAsync(name, cancellationToken);

		return NoContent();
	}

	private async Task DeleteLocalPackageRecordsAsync(Package package, CancellationToken cancellationToken)
	{
		// Clear the latest-version reference before deleting versions. Their analyses cascade.
		package.Latest = null;
		await db.SaveChangesAsync(cancellationToken);

		db.PackageVersions.RemoveRange(package.Versions);
		db.Packages.Remove(package);
		await db.SaveChangesAsync(cancellationToken);
	}

	private async Task DeleteLocalPackageStorageAsync(string name, CancellationToken cancellationToken)
	{
		try
		{
			await storageProvider.DeletePackageAsync(name, cancellationToken);
		}
		catch (Exception e)
		{
			logger.LogError(e, "Failed to delete package from storage");
		}
	}


	[HttpGet("{name}/versions/{version}")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PackageVersionDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageVersionNotFoundErrorDto))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetVersion(string name, string version,
		CancellationToken cancellationToken = default)
	{
		var package = await db.Packages
			.Where(p => p.Name == name)
			.Include(p => p.Versions)
			.Include(nameof(Package.Versions) + "." + nameof(PackageVersion.Analysis))
			.FirstOrDefaultAsync(cancellationToken);

		PackageVersionDto dto;
		if (package is null)
		{
			var pubDevPackageVersion = await pubDevPackageProvider.TryGetVersion(name, version, cancellationToken);
			if (pubDevPackageVersion is null)
				return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					"Package not found: " + name);

			dto = pubDevPackageVersion;
		}
		else
		{
			var packageVersion = package.Versions.FirstOrDefault(v => v.Version == version);
			if (packageVersion is null && !await LocalPatchesEnabledAsync(name, cancellationToken))
				return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					$"Package version not found: {name} {version}");

			if (packageVersion is null || packageVersion.UseUpstream is true)
			{
				var upstream = await GetExactUpstreamVersion(name, version, cancellationToken);
				if (upstream is null)
					return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
						$"Selected upstream version unavailable: {name} {version}");

				dto = upstream;
			}
			else
			{
				dto = PackageVersionDto.FromPackageVersion(packageVersion);
			}
		}

		Response.Headers.ContentType = "application/vnd.pub.v2+json";
		return Ok(dto);
	}

	private async Task<PackageVersionDto?> GetExactUpstreamVersion(string name, string version, CancellationToken token)
	{
		var upstream = await pubDevPackageProvider.TryGetVersion(name, version, token);
		return upstream is not null && upstream.Version == version && upstream.PubSpec?.Name == name
			? upstream
			: null;
	}

	[HttpGet("{name}/versions/{version}/analysis")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PackageVersionAnalysisDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageVersionNotFoundErrorDto))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetVersionAnalysis(string name, string version,
		[FromQuery] bool includeReadme = false, CancellationToken cancellationToken = default)
	{
		var package = await db.Packages
			.Where(p => p.Name == name)
			.Include(p => p.Versions)
			.Include(nameof(Package.Versions) + "." + nameof(PackageVersion.Analysis))
			.FirstOrDefaultAsync(cancellationToken);

		var localVersion = package?.Versions.FirstOrDefault(v => v.Version == version);
		var packageVersionAnalysis = localVersion?.UseUpstream is true ? null : localVersion?.Analysis;
		if (packageVersionAnalysis is null)
			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				"Package, version or analysis not found: " + name + " version " + version);

		return Ok(PackageVersionAnalysisDto.FromPackageVersionAnalysis(packageVersionAnalysis, includeReadme));
	}

	[HttpGet("{name}/version-sources")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PackageVersionSourcesDto))]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageNotFoundErrorDto))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetVersionSources(string name, [FromServices] ApplicationRequestContext context,
		CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);
		var package = await db.Packages.Include(p => p.Versions)
			.FirstOrDefaultAsync(p => p.Name == name, cancellationToken);
		if (package is null)
			return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, $"Package not found: {name}");

		if (!author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		if (!await LocalPatchesEnabledAsync(name, cancellationToken))
			return Error<PackageNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, "Local patches are not enabled.");

		var upstream = await pubDevPackageProvider.TryGetPackage(name, cancellationToken, useCache: false);
		var versions = package.Versions.Select(local =>
		{
			var hosted = upstream?.Versions?.Find(v => v.Version == local.Version && v.PubSpec?.Name == name);
			return new PackageVersionSourceDto(local.Version, local.UseUpstream is true,
				local.ArchiveSha256, hosted?.ArchiveSha256);
		}).ToList();

		return Ok(new PackageVersionSourcesDto(versions));
	}

	[HttpPatch("{name}/versions/{version}/source")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageVersionNotFoundErrorDto))]
	[ProducesResponseType(StatusCodes.Status409Conflict, Type = typeof(ProblemDetails))]
	public async Task<IActionResult> SetVersionSource(string name, string version, [FromBody] SetPackageVersionSourceDto dto,
		[FromServices] ApplicationRequestContext context, CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);
		var package = await db.Packages.Include(p => p.Versions)
			.FirstOrDefaultAsync(p => p.Name == name, cancellationToken);
		var localVersion = package?.Versions.FirstOrDefault(v => v.Version == version);
		if (package is null || localVersion is null)
			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"Locally hosted version not found: {name} {version}");

		if (!author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		if (!await LocalPatchesEnabledAsync(name, cancellationToken))
			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound, "Local patches are not enabled.");

		if (dto.UseUpstream)
		{
			var upstream = await GetExactUpstreamVersion(name, version, cancellationToken);
			if (string.IsNullOrWhiteSpace(upstream?.ArchiveSha256) ||
				!string.Equals(upstream.ArchiveSha256, dto.ExpectedUpstreamSha256, StringComparison.OrdinalIgnoreCase))
				return Problem(statusCode: StatusCodes.Status409Conflict,
					detail: "The upstream archive is unavailable or has changed. Check its current contents before switching.");
		}

		localVersion.UseUpstream = dto.UseUpstream ? true : null;
		await db.SaveChangesAsync(cancellationToken);
		return NoContent();
	}

	[HttpPatch("{name}/versions/{version}/retract")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageVersionNotFoundErrorDto))]
	public async Task<IActionResult> RetractVersion(string name, string version,
		[FromServices] ApplicationRequestContext context, CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		var package = await db.Packages
			.Where(p => p.Name == name)
			.Include(p => p.Versions)
			.FirstOrDefaultAsync(cancellationToken);
		if (package is null)
			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				"Package not found: " + name);

		if (!author.CanManage(package))
			return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

		var packageVersion = package.Versions.FirstOrDefault(v => v.Version == version);
		if (packageVersion is null)
			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"Package version not found: {name} {version}");

		if (package.Latest == packageVersion)
		{
			if (package.Versions.Count > 1)
			{
				var newLatestPackage = package.Versions
					.Where(v => v.Version != version && v.Retracted == false)
					.MaxBy(v => v.PublishedAtUtc);

				package.Latest = newLatestPackage;
			}
			else
			{
				package.Latest = null;
			}

			await db.SaveChangesAsync(cancellationToken);
		}

		packageVersion.Retracted = true;
		await db.SaveChangesAsync(cancellationToken);

		return NoContent();
	}

	[HttpDelete("{name}/versions/{version}")]
	[ProducesResponseType(PubNetStatusCodes.Status403Forbidden, Type = typeof(ForbiddenErrorDto))]
	[ProducesResponseType(PubNetStatusCodes.Status404NotFound, Type = typeof(PackageVersionNotFoundErrorDto))]
	public async Task<IActionResult> DeleteVersion(string name, string version,
		[FromServices] ApplicationRequestContext context, CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		using (logger.BeginScope(new Dictionary<string, object>
		{
			["PackageName"] = name,
			["AuthorUsername"] = author.UserName,
		}))
		{
			var package = await db.Packages
				.Where(p => p.Name == name)
				.Include(p => p.Versions)
				.Include(nameof(Package.Versions) + "." + nameof(PackageVersion.Analysis))
				.FirstOrDefaultAsync(cancellationToken);
			if (package is null)
				return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					"Package not found: " + name);

			if (!author.CanManage(package))
				return Error<ForbiddenErrorDto>(PubNetStatusCodes.Status403Forbidden, "You don't own this package");

			var packageVersion = package.Versions.FirstOrDefault(v => v.Version == version);
			if (packageVersion is null)
				return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					$"Package version not found: {name} {version}");

			if (package.Latest == packageVersion)
			{
				if (package.Versions.Count > 1)
				{
					var newLatestPackage = package.Versions
						.Where(v => v.Version != version && v.Retracted == false)
						.MaxBy(v => v.PublishedAtUtc);

					package.Latest = newLatestPackage;
				}
				else
				{
					package.Latest = null;
				}

				await db.SaveChangesAsync(cancellationToken);
			}

			if (packageVersion.Analysis is { } analysis)
			{
				db.PackageVersionAnalyses.Remove(analysis);
				await db.SaveChangesAsync(cancellationToken);
			}

			db.PackageVersions.Remove(packageVersion);
			await db.SaveChangesAsync(cancellationToken);

			try
			{
				await storageProvider.DeletePackageVersionAsync(name, version, cancellationToken);
			}
			catch (Exception e)
			{
				logger.LogError(e, "Failed to delete package version from storage");
			}

			return NoContent();
		}
	}

	[HttpGet("{name}/versions/{version}.tar.gz")]
	[Produces("application/tar+gzip")]
	[ProducesResponseType(StatusCodes.Status200OK)]
	[ProducesResponseType(StatusCodes.Status302Found)]
	[ProducesResponseType(typeof(PackageVersionNotFoundErrorDto), PubNetStatusCodes.Status404NotFound,
		"application/json")]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetVersionArchive(string name, string version,
		CancellationToken cancellationToken = default)
	{
		var localVersion = await db.PackageVersions
			.Where(v => v.PackageName == name && v.Version == version)
			.Select(v => new { v.UseUpstream })
			.FirstOrDefaultAsync(cancellationToken);
		var isLinked = await LocalPatchesEnabledAsync(name, cancellationToken);
		if (localVersion?.UseUpstream is true || (localVersion is null && isLinked))
		{
			var upstream = await GetExactUpstreamVersion(name, version, cancellationToken);
			if (upstream is not null && Uri.TryCreate(upstream.ArchiveUrl, UriKind.Absolute, out var archiveUri) &&
				archiveUri.Scheme is "http" or "https")
				return Redirect(archiveUri.AbsoluteUri);

			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"Selected upstream archive unavailable: {name} {version}");
		}

		try
		{
			var archiveEntry = await storageProvider.GetArchiveAsync(name, version, cancellationToken);
			var archiveStream = archiveEntry.OpenRead();

			Response.RegisterForDisposeAsync(archiveStream);

			return new FileStreamResult(archiveStream, "application/tar+gzip")
			{
				FileDownloadName = $"{name}-{version}.tar.gz",
			};
		}
		catch (FileNotFoundException)
		{
			if (isLinked)
				return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
					$"Local package archive unavailable: {name} {version}");

			var pubDevPackageVersion = await pubDevPackageProvider.TryGetVersion(name, version, cancellationToken);
			if (pubDevPackageVersion is not null)
				return Redirect(pubDevPackageVersion.ArchiveUrl);

			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"Package version not found: {name} {version}");
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error reading archive for package \"{Package}\" version \"{Version}\"", name, version);

			return Error<PackageVersionNotFoundErrorDto>(PubNetStatusCodes.Status404NotFound,
				$"Could not read package archive: {name} {version}");
		}
	}

	[AllowAnonymous]
	[HttpGet("{name}/versions/{version}/docs/")]
	[ProducesResponseType(StatusCodes.Status302Found)]
	public IActionResult GetVersionDocsIndex(string name, string version)
	{
		return RedirectToAction("GetVersionDocsFile", new { name, version, path = "index.html" });
	}

	[AllowAnonymous]
	[HttpGet("{name}/versions/{version}/docs/{**path}")]
	[Produces("text/html", "text/css", "application/javascript", "application/json", "application/octet-stream")]
	[ProducesResponseType(StatusCodes.Status200OK)]
	[ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(object))]
	[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
	public async Task<IActionResult> GetVersionDocsFile(string name, string version, string path,
		CancellationToken cancellationToken = default)
	{
		var servesLocalVersion = await db.PackageVersions.AnyAsync(
			v => v.PackageName == name && v.Version == version && v.UseUpstream != true, cancellationToken);
		if (!servesLocalVersion)
			return NotFound();

		var docsContainer = await storageProvider.GetDocsAsync(name, version, cancellationToken);

		var requestedEntry = docsContainer.GetRelativeEntry(path);
		if (requestedEntry is IFileContainer)
		{
			return RedirectToAction("GetVersionDocsFile", "Packages", new
			{
				name,
				version,
				path = path.TrimEnd('/') + "/index.html",
			});
		}

		IFileEntry? requestedFile = null;
		if (requestedEntry is IFileEntry existingFile)
			requestedFile = existingFile;

		if (requestedFile == null)
		{
			var notFoundEntry = docsContainer.GetChildEntry("__404error.html");
			if (notFoundEntry is not IFileEntry notFoundFile)
				return NotFound();

			requestedFile = notFoundFile;
		}

		if (!_fileTypeProvider.TryGetContentType(requestedFile.Name, out var contentType))
			contentType = "application/octet-stream";

		var contentStream = requestedFile.OpenRead();
		Response.RegisterForDisposeAsync(contentStream);

		return new FileStreamResult(contentStream, contentType);
	}

	[HttpGet("versions/new")]
	[ProducesResponseType(StatusCodes.Status200OK, Type = typeof(UploadEndpointDataDto))]
	public async Task<IActionResult> VersionsNew([FromServices] IUploadEndpointGenerator uploadEndpointGenerator,
		[FromServices] ApplicationRequestContext context, CancellationToken cancellationToken = default)
	{
		var author = await context.RequireAuthorAsync(User, db, cancellationToken);

		var data = await uploadEndpointGenerator.GenerateUploadEndpointData(Request, author, cancellationToken);

		return Ok(data);
	}
}
