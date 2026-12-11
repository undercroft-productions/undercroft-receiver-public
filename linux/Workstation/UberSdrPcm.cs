using System;
using System.Buffers.Binary;

internal sealed class UberSdrPcm
{
	public const int OutputRate = 12000;

	private int rate;

	private int channels;

	private int phase;

	private int total;

	private int count;

	private int packetVersion;

	internal bool TryDecode(ReadOnlySpan<byte> b, bool metadataOnly, out byte[] audio, out double power, out double noise, out int version)
	{
		audio = Array.Empty<byte>();
		power = (noise = double.NaN);
		version = 0;
		if (b.Length < 13)
		{
			return false;
		}
		ushort num = BinaryPrimitives.ReadUInt16LittleEndian(b);
		int num2;
		if (num == 20547)
		{
			byte b2 = b[2];
			bool flag = (uint)(b2 - 1) <= 2u;
			bool flag2 = !flag;
			if (!flag2)
			{
				byte b3 = b[3];
				bool flag3 = ((b3 == 0 || b3 == 2) ? true : false);
				flag2 = !flag3;
			}
			if (flag2)
			{
				return false;
			}
			num2 = ((b2 == 1) ? 29 : 37);
			if (b.Length < num2)
			{
				return false;
			}
			uint num3 = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(20, 4));
			int num4 = b[24];
			flag2 = ((num3 < 8000 || num3 > 192000) ? true : false);
			flag = flag2;
			if (!flag)
			{
				bool flag3 = (uint)(num4 - 1) <= 1u;
				flag = !flag3;
			}
			if (flag)
			{
				return false;
			}
			if (rate != num3 || channels != num4)
			{
				phase = (total = (count = 0));
				rate = (int)num3;
				channels = num4;
			}
			packetVersion = b2;
			if (b2 >= 2)
			{
				power = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(25, 4));
				noise = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(29, 4));
			}
		}
		else
		{
			if (num != 20557 || rate <= 0 || b[2] != packetVersion)
			{
				return false;
			}
			num2 = 13;
		}
		version = packetVersion;
		ReadOnlySpan<byte> readOnlySpan = b.Slice(num2);
		int num5 = channels * 2;
		if (readOnlySpan.Length == 0 || readOnlySpan.Length % num5 != 0)
		{
			return false;
		}
		if (metadataOnly)
		{
			return true;
		}
		int num6 = readOnlySpan.Length / num5;
		audio = new byte[(num6 * 12000 + phase) / rate * 2];
		int num7 = 0;
		for (int i = 0; i < readOnlySpan.Length; i += num5)
		{
			int num8 = BinaryPrimitives.ReadInt16BigEndian(readOnlySpan.Slice(i));
			if (channels == 2)
			{
				num8 = (num8 + BinaryPrimitives.ReadInt16BigEndian(readOnlySpan.Slice(i + 2))) / 2;
			}
			total += num8;
			count++;
			phase += 12000;
			while (phase >= rate)
			{
				BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(num7), (count == 0) ? ((short)num8) : ((short)(total / count)));
				num7 += 2;
				phase -= rate;
				total = (count = 0);
			}
		}
		return true;
	}
}
