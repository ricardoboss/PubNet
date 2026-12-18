using Microsoft.EntityFrameworkCore;
using PubNet.API.Controllers;
using PubNet.Database;

namespace PubNet.API.Tests;

public class PackageSearchTests
{
	[Test]
	public void KeywordSearchUsesLatestDescriptionAndTreatsWildcardsLiterally()
	{
		using var db = CreateContext();

		var sql = PackagesController.ApplyKeywordSearch(db.Packages, "  alpha\t5%_  ").ToQueryString();

		Assert.Multiple(() =>
		{
			Assert.That(sql, Does.Contain("ILIKE"));
			Assert.That(sql, Does.Contain("->> 'description'"));
			Assert.That(sql, Does.Contain("%alpha%"));
			Assert.That(sql, Does.Contain(@"%5\%\_%"));
		});
	}

	[Test]
	public void BlankSearchDoesNotAddAFilter()
	{
		using var db = CreateContext();

		var query = db.Packages.AsQueryable();
		Assert.That(PackagesController.ApplyKeywordSearch(query, " \t "), Is.SameAs(query));
	}

	private static PubNetContext CreateContext() => new(new DbContextOptionsBuilder<PubNetContext>()
		.UseNpgsql("Host=localhost;Database=sql_translation_only")
		.Options);
}
