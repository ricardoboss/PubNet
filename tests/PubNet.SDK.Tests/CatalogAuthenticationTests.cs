using Microsoft.Kiota.Abstractions;
using PubNet.SDK.Abstractions;
using PubNet.SDK.Exceptions;
using PubNet.SDK.Generated;
using PubNet.SDK.Services;

namespace PubNet.SDK.Tests;

public class CatalogAuthenticationTests
{
	[TestCase(true)]
	[TestCase(false)]
	public async Task MapsBodylessUnauthorizedToAuthenticationRequired(bool authors)
	{
		var client = new PubNetApiClient(new ThrowingRequestAdapter(new ApiException { ResponseStatusCode = 401 }));
		Func<Task> browse = authors
			? () => new ApiAuthorService(client, new Mock<IAuthenticationService>().Object).GetAuthorsAsync()
			: () => new ApiPackagesService(client).SearchPackagesAsync();

		await Assert.ThrowsAsync<AuthenticationRequiredException>(async () => await browse());
	}
}
