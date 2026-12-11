using System;

namespace Undercroft.Images;

internal sealed class SstvImage
{
	private enum Mode
	{
		None,
		Martin1,
		Robot36,
		Pd120
	}

	private readonly record struct Timing(int Width, int Height, double Sync, double Duration);

	private const int Limit = 24576;

	private readonly float[] ring = new float[24576];

	private readonly Action<string> status;

	private readonly Action<int, int, string> startImage;

	private readonly Action<int, int[]> row;

	private readonly Action endImage;

	private Mode active;

	private long total;

	private long runStart;

	private long visStart;

	private long unknownSince = -1L;

	private int lastTone;

	private int phase;

	private int line;

	private double nextLine;

	private byte[]? pendingY;

	private byte[]? pendingCr;

	private byte[]? pendingCb;

	public SstvImage(Action<string> status, Action<int, int, string> startImage, Action<int, int[]> row, Action endImage)
	{
		this.status = status;
		this.startImage = startImage;
		this.row = row;
		this.endImage = endImage;
	}

	private static double Samples(double ms)
	{
		return ms * 12.0;
	}

	private static int Category(float hz)
	{
		if (hz >= 1815f && hz <= 1985f)
		{
			return 1900;
		}
		if (hz >= 1144f && hz <= 1256f)
		{
			return 1200;
		}
		return 0;
	}

	private float At(long index)
	{
		if (index < 0 || index >= total || total - index > 24576)
		{
			return 0f;
		}
		return ring[index % 24576];
	}

	private double Average(double index, int span)
	{
		long num = (long)Math.Round(index);
		int num2 = 0;
		double num3 = 0.0;
		for (long num4 = num - span; num4 <= num + span; num4++)
		{
			float num5 = At(num4);
			if (num5 > 0f)
			{
				num3 += (double)num5;
				num2++;
			}
		}
		if (num2 <= 0)
		{
			return 0.0;
		}
		return num3 / (double)num2;
	}

	public void Push(float f)
	{
		long num = total;
		ring[total++ % 24576] = f;
		if (active != Mode.None)
		{
			ContinueImage();
			return;
		}
		if (phase == 3)
		{
			if ((double)num >= (double)visStart + Samples(302.0))
			{
				ReadVis();
			}
			return;
		}
		int num2 = Category(f);
		if (num2 == 0)
		{
			if (unknownSince < 0)
			{
				unknownSince = num;
			}
			if ((double)(num - unknownSince) > Samples(5.0))
			{
				phase = (lastTone = 0);
				runStart = num;
			}
			return;
		}
		unknownSince = -1L;
		if (num2 != lastTone)
		{
			double num3 = num - runStart;
			if (phase == 0 && lastTone == 1900 && num2 == 1200 && num3 >= Samples(210.0))
			{
				phase = 1;
			}
			else if (phase == 1 && lastTone == 1200 && num2 == 1900 && num3 >= Samples(5.0) && num3 <= Samples(22.0))
			{
				phase = 2;
			}
			else if (phase == 2 && lastTone == 1900 && num2 == 1200 && num3 >= Samples(220.0))
			{
				visStart = num;
				phase = 3;
			}
			else
			{
				phase = 0;
			}
			lastTone = num2;
			runStart = num;
		}
	}

