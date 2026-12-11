using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal sealed class OpenAlPlayer : IAudioPlayer, IDisposable
{
	private sealed class AudioException(int code) : IOException($"OpenAL error (0x{code:X}).")
	{
		public int Code { get; } = code;
	}

	private const string Library = "libopenal.so.1";

	private const int Rate = 12000;

	private const int Chunk = 960;

	private const int Slots = 3;

	private const int Mono16 = 4353;

	private const int Gain = 4106;

	private const int State = 4112;

	private const int Playing = 4114;

	private const int Queued = 4117;

	private const int Processed = 4118;

	private const int Connected = 787;

	private readonly object gate = new object();

	private readonly byte[] pending = new byte[7680];

	private readonly TaskCompletionSource ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly Thread worker;

	private int head;

	private int length;

	private int failure;

	private bool closed;

	private bool flush;

	private string? failureReason;

	private float volume;

	public int FailureCode => Volatile.Read(in failure);

	public string? FailureReason => Volatile.Read(in failureReason);

	public OpenAlPlayer(double initialVolume)
	{
		volume = (float)Math.Clamp(initialVolume, 0.0, 1.0);
		worker = new Thread(Run)
		{
			IsBackground = true,
			Name = "Undercroft audio"
		};
		worker.Start();
		try
		{
			ready.Task.GetAwaiter().GetResult();
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void Add(byte[] data)
	{
		lock (gate)
		{
			if (!closed && failure == 0)
			{
				int num = data.Length & -2;
				int num2 = Math.Min(num, pending.Length);
				int num3 = Math.Max(0, length + num2 - pending.Length);
				head = (head + num3) % pending.Length;
				length -= num3;
				int num4 = (head + length) % pending.Length;
				int num5 = Math.Min(num2, pending.Length - num4);
				data.AsSpan(num - num2, num5).CopyTo(pending.AsSpan(num4));
				data.AsSpan(num - num2 + num5, num2 - num5).CopyTo(pending);
				length += num2;
			}
		}
	}

	public void Clear()
	{
		lock (gate)
		{
			head = (length = 0);
			flush = true;
			Monitor.Pulse(gate);
		}
	}

	public void SetVolume(double value)
	{
		lock (gate)
		{
			volume = (float)Math.Clamp(value, 0.0, 1.0);
			Monitor.Pulse(gate);
		}
	}

	public void Dispose()
	{
		lock (gate)
		{
			if (closed)
			{
				return;
			}
			closed = true;
			Monitor.Pulse(gate);
		}
		worker.Join();
	}

	private void CopyNext(byte[] target)
	{
		lock (gate)
		{
			int num = Math.Min(length, target.Length);
			int num2 = Math.Min(num, pending.Length - head);
			pending.AsSpan(head, num2).CopyTo(target);
			pending.AsSpan(0, num - num2).CopyTo(target.AsSpan(num2));
			target.AsSpan(num).Clear();
			head = (head + num) % pending.Length;
			length -= num;
		}
	}

	private void Run()
	{
		nint num = IntPtr.Zero;
		nint num2 = IntPtr.Zero;
		uint source = 0u;
		uint[] array = new uint[3];
		bool flag = false;
		try
		{
			num = alcOpenDevice(IntPtr.Zero);
			if (num == IntPtr.Zero)
			{
				throw new IOException("OpenAL could not open the default audio output. Check your sound device and audio session.");
			}
			num2 = alcCreateContext(num, IntPtr.Zero);
			if (num2 == IntPtr.Zero || !alcMakeContextCurrent(num2))
			{
				throw new IOException("OpenAL could not start an audio session.");
			}
			flag = true;
			bool flag2 = alcIsExtensionPresent(num, "ALC_EXT_disconnect");
			alGenSources(1, out source);
			alGenBuffers(array.Length, array);
			Check();
			byte[] pcm = new byte[960];
			float num3 = -1f;
			bool flag3 = true;
			while (true)
			{
				float num4;
				bool flag4;
				lock (gate)
				{
					if (closed)
					{
						return;
					}
					num4 = volume;
					flag4 = flush;
					flush = false;
				}
				if (flag2)
				{
					alcGetIntegerv(num, 787, 1, out var value);
					if (value == 0)
					{
						break;
					}
				}
				if (flag4)
				{
					alSourceStop(source);
					alGetSourcei(source, 4117, out var value2);
					for (int i = 0; i < value2; i++)
					{
						alSourceUnqueueBuffers(source, 1, out var _);
					}
					flag3 = true;
				}
				if (num4 != num3)
				{
					alSourcef(source, 4106, num4);
					num3 = num4;
				}
				if (flag3)
				{
					uint[] array2 = array;
					foreach (uint buffer2 in array2)
					{
						Enqueue(buffer2);
					}
					flag3 = false;
				}
				else
				{
					alGetSourcei(source, 4118, out var value3);
					for (int k = 0; k < value3; k++)
					{
						alSourceUnqueueBuffers(source, 1, out var buffer3);
						Enqueue(buffer3);
					}
				}
				alGetSourcei(source, 4112, out var value4);
				if (value4 != 4114)
				{
					alSourcePlay(source);
				}
				Check();
				ready.TrySetResult();
				lock (gate)
				{
					if (!closed && !flush && volume == num3)
					{
						Monitor.Wait(gate, 20);
					}
				}
			}
			throw new IOException("Audio output was disconnected.");
			void Enqueue(uint buffer4)
			{
				CopyNext(pcm);
				alBufferData(buffer4, 4353, pcm, pcm.Length, 12000);
				alSourceQueueBuffers(source, 1, ref buffer4);
			}
		}
		catch (AudioException ex)
		{
			Volatile.Write(ref failureReason, ex.Message);
			Volatile.Write(ref failure, ex.Code);
			ready.TrySetException(ex);
		}
		catch (Exception ex2)
		{
			Volatile.Write(ref failureReason, (ex2 is IOException) ? ex2.Message : "Could not use the default audio output.");
			Volatile.Write(ref failure, -1);
			ready.TrySetException(ex2);
		}
		finally
		{
			if (flag)
			{
				if (source != 0)
				{
					alDeleteSources(1, ref source);
				}
				if (Array.TrueForAll(array, (uint x) => x != 0))
				{
					alDeleteBuffers(array.Length, array);
				}
				alcMakeContextCurrent(IntPtr.Zero);
			}
			if (num2 != IntPtr.Zero)
			{
				alcDestroyContext(num2);
			}
			if (num != IntPtr.Zero)
			{
				alcCloseDevice(num);
			}
		}
	}

	private static void Check()
	{
		int num = alGetError();
		if (num != 0)
		{
			throw new AudioException(num);
		}
	}

	[DllImport("libopenal.so.1")]
	private static extern nint alcOpenDevice(nint name);

	[DllImport("libopenal.so.1")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool alcCloseDevice(nint device);

	[DllImport("libopenal.so.1")]
	private static extern nint alcCreateContext(nint device, nint attributes);

	[DllImport("libopenal.so.1")]
	private static extern void alcDestroyContext(nint context);

	[DllImport("libopenal.so.1")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool alcMakeContextCurrent(nint context);

	[DllImport("libopenal.so.1")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool alcIsExtensionPresent(nint device, string name);

	[DllImport("libopenal.so.1")]
	private static extern void alcGetIntegerv(nint device, int parameter, int size, out int value);

	[DllImport("libopenal.so.1")]
	private static extern void alGenSources(int count, out uint source);

	[DllImport("libopenal.so.1")]
	private static extern void alDeleteSources(int count, ref uint source);

	[DllImport("libopenal.so.1")]
	private static extern void alGenBuffers(int count, [Out] uint[] buffers);

	[DllImport("libopenal.so.1")]
	private static extern void alDeleteBuffers(int count, uint[] buffers);

	[DllImport("libopenal.so.1")]
	private static extern int alGetError();

	[DllImport("libopenal.so.1")]
	private static extern void alBufferData(uint buffer, int format, byte[] data, int size, int sampleRate);

	[DllImport("libopenal.so.1")]
	private static extern void alSourcef(uint source, int property, float value);

	[DllImport("libopenal.so.1")]
	private static extern void alGetSourcei(uint source, int property, out int value);

	[DllImport("libopenal.so.1")]
	private static extern void alSourceQueueBuffers(uint source, int count, ref uint buffer);

	[DllImport("libopenal.so.1")]
	private static extern void alSourceUnqueueBuffers(uint source, int count, out uint buffer);

	[DllImport("libopenal.so.1")]
	private static extern void alSourcePlay(uint source);

	[DllImport("libopenal.so.1")]
	private static extern void alSourceStop(uint source);
}
