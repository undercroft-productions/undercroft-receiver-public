using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;

namespace Undercroft.Images;

internal static class WavReplay
{
	private const int MaximumSeconds = 1200;

	private const long MaximumFileBytes = 536870912L;

	private const int ChunkLimit = 512;

	public static void Play(string path, double skipSeconds, Func<byte[], bool> consume, CancellationToken token)
	{
		using FileStream source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
		Play(source, skipSeconds, consume, token);
	}

	internal static void Play(Stream source, double skipSeconds, Func<byte[], bool> consume, CancellationToken token)
	{
		if (!source.CanSeek || source.Length < 12 || source.Length > 536870912)
		{
			throw new InvalidDataException("Choose a standard WAV under 512 MiB.");
		}
		if (!double.IsFinite(skipSeconds) || skipSeconds < 0.0 || skipSeconds > 1200.0)
		{
			throw new InvalidDataException("The start offset is outside the replay limit.");
		}
		Span<byte> buffer = stackalloc byte[12];
		source.ReadExactly(buffer);
		if (!((ReadOnlySpan<byte>)buffer.Slice(0, 4)).SequenceEqual("RIFF"u8) || !((ReadOnlySpan<byte>)buffer.Slice(8, 4)).SequenceEqual("WAVE"u8))
		{
			throw new InvalidDataException("This is not a standard RIFF WAV file.");
		}
		long num = 8L + (long)BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
		if (num > source.Length || num < 12)
		{
			throw new InvalidDataException("The WAV header is truncated.");
		}
		int num2 = 0;
		int bits = 0;
		int channels = 0;
		int format = 0;
		int stride = 0;
		long num3 = -1L;
		long num4 = 0L;
		Span<byte> buffer2 = stackalloc byte[8];
		Span<byte> span = stackalloc byte[40];
		int num5 = 0;
		while (source.Position + 8 <= num && (num2 == 0 || num3 < 0))
		{
			token.ThrowIfCancellationRequested();
			if (num5 >= 512)
			{
				throw new InvalidDataException("The WAV has too many header chunks.");
			}
			source.ReadExactly(buffer2);
			long num6 = BinaryPrimitives.ReadUInt32LittleEndian(buffer2.Slice(4));
			long position = source.Position;
			long num7 = position + num6 + (num6 & 1);
			if (num7 > num)
			{
				throw new InvalidDataException("A WAV chunk is truncated.");
			}
			if (((ReadOnlySpan<byte>)buffer2.Slice(0, 4)).SequenceEqual("fmt "u8) && num2 == 0)
			{
				if (num6 < 16)
				{
					throw new InvalidDataException("The WAV audio format is missing.");
				}
				int num8 = (int)Math.Min(span.Length, num6);
				source.ReadExactly(span.Slice(0, num8));
				format = BinaryPrimitives.ReadUInt16LittleEndian(span);
				channels = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(2));
				uint num9 = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4));
				stride = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(12));
				bits = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(14));
				if (format == 65534 && num8 >= 40 && BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(16)) >= 22 && ((ReadOnlySpan<byte>)span.Slice(26, 14)).SequenceEqual((ReadOnlySpan<byte>)new byte[14]
				{
					0, 0, 0, 0, 16, 0, 128, 0, 0, 170,
					0, 56, 155, 113
				}))
				{
					format = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(24));
				}
				int num10 = channels;
				bool flag = (uint)(num10 - 1) <= 1u;
				bool flag2 = !flag;
				if (!flag2)
				{
					bool flag3 = ((num9 < 8000 || num9 > 96000) ? true : false);
					flag2 = flag3;
				}
				bool flag4 = flag2;
				if (!flag4)
				{
					bool flag3 = format == 1;
					if (flag3)
					{
						bool flag5;
						switch (bits)
						{
						case 8:
						case 16:
						case 24:
						case 32:
							flag5 = true;
							break;
						default:
							flag5 = false;
							break;
						}
						flag3 = flag5;
					}
					flag4 = !flag3 && (format != 3 || bits != 32);
				}
				if (flag4 || stride != channels * (bits / 8))
				{
					throw new InvalidDataException("Use mono or stereo PCM WAV (8–96 kHz) or 32-bit float WAV.");
				}
				num2 = (int)num9;
			}
			else if (((ReadOnlySpan<byte>)buffer2.Slice(0, 4)).SequenceEqual("data"u8) && num3 < 0)
			{
				num3 = position;
				num4 = num6;
			}
			source.Position = num7;
			num5++;
		}
		if (num2 == 0 || num3 < 0 || num4 < stride || num4 % stride != 0L)
		{
			throw new InvalidDataException("The WAV has no complete audio frames.");
		}
		long num11 = num4 / stride;
		long num12 = (long)(skipSeconds * (double)num2);
		if (num12 >= num11)
		{
			throw new InvalidDataException("The start time is past the end of the WAV.");
		}
		long num13 = num11 - num12;
		if (num13 > 1200L * (long)num2)
		{
			throw new InvalidDataException("Replay supports up to 20 minutes from the selected start time.");
		}
		source.Position = num3 + num12 * stride;
		int sampleBytes = bits / 8;
		int pageFrames = 4096;
		byte[] page = new byte[pageFrames * stride];
		byte[] array = new byte[2400];
		long remaining = num13;
		int pageOffset = 0;
		int pageBytes = 0;
		long num14 = 0L;
		long num15 = (num13 * 12000 + num2 - 1) / num2;
		double num16 = ReadFrame();
		double num17 = ((num13 > 1) ? ReadFrame() : num16);
		int num18 = 0;
		for (long num19 = 0L; num19 < num15; num19++)
		{
			long num20 = num19 * num2;
			long num21 = num20 / 12000;
			while (num14 < num21)
			{
				num14++;
				num16 = num17;
				num17 = ((num14 + 1 < num13) ? ReadFrame() : num16);
			}
			double num22 = (double)(num20 % 12000) / 12000.0;
			short value = (short)Math.Clamp(Math.Round(num16 + (num17 - num16) * num22), -32768.0, 32767.0);
			BinaryPrimitives.WriteInt16LittleEndian(array.AsSpan(num18), value);
			num18 += 2;
			if (num18 == array.Length)
			{
				token.ThrowIfCancellationRequested();
				if (!consume(array))
				{
					return;
				}
				num18 = 0;
			}
		}
		if (num18 > 0)
		{
			token.ThrowIfCancellationRequested();
			consume(array[..num18]);
		}
		double ReadFrame()
		{
			if (pageOffset >= pageBytes)
			{
				token.ThrowIfCancellationRequested();
				int num23 = (int)Math.Min(pageFrames, remaining);
				if (num23 == 0)
				{
					return 0.0;
				}
				pageBytes = num23 * stride;
				source.ReadExactly(page.AsSpan(0, pageBytes));
				remaining -= num23;
				pageOffset = 0;
			}
			double num24 = ReadSample(page.AsSpan(pageOffset, sampleBytes), format, bits);
			if (channels == 2)
			{
				num24 = (num24 + ReadSample(page.AsSpan(pageOffset + sampleBytes, sampleBytes), format, bits)) * 0.5;
			}
			pageOffset += stride;
			return num24;
		}
	}

	private static double ReadSample(ReadOnlySpan<byte> sample, int format, int bits)
	{
		if (format == 3)
		{
			float num = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(sample));
			if (!float.IsFinite(num))
			{
				return 0.0;
			}
			return (double)Math.Clamp(num, -1f, 1f) * 32768.0;
		}
		return bits switch
		{
			8 => (sample[0] - 128) * 256,
			16 => BinaryPrimitives.ReadInt16LittleEndian(sample),
			24 => (double)(((sample[0] << 8) | (sample[1] << 16) | (sample[2] << 24)) >> 8) / 256.0,
			_ => (double)BinaryPrimitives.ReadInt32LittleEndian(sample) / 65536.0,
		};
	}
}
