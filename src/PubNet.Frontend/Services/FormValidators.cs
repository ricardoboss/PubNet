using System.ComponentModel.DataAnnotations;

namespace PubNet.Frontend.Services;

public static class FormValidators
{
	private static readonly EmailAddressAttribute EmailAddress = new();

	public static string? RequiredError(string? value, string fieldName) =>
		string.IsNullOrWhiteSpace(value) ? $"{fieldName} is required" : null;

	public static string? EmailError(string? value) =>
		RequiredError(value, "E-Mail") ?? (EmailAddress.IsValid(value) ? null : "Please enter a valid e-mail address");

	public static string? WebsiteError(string? value)
	{
		if (string.IsNullOrWhiteSpace(value) ||
			(Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
				(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
			return null;

		return "Please enter a full URL, including https://";
	}
}
