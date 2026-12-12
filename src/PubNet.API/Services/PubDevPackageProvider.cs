using PubNet.API.DTO.Packages;

namespace PubNet.API.Services;

public class PubDevPackageProvider(IHttpClientFactory clientFactory)
{
	public const string ClientName = "PubDev";

	private readonly Dictionary<string, PackageDto> _packageCache = [];

	public async Task<PackageVersionDto?> TryGetVersion(string name, string version,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		using var client = clientFactory.CreateClient(ClientName);

		try
		{
			var dto = await client.GetFromJsonAsync<PackageVersionDto>($"packages/{name}/versions/{version}",
				cancellationToken);
			if (dto is null) return null;

			dto.Mirrored = true;

			return dto;
		}
		catch (Exception)
		{
			return null;
		}
	}

	public async Task<PackageDto?> TryGetPackage(string name, CancellationToken cancellationToken = default,
		bool useCache = true)
	{
		cancellationToken.ThrowIfCancellationRequested();

		if (useCache && _packageCache.TryGetValue(name, out var existingDto)) return existingDto;

		using var client = clientFactory.CreateClient(ClientName);

		try
		{
			var dto = await client.GetFromJsonAsync<PackageDto>($"packages/{name}", cancellationToken);
			if (dto is null) return null;

			dto.Mirrored = true;
			if (useCache) _packageCache[name] = dto;

			return dto;
		}
		catch (Exception)
		{
			return null;
		}
	}
}
