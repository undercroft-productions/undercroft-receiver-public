using System;
using System.Buffers.Binary;

namespace Undercroft.Images;

internal sealed class AudioTones
{
	public const int Rate = 12000;

	private readonly Action<float> output;

	private float prior;

	private float level;

	private float hz;

	private double crossing = -100.0;

	private long tick;

	public AudioTones(Action<float> consume)
	{
		output = consume;
	}

	public void Push(ReadOnlySpan<byte> pcm)
	{
		for (int i = 0; i + 1 < pcm.Length; i += 2)
		{
			float num = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i));
			level += (Math.Abs(num) - level) * 0.035f;
			if (num >= 0f != prior >= 0f && num != prior)
			{
				double num2 = (float)(tick - 1) + Math.Abs(prior) / (Math.Abs(prior) + Math.Abs(num));
				double num3 = num2 - crossing;
				if (num3 >= 1.8 && num3 <= 7.2 && level > 42f)
				{
					hz = (float)(12000.0 / (2.0 * num3));
				}
				crossing = num2;
			}
			output((level < 42f || (double)tick - crossing > 16.0) ? 0f : hz);
			prior = num;
			tick++;
		}
	}
}
