using System;
using System.Buffers.Binary;
using System.Threading;

internal sealed class AudioActivity
{
	private double value;

	private long last = long.MinValue;

	public void Observe(ReadOnlySpan<byte> pcm, long now)
	{
		double num = 0.0;
		int num2 = 0;
		for (int i = 0; i + 1 < pcm.Length; i += 8)
		{
			double num3 = (double)BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i)) / 32768.0;
			num += num3 * num3;
			num2++;
		}
		if (num2 != 0)
		{
			Volatile.Write(ref value, Math.Clamp(Math.Sqrt(num / (double)num2) * 4.0, 0.0, 1.0));
			Volatile.Write(ref last, now);
		}
	}

	public double Read(long now)
	{
		long num = Volatile.Read(in last);
		if (num != long.MinValue && now >= num && now - num <= 240)
		{
			return Volatile.Read(in value);
		}
		return 0.0;
	}
}
