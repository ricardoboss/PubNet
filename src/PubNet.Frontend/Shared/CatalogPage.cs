using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using PubNet.Frontend.Services;
using PubNet.SDK.Abstractions;
using PubNet.SDK.Exceptions;

namespace PubNet.Frontend.Shared;

public abstract class CatalogPage : ComponentBase
{
	[Inject]
	protected NavigationManager Navigation { get; set; } = null!;

	[Inject]
	protected OnboardingService Onboarding { get; set; } = null!;

	[Inject]
	protected IAuthenticationService Authentication { get; set; } = null!;

	[Inject]
	protected ILogger<CatalogPage> Logger { get; set; } = null!;

	protected bool LoadFailed { get; private set; }

	protected sealed override async Task OnInitializedAsync()
	{
		if (await Onboarding.IsPendingAsync())
		{
			Navigation.NavigateTo("/onboarding", replace: true);
			return;
		}

		if (!await Authentication.IsAuthenticatedAsync())
		{
			Navigation.NavigateTo("/authenticate", replace: true);
			return;
		}

		await ReloadCatalogAsync();
	}

	protected async Task ReloadCatalogAsync()
	{
		LoadFailed = false;
		try
		{
			await LoadCatalogAsync();
		}
		catch (AuthenticationRequiredException)
		{
			try
			{
				await Authentication.LogoutAsync();
			}
			catch (JSException e)
			{
				Logger.LogWarning(e, "Unable to clear the expired catalog session");
				LoadFailed = true;
				return;
			}

			Navigation.NavigateTo("/authenticate?message=session-expired", forceLoad: true, replace: true);
		}
		catch (PubNetSdkException e)
		{
			Logger.LogWarning(e, "Unable to load the catalog");
			LoadFailed = true;
		}
	}

	protected abstract Task LoadCatalogAsync();
}
