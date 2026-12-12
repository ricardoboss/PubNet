using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using PubNet.API.Controllers;
using PubNet.API.DTO.Packages;
using PubNet.API.Services;
using PubNet.Database.Models;

namespace PubNet.API.Tests;

public class PackageVersionSourceTests
{
	private static readonly string LocalHash = new('a', 64);
	private static readonly string UpstreamHash = new('b', 64);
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
		var refused = await controller.SetVersionSource("contoso", "1.0.0", new(true, LocalHash), context);
		Assert.That((refused as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
		Assert.That(local.UseUpstream, Is.Null);

		Assert.That(await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash), context),
			Is.TypeOf<NoContentResult>());
		listed = ((await controller.GetByName("contoso") as OkObjectResult)?.Value as PackageDto)!;
		Assert.That(listed.Versions?.Single().ArchiveSha256, Is.EqualTo(UpstreamHash));
		Assert.That(listed.Latest?.Mirrored, Is.True);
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

		var denied = await controller.SetVersionSource("contoso", "1.0.0", new(true, UpstreamHash),
			new() { Author = other });
		var missing = await controller.SetVersionSource("contoso", "1.1.0", new(true, UpstreamHash),
			new() { Author = owner });

		Assert.That((denied as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
		Assert.That((missing as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
		Assert.That(fixture.Requests, Is.Zero);
		Assert.That(local.UseUpstream, Is.Null);
	}

	private static PackagesController Controller(TestEnvironment env, FixtureUpstream fixture)
	{
		return new(NullLogger<PackagesController>.Instance, env.Db, null!, new(fixture))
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
			};
			var other = new PackageVersionDto { Version = "1.1.0", PubSpec = new() { Name = "contoso", Version = "1.1.0" } };
			var payload = request.RequestUri?.AbsolutePath.EndsWith("/versions/1.0.0", StringComparison.Ordinal) is true
				? JsonContent.Create(version)
				: JsonContent.Create(new PackageDto { Name = "contoso", Versions = [version, other], Latest = other });
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = payload });
		}
	}
}
