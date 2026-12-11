using System.Globalization;
using Avalonia;
using Avalonia.Media;

internal static class Glass
{
	public static IBrush Ink(string color)
	{
		return new SolidColorBrush(Color.Parse(color));
	}

	public static Pen Pen(string color, double thickness = 1.0)
	{
		return new Pen(Ink(color), thickness);
	}

	public static IBrush Fade(string top, string bottom)
	{
		return new LinearGradientBrush
		{
			StartPoint = new RelativePoint(0.0, 0.0, RelativeUnit.Relative),
			EndPoint = new RelativePoint(0.0, 1.0, RelativeUnit.Relative),
			GradientStops = new GradientStops
			{
				new GradientStop(Color.Parse(top), 0.0),
				new GradientStop(Color.Parse(bottom), 1.0)
			}
		};
	}

	public static IBrush Gradient(params (string Color, double Offset)[] stops)
	{
		LinearGradientBrush linearGradientBrush = new LinearGradientBrush
		{
			StartPoint = new RelativePoint(0.0, 0.0, RelativeUnit.Relative),
			EndPoint = new RelativePoint(0.0, 1.0, RelativeUnit.Relative)
		};
		for (int i = 0; i < stops.Length; i++)
		{
			(string, double) tuple = stops[i];
			linearGradientBrush.GradientStops.Add(new GradientStop(Color.Parse(tuple.Item1), tuple.Item2));
		}
		return linearGradientBrush;
	}

	public static FormattedText Label(string value, double size, IBrush brush, string font = "Inter, DejaVu Sans, Arial", bool bold = false)
	{
		return new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(font), FontStyle.Normal, bold ? FontWeight.DemiBold : FontWeight.Normal), size, brush);
	}

	public static void Text(DrawingContext c, string value, double x, double y, double size, IBrush brush, string font = "Inter, DejaVu Sans, Arial", bool bold = false)
	{
		c.DrawText(Label(value, size, brush, font, bold), new Point(x, y));
	}
}
