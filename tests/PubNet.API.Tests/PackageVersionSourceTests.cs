using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using PubNet.API.Controllers;
using PubNet.API.DTO.Packages;
using PubNet.API.Services;
using PubNet.Database.Models;
using PubNet.Common.Interfaces;

namespace PubNet.API.Tests;

public class PackageVersionSourceTests
{
	private static readonly string LocalHash = new('a', 64);
	private static readonly string UpstreamHash = new('b', 64);
		private static readonly DateTimeOffset LocalPublished = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
	private static readonly DateTimeOffset MirroredPublished = new(2025, 6, 12, 12, 0, 0, TimeSpan.Zero);
	private const string UpstreamArchive = "https://upstream.example/contoso-1.0.0.tar.gz";

	[Test]
	public async Task ExplicitOverrideServesUpstreamAndKeepsLocalForRollback()
	{
		using var env = new TestEnvironment();
		var owner = await env.AddAuthorAsync("owner", Role.Default);
		var local = await AddPackage(env, owner);
		var fixture = new FixtureUpstream();
		var controller = Controller(env, fixture);

		var listed = ((await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto)!;
		Assert.That(listed.Versions?.Single().ArchiveSha256, Is.EqualTo(LocalHash));
		Assert.That(fixture.Requests, Is.Zero);

		var context = new ApplicationRequestContext { Author = owner };
		Assert.That(await controller.EnableLocalPatches("contoso", context), Is.TypeOf<NoContentResult>());
		listed = ((await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto)!;
		Assert.That(listed.Versions?.Select(v => v.Version), Is.EquivalentTo(new[] { "1.0.0", "1.1.0" }));
				Assert.That(listed.HasLocalAndUpstreamVersions, Is.True);
		var collision = listed.Versions?.Single(v => v.Version == "1.0.0");
		Assert.That(collision?.Published, Is.EqualTo(LocalPublished));
		Assert.That(collision?.AlternatePublished, Is.EqualTo(MirroredPublished));
		Assert.That(listed.Versions?.Single(v => v.Version == "1.1.0").AlternatePublished, Is.Null);
		Assert.That(listed.Latest?.Version, Is.EqualTo("1.1.0"));
		var refused = await controller.SetVersionSource("contoso", "1.0.0", new(true, LocalHash), context);
		Assert.That((refused as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
		Assert.That(local.UseUpstream, Is.Null);

		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash), context),
			Is.TypeOf<NoContentResult>());
		listed = ((await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto)!;
				collision = listed.Versions?.Single(v => v.Version == "1.0.0");
		Assert.That(collision?.ArchiveSha256, Is.EqualTo(UpstreamHash));
		Assert.That(collision?.Mirrored, Is.True);
		Assert.That(collision?.Published, Is.EqualTo(MirroredPublished));
		Assert.That(collision?.AlternatePublished, Is.EqualTo(LocalPublished));
		Assert.That(listed.Latest?.Mirrored, Is.True);
		Assert.That(await controller.GetVersion("contoso", "1.1.0"), Is.TypeOf<OkObjectResult>());
		Assert.That((await controller.GetVersionArchive("contoso", "1.1.0") as RedirectResult)?.Url,
			Is.EqualTo("https://upstream.example/contoso-1.1.0.tar.gz"));
		Assert.That((await controller.GetVersionArchive("contoso", "1.0.0") as RedirectResult)?.Url,
			Is.EqualTo(UpstreamArchive));

		fixture.Available = false;
		listed = ((await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto)!;
		Assert.That(listed.Versions, Is.Empty);
		Assert.That(listed.Latest, Is.Null);
		Assert.That((await controller.GetVersion("contoso", "1.0.0") as ObjectResult)?.StatusCode,
			Is.EqualTo(StatusCodes.Status404NotFound));
		Assert.That((await controller.GetVersionArchive("contoso", "1.0.0") as ObjectResult)?.StatusCode,
			Is.EqualTo(StatusCodes.Status404NotFound));

		var sources = (await controller.GetVersionSources("contoso", context) as OkObjectResult)?.Value
			as PackageVersionSourcesDto;
		Assert.That(sources?.Versions.Single().UseUpstream, Is.True);
		Assert.That(sources?.Versions.Single().UpstreamSha256, Is.Null);

		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(false, null), context),
			Is.TypeOf<NoContentResult>());
		Assert.That(local.UseUpstream, Is.Null);
		Assert.That(local.ArchiveSha256, Is.EqualTo(LocalHash));
		var restored = (await controller.GetVersion("contoso", "1.0.0") as OkObjectResult)?.Value
			as PackageVersionDto;
		Assert.That(restored?.ArchiveSha256, Is.EqualTo(LocalHash));
	}

	[Test]
	public async Task OtherAuthorsAndUpstreamOnlyVersionsCannotChangeSource()
	{
		using var env = new TestEnvironment();
		var owner = await env.AddAuthorAsync("owner", Role.Default);
		var other = await env.AddAuthorAsync("other", Role.Default);
		var local = await AddPackage(env, owner);
		var fixture = new FixtureUpstream();
		var controller = Controller(env, fixture);

		var linkDenied = await controller.EnableLocalPatches("contoso", new() { Author = other });
		Assert.That((linkDenied as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
		var denied = await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash),
			new() { Author = other });
		var missing = await controller.SetVersionSource("contoso", "1.1.0", new(true, UpstreamHash),
			new() { Author = owner });

		Assert.That((denied as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
		Assert.That((missing as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
		Assert.That(fixture.Requests, Is.Zero);
		Assert.That(local.UseUpstream, Is.Null);
	}

	[Test]
	public async Task EnablingAMirrorDoesNotClaimOwnership()
	{
		using var env = new TestEnvironment();
		var author = await env.AddAuthorAsync("operator", Role.Default);
		var fixture = new FixtureUpstream();
		var controller = Controller(env, fixture);

		Assert.That(await controller.EnableLocalPatches("contoso", new() { Author = author }), Is.TypeOf<NoContentResult>());
		Assert.That(env.Db.Packages, Is.Empty);
		var package = (await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto;
		Assert.That(package?.Mirrored, Is.True);
		Assert.That(package?.LocalPatchesEnabled, Is.True);
	}

	[Test]
	public async Task DisablingAnUnclaimedMirrorRemovesTheLinkWithoutDeletingArchives()
	{
		using var env = new TestEnvironment();
		var author = await env.AddAuthorAsync("operator", Role.Default);
		var context = new ApplicationRequestContext { Author = author };
		var storage = new Mock<IPackageStorageProvider>(MockBehavior.Strict);
		var controller = Controller(env, new FixtureUpstream(), storage.Object);

		Assert.That(await controller.EnableLocalPatches("contoso", context), Is.TypeOf<NoContentResult>());
		Assert.That(await controller.DisableLocalPatches("contoso", context), Is.TypeOf<NoContentResult>());

		var package = (await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto;
		Assert.That(package?.Mirrored, Is.True);
		Assert.That(package?.LocalPatchesEnabled, Is.False);
		Assert.That(env.Db.LocalPatchPackages, Is.Empty);
		storage.VerifyNoOtherCalls();
	}

	[Test]
	public async Task OnlyAnOwnerCanRevertALinkedPackageAndDeleteItsLocalVersions()
	{
		using var env = new TestEnvironment();
		var owner = await env.AddAuthorAsync("owner", Role.Default);
		var other = await env.AddAuthorAsync("other", Role.Default);
		var ownerContext = new ApplicationRequestContext { Author = owner };
		var localVersion = await AddPackage(env, owner);
		localVersion.Analysis = new() { Formatted = true, ReadmeFound = true, ReadmeText = "Local patch." };
		await env.Db.SaveChangesAsync();
		Assert.That(env.Db.PackageVersionAnalyses, Has.Exactly(1).Items);
		var storage = new Mock<IPackageStorageProvider>(MockBehavior.Strict);
		storage.Setup(s => s.DeletePackageAsync("contoso", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
		var controller = Controller(env, new FixtureUpstream(), storage.Object);

		// A similarly named private package cannot be removed through this action before it is linked.
		Assert.That(await controller.DisableLocalPatches("contoso", ownerContext), Is.TypeOf<NoContentResult>());
		Assert.That(env.Db.PackageVersions.Single(), Is.SameAs(localVersion));
		storage.VerifyNoOtherCalls();

		Assert.That(await controller.EnableLocalPatches("contoso", ownerContext), Is.TypeOf<NoContentResult>());
		var denied = await controller.DisableLocalPatches("contoso", new() { Author = other });
		Assert.That((denied as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
		Assert.That(env.Db.PackageVersions.Single(), Is.SameAs(localVersion));
		storage.VerifyNoOtherCalls();

		Assert.That(await controller.DisableLocalPatches("contoso", ownerContext), Is.TypeOf<NoContentResult>());
		Assert.That(env.Db.LocalPatchPackages, Is.Empty);
		Assert.That(env.Db.Packages, Is.Empty);
		Assert.That(env.Db.PackageVersions, Is.Empty);
		Assert.That(env.Db.PackageVersionAnalyses, Is.Empty);
		storage.Verify(s => s.DeletePackageAsync("contoso", It.IsAny<CancellationToken>()), Times.Once);

		var package = (await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto;
		Assert.That(package?.Mirrored, Is.True);
		Assert.That(package?.LocalPatchesEnabled, Is.False);
		Assert.That(package?.Versions?.Single(v => v.Version == "1.0.0").ArchiveSha256, Is.EqualTo(UpstreamHash));
	}

	[Test]
	public async Task LocalDocsFollowTheSelectedVersionSourceAndReturnOnRollback()
	{
		using var env = new TestEnvironment();
		var owner = await env.AddAuthorAsync("owner", Role.Default);
		var context = new ApplicationRequestContext { Author = owner };
		await AddPackage(env, owner);

		var file = new Mock<IFileEntry>();
		file.SetupGet(f => f.Name).Returns("index.html");
		file.Setup(f => f.OpenRead()).Returns(() => new MemoryStream([1]));
		var docs = new Mock<IFileContainer>();
		docs.Setup(d => d.GetEntries()).Returns([file.Object]);
		var storage = new Mock<IPackageStorageProvider>(MockBehavior.Strict);
		storage.Setup(s => s.GetDocsAsync("contoso", "1.0.0", It.IsAny<CancellationToken>())).ReturnsAsync(docs.Object);
		var controller = Controller(env, new FixtureUpstream(), storage.Object);

		Assert.That(await controller.EnableLocalPatches("contoso", context), Is.TypeOf<NoContentResult>());
		Assert.That(await controller.GetVersionDocsFile("contoso", "1.0.0", "index.html"), Is.TypeOf<FileStreamResult>());

		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash), context),
			Is.TypeOf<NoContentResult>());
		Assert.That(await controller.GetVersionDocsFile("contoso", "1.0.0", "index.html"), Is.TypeOf<NotFoundResult>());
		Assert.That(await controller.GetVersionDocsFile("contoso", "1.1.0", "index.html"), Is.TypeOf<NotFoundResult>());
		storage.Verify(s => s.GetDocsAsync("contoso", "1.0.0", It.IsAny<CancellationToken>()), Times.Once);

		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(false, null), context),
			Is.TypeOf<NoContentResult>());
		Assert.That(await controller.GetVersionDocsFile("contoso", "1.0.0", "index.html"), Is.TypeOf<FileStreamResult>());
		storage.Verify(s => s.GetDocsAsync("contoso", "1.0.0", It.IsAny<CancellationToken>()), Times.Exactly(2));
	}

	[Test]
	public async Task DeletingTheInactiveLocalArchiveLeavesTheMirrorAvailable()
	{
		using var env = new TestEnvironment();
		var owner = await env.AddAuthorAsync("owner", Role.Default);
		var context = new ApplicationRequestContext { Author = owner };
		await AddPackage(env, owner);

		var storage = new Mock<IPackageStorageProvider>(MockBehavior.Strict);
		storage.Setup(s => s.DeletePackageVersionAsync("contoso", "1.0.0", It.IsAny<CancellationToken>()))
			.Returns(Task.CompletedTask);
		var controller = Controller(env, new FixtureUpstream(), storage.Object);
		Assert.That(await controller.EnableLocalPatches("contoso", context), Is.TypeOf<NoContentResult>());
		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash), context),
			Is.TypeOf<NoContentResult>());

		Assert.That(await controller.DeleteVersion("contoso", "1.0.0", context), Is.TypeOf<NoContentResult>());

		Assert.That(env.Db.PackageVersions, Is.Empty);
		var package = (await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto;
		Assert.That(package?.LocalPatchesEnabled, Is.True);
		Assert.That(package?.Versions?.Single(v => v.Version == "1.0.0").Mirrored, Is.True);
		Assert.That((await controller.GetVersionArchive("contoso", "1.0.0") as RedirectResult)?.Url,
			Is.EqualTo(UpstreamArchive));
		storage.Verify(s => s.DeletePackageVersionAsync("contoso", "1.0.0", It.IsAny<CancellationToken>()), Times.Once);
	}

	private static PackagesController Controller(TestEnvironment env, FixtureUpstream fixture,
		IPackageStorageProvider? storage = null)
	{
		return new(NullLogger<PackagesController>.Instance, env.Db, storage!, new(fixture))
		{
			ControllerContext = new() { HttpContext = new DefaultHttpContext() },
		};
	}

	private static async Task<PackageVersion> AddPackage(TestEnvironment env, Author author)
	{
		var version = new PackageVersion
		{
			PackageName = "contoso",
			Version = "1.0.0",
			ArchiveSha256 = LocalHash,
			PublishedAtUtc = LocalPublished,
			PubSpec = new() { Name = "contoso", Version = "1.0.0" },
		};
		env.Db.Packages.Add(new() { Name = "contoso", Author = author, Versions = [version], Latest = version });
		await env.Db.SaveChangesAsync();
		return version;
	}

	private sealed class FixtureUpstream : HttpMessageHandler, IHttpClientFactory
	{
		public bool Available { get; set; } = true;

		public int Requests { get; private set; }

		public HttpClient CreateClient(string name) => new(this, disposeHandler: false)
		{
			BaseAddress = new("https://upstream.example/api/"),
		};

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
		{
			Requests++;
			if (!Available)
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

			var version = new PackageVersionDto
			{
				Version = "1.0.0",
				PubSpec = new() { Name = "contoso", Version = "1.0.0" },
				ArchiveSha256 = UpstreamHash,
				ArchiveUrl = UpstreamArchive,
				Published = MirroredPublished,
			};
			var other = new PackageVersionDto
			{
				Version = "1.1.0",
				PubSpec = new() { Name = "contoso", Version = "1.1.0" },
				ArchiveSha256 = UpstreamHash,
				ArchiveUrl = "https://upstream.example/contoso-1.1.0.tar.gz",
			};
			var payload = request.RequestUri?.AbsolutePath.Split('/').LastOrDefault() switch
			{
				"1.0.0" => JsonContent.Create(version),
				"1.1.0" => JsonContent.Create(other),
				_ => JsonContent.Create(new PackageDto { Name = "contoso", Versions = [version, other], Latest = other }),
			};
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = payload });
		}
	}
}
