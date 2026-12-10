using System.Runtime.InteropServices;

sealed class OpenAlPlayer : IAudioPlayer
{
    const string Library = "libopenal.so.1";
    const int Rate = 12000, Chunk = 960, Slots = 3;
    const int Mono16 = 0x1101, Gain = 0x100A, State = 0x1010, Playing = 0x1012,
        Queued = 0x1015, Processed = 0x1016, Connected = 0x313;
    readonly object gate = new();
    readonly byte[] pending = new byte[Chunk * 8];
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread worker;
    int head, length, failure;
    bool closed, flush;
    string? failureReason;
    float volume;
    public int FailureCode => Volatile.Read(ref failure);
    public string? FailureReason => Volatile.Read(ref failureReason);

    public OpenAlPlayer(double initialVolume)
    {
        volume = (float)Math.Clamp(initialVolume, 0, 1);
        worker = new Thread(Run) { IsBackground = true, Name = "Undercroft audio" };
        worker.Start();
        try { ready.Task.GetAwaiter().GetResult(); }
        catch { Dispose(); throw; }
    }
    public void Add(byte[] data)
    {
        lock (gate)
        {
            if (closed || failure != 0) return;
            int end = data.Length & ~1;
            int useful = Math.Min(end, pending.Length);
            int skip = Math.Max(0, length + useful - pending.Length);
            head = (head + skip) % pending.Length;
            length -= skip;
            int tail = (head + length) % pending.Length;
            int first = Math.Min(useful, pending.Length - tail);
            data.AsSpan(end - useful, first).CopyTo(pending.AsSpan(tail));
            data.AsSpan(end - useful + first, useful - first).CopyTo(pending);
            length += useful;
        }
    }
    public void Clear()
    {
        lock (gate) { head = length = 0; flush = true; Monitor.Pulse(gate); }
    }
    public void SetVolume(double value)
    {
        lock (gate) { volume = (float)Math.Clamp(value, 0, 1); Monitor.Pulse(gate); }
    }
    public void Dispose()
    {
        lock (gate) { if (closed) return; closed = true; Monitor.Pulse(gate); }
        worker.Join();
    }
    void CopyNext(byte[] target)
    {
        lock (gate)
        {
            int take = Math.Min(length, target.Length);
            int first = Math.Min(take, pending.Length - head);
            pending.AsSpan(head, first).CopyTo(target);
            pending.AsSpan(0, take - first).CopyTo(target.AsSpan(first));
            target.AsSpan(take).Clear();
            head = (head + take) % pending.Length;
            length -= take;
        }
    }
    void Run()
    {
        IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
        uint source = 0;
        var buffers = new uint[Slots];
        bool current = false;
        try
        {
            device = alcOpenDevice(IntPtr.Zero);
            if (device == IntPtr.Zero) throw new IOException("OpenAL could not open the default audio output. Check your sound device and audio session.");
            context = alcCreateContext(device, IntPtr.Zero);
            if (context == IntPtr.Zero || !alcMakeContextCurrent(context))
                throw new IOException("OpenAL could not start an audio session.");
            current = true;
            bool detectDisconnect = alcIsExtensionPresent(device, "ALC_EXT_disconnect");
            alGenSources(1, out source);
            alGenBuffers(buffers.Length, buffers);
            Check();
            var pcm = new byte[Chunk];
            void Enqueue(uint buffer)
            {
                CopyNext(pcm);
                alBufferData(buffer, Mono16, pcm, pcm.Length, Rate);
                alSourceQueueBuffers(source, 1, ref buffer);
            }
            float applied = -1;
            bool requeue = true;
            while (true)
            {
                float target; bool reset;
                lock (gate)
                {
                    if (closed) break;
                    target = volume;
                    reset = flush;
                    flush = false;
                }
                if (detectDisconnect)
                {
                    alcGetIntegerv(device, Connected, 1, out var connected);
                    if (connected == 0) throw new IOException("Audio output was disconnected.");
                }
                if (reset)
                {
                    alSourceStop(source);
                    alGetSourcei(source, Queued, out int count);
                    for (int i = 0; i < count; i++) alSourceUnqueueBuffers(source, 1, out _);
                    requeue = true;
                }
                if (target != applied) { alSourcef(source, Gain, target); applied = target; }
                if (requeue)
                {
                    foreach (uint buffer in buffers) Enqueue(buffer);
                    requeue = false;
                }
                else
                {
                    alGetSourcei(source, Processed, out int count);
                    for (int i = 0; i < count; i++)
                    {
                        alSourceUnqueueBuffers(source, 1, out uint buffer);
                        Enqueue(buffer);
                    }
                }
                alGetSourcei(source, State, out int state);
                if (state != Playing) alSourcePlay(source);
                Check();
                ready.TrySetResult();
                lock (gate) if (!closed && !flush && volume == applied) Monitor.Wait(gate, 20);
            }
        }
        catch (AudioException ex)
        {
            Volatile.Write(ref failureReason, ex.Message);
            Volatile.Write(ref failure, ex.Code);
            ready.TrySetException(ex);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref failureReason, ex is IOException ? ex.Message : "Could not use the default audio output.");
            Volatile.Write(ref failure, -1);
            ready.TrySetException(ex);
        }
        finally
        {
            if (current)
            {
                if (source != 0) alDeleteSources(1, ref source);
                if (Array.TrueForAll(buffers, x => x != 0)) alDeleteBuffers(buffers.Length, buffers);
                alcMakeContextCurrent(IntPtr.Zero);
            }
            if (context != IntPtr.Zero) alcDestroyContext(context);
            if (device != IntPtr.Zero) alcCloseDevice(device);
        }
    }
    static void Check() { int error = alGetError(); if (error != 0) throw new AudioException(error); }
    sealed class AudioException(int code) : IOException($"OpenAL error (0x{code:X}).") { public int Code { get; } = code; }

    [DllImport(Library)] static extern IntPtr alcOpenDevice(IntPtr name);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] static extern bool alcCloseDevice(IntPtr device);
    [DllImport(Library)] static extern IntPtr alcCreateContext(IntPtr device, IntPtr attributes);
    [DllImport(Library)] static extern void alcDestroyContext(IntPtr context);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] static extern bool alcMakeContextCurrent(IntPtr context);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] static extern bool alcIsExtensionPresent(IntPtr device, string name);
    [DllImport(Library)] static extern void alcGetIntegerv(IntPtr device, int parameter, int size, out int value);
    [DllImport(Library)] static extern void alGenSources(int count, out uint source);
    [DllImport(Library)] static extern void alDeleteSources(int count, ref uint source);
    [DllImport(Library)] static extern void alGenBuffers(int count, [Out] uint[] buffers);
    [DllImport(Library)] static extern void alDeleteBuffers(int count, uint[] buffers);
    [DllImport(Library)] static extern int alGetError();
    [DllImport(Library)] static extern void alBufferData(uint buffer, int format, byte[] data, int size, int sampleRate);
    [DllImport(Library)] static extern void alSourcef(uint source, int property, float value);
    [DllImport(Library)] static extern void alGetSourcei(uint source, int property, out int value);
    [DllImport(Library)] static extern void alSourceQueueBuffers(uint source, int count, ref uint buffer);
    [DllImport(Library)] static extern void alSourceUnqueueBuffers(uint source, int count, out uint buffer);
    [DllImport(Library)] static extern void alSourcePlay(uint source);
    [DllImport(Library)] static extern void alSourceStop(uint source);
}
