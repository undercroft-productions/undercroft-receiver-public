using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

internal static class LinuxChromeTheme
{
	public static void Apply(Application app)
	{
		Brush("#10181C", new string[3] { "ComboBoxBackground", "ComboBoxBackgroundUnfocused", "TextControlBackground" });
		Brush("#17252D", new string[3] { "ComboBoxBackgroundPointerOver", "TextControlBackgroundPointerOver", "ComboBoxDropDownBackground" });
		Brush("#101F29", new string[2] { "ComboBoxBackgroundPressed", "TextControlBackgroundFocused" });
		Brush("#151F25", new string[2] { "ComboBoxBackgroundDisabled", "TextControlBackgroundDisabled" });
		Brush("#26343B", new string[2] { "ComboBoxBorderBrushDisabled", "TextControlBorderBrushDisabled" });
		Brush("#293C46", new string[3] { "ComboBoxBorderBrush", "ComboBoxBackgroundBorderBrushUnfocused", "TextControlBorderBrush" });
		Brush("#4A869F", new string[3] { "ComboBoxBorderBrushPointerOver", "TextControlBorderBrushPointerOver", "ComboBoxDropDownBorderBrush" });
		Brush("#60BCD9", new string[3] { "ComboBoxBorderBrushPressed", "ComboBoxBackgroundBorderBrushFocused", "TextControlBorderBrushFocused" });
		Brush("#A4EAB3", new string[1] { "ComboBoxDropDownGlyphForeground" });
		IBrush value = Glass.Gradient(("#37474D", 0.0), ("#203139", 0.42), ("#101A21", 1.0));
		IBrush value2 = Glass.Gradient(("#172B33", 0.0), ("#1E3D49", 1.0));
		app.Resources["ButtonBackgroundPointerOver"] = value;
		app.Resources["ButtonBackgroundPressed"] = value2;
		Brush("#8FAAB5", new string[1] { "ButtonBorderBrushPointerOver" });
		Brush("#64C7DF", new string[1] { "ButtonBorderBrushPressed" });
		FontFamily value3 = new FontFamily("Inter, DejaVu Sans, Arial");
		app.Styles.Add(new Style((Selector? s) => s.OfType<Window>())
		{
			Setters = { (SetterBase)new Setter(TemplatedControl.FontFamilyProperty, value3) }
		});
		void Brush(string color, params string[] names)
		{
			IBrush value4 = Glass.Ink(color);
			foreach (string key in names)
			{
				app.Resources[key] = value4;
			}
		}
	}
}
