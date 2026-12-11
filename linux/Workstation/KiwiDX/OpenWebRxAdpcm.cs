using System;
using System.Buffers.Binary;
using System.IO;

namespace KiwiDX;

internal sealed class OpenWebRxAdpcm
{
	private int predictor;

	private int index;

	private int phase;

	private int matched;

	private int headerLength;

	private int remaining;

	private readonly byte[] header = new byte[4];

	private static readonly int[] adjust = new int[8] { -1, -1, -1, -1, 2, 4, 6, 8 };

	private static readonly int[] steps = new int[89]
	{
		7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
		19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
		50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
		130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
		337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
		876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
		2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
		5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
		15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
	};

	private short Nibble(int n)
	{
		int num = steps[index];
		int num2 = num / 8;
		if ((n & 1) != 0)
		{
			num2 += num / 4;
		}
		if ((n & 2) != 0)
		{
			num2 += num / 2;
		}
		if ((n & 4) != 0)
		{
			num2 += num;
		}
		predictor = Math.Clamp(predictor + (((n & 8) != 0) ? (-num2) : num2), -32768, 32767);
		index = Math.Clamp(index + adjust[n & 7], 0, 88);
		return (short)predictor;
	}

	public short[] Decode(ReadOnlySpan<byte> bytes)
	{
		short[] array = new short[bytes.Length * 2];
		for (int i = 0; i < bytes.Length; i++)
		{
			array[i * 2] = Nibble(bytes[i] & 0xF);
			array[i * 2 + 1] = Nibble(bytes[i] >> 4);
		}
		return array;
	}

	public byte[] DecodeAudio(ReadOnlySpan<byte> bytes)
	{
		using MemoryStream memoryStream = new MemoryStream();
		ReadOnlySpan<byte> readOnlySpan = bytes;
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			byte b = readOnlySpan[i];
			if (phase == 0)
			{
				if (b == "SYNC"[matched])
				{
					matched++;
				}
				else
				{
					matched = ((b == 83) ? 1 : 0);
				}
				if (matched == 4)
				{
					phase = 1;
					headerLength = 0;
					matched = 0;
				}
			}
			else if (phase == 1)
			{
				header[headerLength++] = b;
				if (headerLength == 4)
				{
					index = BinaryPrimitives.ReadInt16LittleEndian(header);
					predictor = BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(2));
					int num = index;
					if ((num < 0 || num > 88) ? true : false)
					{
						throw new IOException("Invalid ADPCM state.");
					}
					remaining = 1001;
					phase = 2;
				}
			}
			else
			{
				short num2 = Nibble(b & 0xF);
				short num3 = Nibble(b >> 4);
				memoryStream.WriteByte((byte)num2);
				memoryStream.WriteByte((byte)(num2 >> 8));
				memoryStream.WriteByte((byte)num3);
				memoryStream.WriteByte((byte)(num3 >> 8));
				if (--remaining == 0)
				{
					phase = 0;
				}
			}
		}
		return memoryStream.ToArray();
	}
}
