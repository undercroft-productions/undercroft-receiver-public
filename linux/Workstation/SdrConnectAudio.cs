using System;
using System.Buffers.Binary;
using System.Linq;

internal sealed class SdrConnectAudio
{
	public const int OutputSampleRate = 12000;

	private const int Taps = 63;

	private static readonly double[] coefficients = MakeFilter();

	private readonly double[] history = new double[63];

	private int cursor;

	private int phase;

	private static double[] MakeFilter()
	{
		double[] array = new double[63];
		for (int i = 0; i < 63; i++)
		{
			int num = i - 31;
			double num2 = ((num == 0) ? 0.2 : (Math.Sin(Math.PI / 5.0 * (double)num) / (Math.PI * (double)num)));
			array[i] = num2 * (0.54 - 0.46 * Math.Cos(Math.PI * 2.0 * (double)i / 62.0));
		}
		double num3 = array.Sum();
		for (int j = 0; j < 63; j++)
		{
			array[j] /= num3;
		}
		return array;
	}

	public byte[] Push(ReadOnlySpan<byte> pcm)
	{
		int num = pcm.Length / 4;
		byte[] array = new byte[(num + phase) / 4 * 2];
		int num2 = 0;
		for (int i = 0; i < num; i++)
		{
			int num3 = i * 4;
			history[cursor] = 0.5 * (double)(BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(num3)) + BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(num3 + 2)));
			if (++cursor == 63)
			{
				cursor = 0;
			}
			if (++phase < 4)
			{
				continue;
			}
			phase = 0;
			double num4 = 0.0;
			int num5 = cursor;
			for (int j = 0; j < 63; j++)
			{
				if (--num5 < 0)
				{
					num5 = 62;
				}
				num4 += history[num5] * coefficients[j];
			}
			BinaryPrimitives.WriteInt16LittleEndian(array.AsSpan(num2), (short)Math.Clamp(Math.Round(num4), -32768.0, 32767.0));
			num2 += 2;
		}
		return array;
	}
}
