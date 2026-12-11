using System;

namespace Undercroft.Images;

internal static class ToneColor
{
	public static byte Grey(double frequency)
	{
		if (!(frequency <= 0.0))
		{
			return (byte)Math.Clamp((int)Math.Round((frequency - 1500.0) * 255.0 / 800.0), 0, 255);
		}
		return 0;
	}

	public static int Rgb(int red, int green, int blue)
	{
		return -16777216 | (red << 16) | (green << 8) | blue;
	}

	public static int Gray(double f)
	{
		byte num = Grey(f);
		return Rgb(num, num, num);
	}

	public static int YCbCr(byte y, byte cb, byte cr)
	{
		return Rgb(clip((double)(int)y + 1.402 * (double)(cr - 128)), clip((double)(int)y - 0.344136 * (double)(cb - 128) - 0.714136 * (double)(cr - 128)), clip((double)(int)y + 1.772 * (double)(cb - 128)));
		static int clip(double v)
		{
			return Math.Clamp((int)Math.Round(v), 0, 255);
		}
	}
}
