using MudBlazor;
using PubNet.Frontend.Shared;

namespace PubNet.Frontend.Extensions;

public static class DialogServiceExtensions
{
	public static async Task<bool> ConfirmAsync(this IDialogService dialogs, string title, string message,
		string confirmText, bool destructive = false)
	{
		var parameters = new DialogParameters<ConfirmationDialog>
		{
			{ dialog => dialog.Message, message },
			{ dialog => dialog.ConfirmText, confirmText },
			{ dialog => dialog.ConfirmColor, destructive ? Color.Error : Color.Primary },
		};

		var reference = await dialogs.ShowAsync<ConfirmationDialog>(title, parameters, ConfirmationDialog.Options);
		return await reference.Result is { Canceled: false };
	}
}
