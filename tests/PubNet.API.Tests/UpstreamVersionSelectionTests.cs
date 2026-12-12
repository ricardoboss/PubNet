using PubNet.API.Services;

namespace PubNet.API.Tests;

public class UpstreamVersionSelectionTests
{
	[TestCase(true, true, false, PackageVersionSource.Local)]
	[TestCase(true, true, true, PackageVersionSource.Upstream)]
	[TestCase(true, false, true, PackageVersionSource.None)]
	[TestCase(true, false, false, PackageVersionSource.Local)]
	[TestCase(false, true, false, PackageVersionSource.None)]
	[TestCase(false, true, true, PackageVersionSource.None)]
	[TestCase(false, false, false, PackageVersionSource.None)]
	public void SelectsOneSourceOnlyForALocalVersion(bool local, bool upstream,
		bool useUpstream, PackageVersionSource expected)
	{
		Assert.That(UpstreamVersionSelection.Select(local, upstream, useUpstream), Is.EqualTo(expected));
	}
}
