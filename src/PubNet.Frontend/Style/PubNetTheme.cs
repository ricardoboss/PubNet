using MudBlazor;

namespace PubNet.Frontend.Style;

public static class PubNetTheme
{
	public static MudTheme Default => new()
	{
		Typography = new()
		{
			Default = new DefaultTypography
			{
				FontFamily = ["system-ui", "-apple-system", "BlinkMacSystemFont", "Segoe UI", "Roboto", "Helvetica", "Arial", "sans-serif", "Apple Color Emoji", "Segoe UI Emoji"],
				FontSize = "1rem",
				FontWeight = "400",
			},
		},

		LayoutProperties = new()
		{
			DefaultBorderRadius = "0.5rem",
		},

		PaletteDark = new PaletteDark()
		{
			Black = Palette.Black,
			White = Palette.White,

			Background = Palette.Black,
			AppbarBackground = Palette.Black,
			AppbarText = Palette.White,

			PrimaryLighten = Palette.Purple.Tint(10),
			Primary = Palette.Purple,
			PrimaryDarken = Palette.Purple.Shade(20),
			PrimaryContrastText = Palette.Black,

			ErrorLighten = Palette.Red.Tint(30),
			Error = Palette.Red.Tint(10),
			ErrorDarken = Palette.Red,
			ErrorContrastText = Palette.Red.Tint(90),

			DarkLighten = Palette.Gray.Shade(20),
			Dark = Palette.Gray.Shade(50),
			DarkDarken = Palette.Gray.Shade(80),

			TextPrimary = Palette.White.Shade(50),
			TextSecondary = Palette.Gray.Shade(10),

			LinesInputs = Palette.Gray.Shade(10),

			Surface = Palette.Gray.Shade(70),
		},

		PaletteLight = new PaletteLight()
		{
			Black = Palette.Black,
			White = Palette.White,

			Background = Palette.White,
			AppbarBackground = Palette.White,
			AppbarText = Palette.Black,

			TextPrimary = Palette.Black,
			TextSecondary = Palette.Gray.Shade(10),
		},
	};
}
