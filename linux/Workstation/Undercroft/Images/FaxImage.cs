using System;

namespace Undercroft.Images;

internal sealed class FaxImage
{
	public const int Width = 1810;

	public const int MaxHeight = 1900;

	private const int SamplesPerLine = 6000;

	private readonly float[] samples = new float[6000];

	private readonly Action<int, int[]> row;

	private readonly Action complete;

	private int pos;

	private int lines;

	private int usable;

	public FaxImage(Action<int, int[]> row, Action complete)
	{
		this.row = row;
		this.complete = complete;
	}

	public void Push(float tone)
	{
		if (lines >= 1900)
		{
			return;
		}
		samples[pos++] = tone;
		if (tone >= 1420f && tone <= 2380f)
		{
			usable++;
		}
		if (pos < 6000)
		{
			return;
		}
		if (lines == 0 && usable < 1200)
		{
			pos = (usable = 0);
			return;
		}
		int[] array = new int[1810];
		for (int i = 0; i < 1810; i++)
		{
			int num = (int)(((double)i + 0.5) * 6000.0 / 1810.0);
			array[i] = ToneColor.Gray(samples[num]);
		}
		row(lines++, array);
		pos = (usable = 0);
		if (lines == 1900)
		{
			complete();
		}
	}
}