	private void ReadVis()
	{
		phase = 0;
		lastTone = 0;
		runStart = total;
		if (!Near(sample(0), 1200, 66) || !Near(sample(9), 1200, 66))
		{
			return;
		}
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < 8; i++)
		{
			double value = sample(i + 1);
			if (Near(value, 1100, 65))
			{
				if (i < 7)
				{
					num |= 1 << i;
				}
				num2++;
			}
			else if (!Near(value, 1300, 65))
			{
				return;
			}
		}
		if (num2 % 2 == 0)
		{
			active = num switch
			{
				44 => Mode.Martin1,
				8 => Mode.Robot36,
				95 => Mode.Pd120,
				_ => Mode.None,
			};
			if (active == Mode.None)
			{
				status($"SSTV VIS {num} is not supported yet. Waiting for another picture.");
				return;
			}
			Timing timing = Spec(active);
			line = 0;
			pendingY = (pendingCr = (pendingCb = null));
			nextLine = (double)visStart + Samples(300.0);
			Mode mode = active;
			startImage(timing.Width, timing.Height, mode switch
			{
				Mode.Martin1 => "Martin M1",
				Mode.Robot36 => "Robot 36",
				_ => "PD120",
			});
		}
		double sample(int slot)
		{
			return Average((double)visStart + Samples(((double)slot + 0.5) * 30.0), 12);
		}
	}

	private static bool Near(double value, int target, int tolerance)
	{
		return Math.Abs(value - (double)target) <= (double)tolerance;
	}

	private static Timing Spec(Mode mode)
	{
		return mode switch
		{
			Mode.Martin1 => new Timing(320, 256, 4.862, 446.446),
			Mode.Robot36 => new Timing(320, 240, 9.0, 150.0),
			Mode.Pd120 => new Timing(640, 496, 20.0, 508.48),
			_ => default(Timing),
		};
	}

	private double Align(double expected, double sync)
	{
		double num = expected + Samples(sync);
		int num2 = (int)Samples(5.0);
		long num3 = (long)Math.Round(num) - num2;
		long num4 = (long)Math.Round(num) + num2;
		int num5 = Math.Max(12, (int)(Samples(sync) * 0.55));
		double num6 = double.PositiveInfinity;
		double result = expected;
		for (long num7 = num3; num7 <= num4; num7++)
		{
			if (Near(At(num7 - 2), 1200, 112) && !(At(num7 + 3) < 1380f) && !(At(num7 + 8) < 1380f) && Near(At(num7 - num5), 1200, 112) && Near(At(num7 - num5 / 2), 1200, 112))
			{
				double num8 = Math.Abs((double)num7 - num);
				if (num8 < num6)
				{
					num6 = num8;
					result = (double)num7 - Samples(sync);
				}
			}
		}
		return result;
	}

	private byte[] Channel(double start, double startMs, double durationMs, int width)
	{
		byte[] array = new byte[width];
		int span = (int)Math.Max(0.0, Math.Floor(Samples(durationMs / (double)width) * 0.18));
		for (int i = 0; i < width; i++)
		{
			array[i] = ToneColor.Grey(Average(start + Samples(startMs + ((double)i + 0.5) * durationMs / (double)width), span));
		}
		return array;
	}

	private void ContinueImage()
	{
		Timing timing = Spec(active);
		if ((double)total < nextLine + Samples(timing.Duration + 8.0))
		{
			return;
		}
		double num = Align(nextLine, timing.Sync);
		nextLine = num + Samples(timing.Duration);
		if (active == Mode.Martin1)
		{
			byte[] array = Channel(num, 5.434, 146.432, 320);
			byte[] array2 = Channel(num, 152.438, 146.432, 320);
			byte[] array3 = Channel(num, 299.442, 146.432, 320);
			int[] array4 = new int[320];
			for (int i = 0; i < array4.Length; i++)
			{
				array4[i] = ToneColor.Rgb(array3[i], array[i], array2[i]);
			}
			row(line++, array4);
		}
		else if (active == Mode.Pd120)
		{
			byte[] y = Channel(num, 22.08, 121.6, 640);
			byte[] cr = Channel(num, 143.68, 121.6, 640);
			byte[] cb = Channel(num, 265.28, 121.6, 640);
			byte[] y2 = Channel(num, 386.88, 121.6, 640);
			EmitYcc(y, cb, cr);
			EmitYcc(y2, cb, cr);
		}
		else
		{
			byte[] y3 = Channel(num, 12.0, 88.0, 320);
			byte[] array5 = Channel(num, 106.0, 44.0, 320);
			double num2 = Average(num + Samples(102.25), 7);
			if ((num2 > 1400.0 && num2 < 1850.0) || (num2 == 0.0 && pendingY == null))
			{
				if (pendingY != null)
				{
					EmitYcc(pendingY, pendingCb, pendingCr);
				}
				pendingY = y3;
				pendingCr = array5;
			}
			else
			{
				pendingCb = array5;
				if (pendingY != null)
				{
					EmitYcc(pendingY, pendingCb, pendingCr);
					pendingY = null;
				}
				EmitYcc(y3, pendingCb, pendingCr);
			}
		}
		if (line >= timing.Height)
		{
			active = Mode.None;
			phase = (lastTone = 0);
			runStart = total;
			endImage();
		}
	}

	private void EmitYcc(byte[] y, byte[]? cb, byte[]? cr)
	{
		if (line < Spec(active).Height)
		{
			int[] array = new int[y.Length];
			for (int i = 0; i < y.Length; i++)
			{
				array[i] = ToneColor.YCbCr(y[i], (byte)((cb != null) ? cb[i] : 128), (byte)((cr != null) ? cr[i] : 128));
			}
			row(line++, array);
		}
	}
}
