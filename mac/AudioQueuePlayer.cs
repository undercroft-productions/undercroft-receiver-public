using System.Runtime.InteropServices;

interface IAudioPlayer : IDisposable
{
    int FailureCode { get; }
    void Add(byte[] data);
    void Clear();
    void SetVolume(double value);
}
sealed class AudioQueuePlayer : IAudioPlayer
{
    const string AudioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    const int Chunk = 1200; // 50 ms, mono at 12 kHz.
    readonly byte[] pending = new byte[Chunk * 10];
    readonly object gate = new();
    readonly OutputCallback callback;
    IntPtr queue;
    int head, length;
    bool closing;
    int failureCode;
    public int FailureCode => Volatile.Read(ref failureCode);
    float volume = 0.65f;
    public AudioQueuePlayer(double initialVolume = 0.65)
    {
        volume = (float)Math.Clamp(initialVolume, 0, 1);
        callback = Refill;
        var format = new StreamFormat { Rate = 12000, Id = 0x6c70636d, Flags = 12,
            BytesPerPacket = 2, FramesPerPacket = 1, BytesPerFrame = 2, Channels = 1, Bits = 16 };
        try
        {
            Check(AudioQueueNewOutput(ref format, callback, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out queue));
            Check(AudioQueueSetParameter(queue, 1, volume));
            for (int i = 0; i < 3; i++)
            {
                Check(AudioQueueAllocateBuffer(queue, Chunk, out var buffer));
                Check(Fill(queue, buffer));
            }
            Check(AudioQueueStart(queue, IntPtr.Zero));
        }
        catch { Dispose(); throw; }
    }
    public void Add(byte[] data)
    {
        lock (gate)
        {
            if (closing || failureCode != 0) return;
            int useful = Math.Min(data.Length & ~1, pending.Length);
            var source = data.AsSpan((data.Length & ~1) - useful, useful);
            int skip = Math.Max(0, length + useful - pending.Length);
            head = (head + skip) % pending.Length;
            length -= skip;
            int tail = (head + length) % pending.Length;
            int first = Math.Min(source.Length, pending.Length - tail);
            source[..first].CopyTo(pending.AsSpan(tail));
            source[first..].CopyTo(pending);
            length += useful;
        }
    }
    public void Clear() { lock (gate) { head = length = 0; } }
    public void SetVolume(double value)
    {
        lock (gate)
        {
            volume = (float)Math.Clamp(value, 0, 1);
            if (!closing && failureCode == 0) RecordFailure(AudioQueueSetParameter(queue, 1, volume));
        }
    }
    void Refill(IntPtr user, IntPtr instance, IntPtr buffer)
    {
        lock (gate) { if (!closing && failureCode == 0) RecordFailure(Fill(instance, buffer)); }
    }
    // Native callbacks only latch the first error; the UI owns session cleanup.
    void RecordFailure(int code) { if (code != 0) Volatile.Write(ref failureCode, code); }
    unsafe int Fill(IntPtr instance, IntPtr buffer)
    {
        // AudioQueueBuffer's 64-bit C layout: capacity (UInt32), data pointer, byte size (UInt32).
        var output = new Span<byte>((void*)Marshal.ReadIntPtr(buffer, 8), Chunk);
        int take = Math.Min(length, Chunk);
        int first = Math.Min(take, pending.Length - head);
        pending.AsSpan(head, first).CopyTo(output);
        pending.AsSpan(0, take - first).CopyTo(output[first..]);
        output[take..].Clear();
        head = (head + take) % pending.Length;
        length -= take;
        Marshal.WriteInt32(buffer, 16, Chunk);
        return AudioQueueEnqueueBuffer(instance, buffer, 0, IntPtr.Zero);
    }
    static void Check(int code) { if (code != 0) throw new IOException($"Core Audio error ({code})."); }
    public void Dispose()
    {
        lock (gate) { if (closing) return; closing = true; }
        if (queue != IntPtr.Zero) AudioQueueDispose(queue, 1);
        queue = IntPtr.Zero;
        GC.KeepAlive(callback);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct StreamFormat { public double Rate; public uint Id, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void OutputCallback(IntPtr user, IntPtr queue, IntPtr buffer);
    [DllImport(AudioToolbox)] static extern int AudioQueueNewOutput(ref StreamFormat format, OutputCallback callback, IntPtr user, IntPtr runLoop, IntPtr runLoopMode, uint flags, out IntPtr queue);
    [DllImport(AudioToolbox)] static extern int AudioQueueAllocateBuffer(IntPtr queue, uint bytes, out IntPtr buffer);
    [DllImport(AudioToolbox)] static extern int AudioQueueEnqueueBuffer(IntPtr queue, IntPtr buffer, uint count, IntPtr packetDescriptions);
    [DllImport(AudioToolbox)] static extern int AudioQueueStart(IntPtr queue, IntPtr timestamp);
    [DllImport(AudioToolbox)] static extern int AudioQueueDispose(IntPtr queue, byte immediate);
    [DllImport(AudioToolbox)] static extern int AudioQueueSetParameter(IntPtr queue, uint parameter, float value);
}
