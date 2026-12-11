using System.Text.Json;
using PubNet.API.DTO.Packages;
using PubNet.Database.Models;

namespace PubNet.API.Tests;

public class PackageDtoTests
{
	[Test]
	public void EmptyPackageSerializesVersionsAsAnEmptyArray()
	{
		var package = new Package { Name = "empty_package" };
		var dto = PackageDto.FromPackage(package);
		var json = JsonSerializer.SerializeToElement(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));

		Assert.That(json.GetProperty("versions").GetArrayLength(), Is.Zero);
	}
}
