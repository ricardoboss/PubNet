namespace PubNet.API.Services;

public enum PackageVersionSource
{
	None,
	Local,
	Upstream,
}

public static class UpstreamVersionSelection
{
	public static PackageVersionSource Select(bool local, bool upstream, bool useUpstream)
	{
		if (!local)
			return PackageVersionSource.None;

		if (useUpstream)
			return upstream ? PackageVersionSource.Upstream : PackageVersionSource.None;

		return PackageVersionSource.Local;
	}
}
