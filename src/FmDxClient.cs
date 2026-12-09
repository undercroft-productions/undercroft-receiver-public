// Independently implemented from the publicly observable FM-DX Webserver wire protocol:
// https://github.com/NoobishSVK/fm-dx-webserver/tree/26ca0d2391d272a218c517b6fcf999776d06c672
using System.Buffers.Binary;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using NAudio.FileFormats.Mp3;
using NAudio.Wave;

internal sealed class FmDxClient : IPreviewReceiverClient
{
    private readonly ClientWebSocket control = new(), stream = new();
    private readonly Func<Mp3Frame, IMp3FrameDecompressor> createDecoder;
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<double> tunes = Channel.CreateBounded<double>(new BoundedChannelOptions(1)
        { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly TaskCompletionSource audioReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<FmDxReading> controlReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? readControl, readAudio, writeTunes;
    private bool publicTuning = true;
    private int disposed, failed, sampleRate;
    private long lastTune;
    private double requestedHz, actualHz;
    private string lastStatus = "";

    public FmDxClient() : this(frame => new DmoMp3FrameDecompressor(new Mp3WaveFormat(
        frame.SampleRate, frame.ChannelMode == ChannelMode.Mono ? 1 : 2, frame.FrameLength, frame.BitRate))) { }

    internal FmDxClient(Func<Mp3Frame, IMp3FrameDecompressor> createDecoder) => this.createDecoder = createDecoder;

    public bool IsConnected => !stop.IsCancellationRequested && control.State == WebSocketState.Open &&
        stream.State == WebSocketState.Open && audioReady.Task.IsCompletedSuccessfully && controlReady.Task.IsCompletedSuccessfully;
    public int AudioSampleRate => Volatile.Read(ref sampleRate);
    public double ReportedFrequencyHz => Volatile.Read(ref actualHz);
    public event Action<byte[]>? Audio;
    // The FM-DX control protocol exposes one tuner, not a spectrum. Its RF reading is
    // relative and not necessarily calibrated, so do not feed it to the dBm meter.
    public event Action<byte[]>? Spectrum { add { } remove { } }
    public event Action<double>? Level { add { } remove { } }
    public event Action<string>? Disconnected, Status;

    public async Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken = default)
    {
        var uri = FmDxWire.BaseUri(address);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            // Read the public landing page only to recognize a locked tuner. No cookies,
            // account credentials, redirects, or admin commands are used.
            publicTuning = await FmDxWire.CheckPublicTuningAsync(uri, timeout.Token).ConfigureAwait(false);
            control.Options.SetRequestHeader("Origin", uri.GetLeftPart(UriPartial.Authority));
            stream.Options.SetRequestHeader("Origin", uri.GetLeftPart(UriPartial.Authority));
            await control.ConnectAsync(FmDxWire.SocketUri(uri, "text"), timeout.Token).ConfigureAwait(false);
            readControl = Task.Run(ReadControl);
            var initial = await controlReady.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            await stream.ConnectAsync(FmDxWire.SocketUri(uri, "audio"), timeout.Token).ConfigureAwait(false);
            var request = Encoding.UTF8.GetBytes("{\"type\":\"fallback\",\"data\":\"mp3\"}");
            await stream.SendAsync(request.AsMemory(), WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);
            readAudio = Task.Run(ReadAudio);
            writeTunes = Task.Run(WriteTunes);
            if (FmDxWire.ValidFrequency(hz) && Math.Abs(initial.FrequencyHz - hz) > 500)
                Tune(hz, mode, bandwidth);
            await audioReady.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("FM-DX did not provide tuner data and MP3 audio. Try another public receiver.");
        }
    }

    public void Tune(double hz, string mode, int bandwidth)
    {
        if (FmDxWire.ValidFrequency(hz) && !stop.IsCancellationRequested)
            tunes.Writer.TryWrite(hz);
    }
    public void SetView(double centerHz, double spanHz) { }

    private async Task WriteTunes()
    {
        try
        {
            await foreach (var queued in tunes.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                var hz = queued;
                while (tunes.Reader.TryRead(out var latest)) hz = latest;
                if (!publicTuning)
                {
                    Status?.Invoke("FM-DX: operator has locked tuning. Audio follows the shared receiver.");
                }
                else if (Math.Abs(Volatile.Read(ref actualHz) - hz) > 500)
                {
                    Volatile.Write(ref requestedHz, hz);
                    Volatile.Write(ref lastTune, Environment.TickCount64);
                    var data = Encoding.ASCII.GetBytes(FmDxWire.TuneCommand(hz));
                    await control.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
                }
                await Task.Delay(160, stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (stop.IsCancellationRequested || ex is IOException or WebSocketException or InvalidOperationException)
        { Fail(ex); }
    }

    private async Task ReadControl()
    {
        try
        {
            var chunk = new byte[8192];
            using var message = new MemoryStream();
            while (!stop.IsCancellationRequested)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                idle.CancelAfter(TimeSpan.FromSeconds(25));
                var part = await control.ReceiveAsync(chunk.AsMemory(), idle.Token).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) throw new IOException("FM-DX tuner closed the connection.");
                if (part.MessageType != WebSocketMessageType.Text || message.Length + part.Count > 65536)
                    throw new IOException("Invalid FM-DX tuner message.");
                message.Write(chunk, 0, part.Count);
                if (!part.EndOfMessage) continue;
                var data = message.GetBuffer().AsMemory(0, (int)message.Length);
                if (data.Span.SequenceEqual("KICK"u8))
                    throw new IOException("The FM-DX operator ended this connection.");
                if (FmDxWire.TryRead(data, out var reading))
                {
                    Volatile.Write(ref actualHz, reading.FrequencyHz);
                    controlReady.TrySetResult(reading);
                    var target = Volatile.Read(ref requestedHz);
                    if (Math.Abs(reading.FrequencyHz - target) <= 500) Volatile.Write(ref requestedHz, 0);
                    var waiting = target > 0 && Math.Abs(reading.FrequencyHz - target) > 500;
                    string info = "FM-DX " + (reading.FrequencyHz / 1e6).ToString("0.000", CultureInfo.InvariantCulture) + " MHz";
                    if (!publicTuning) info += " · listen only (locked)";
                    else if (waiting && Environment.TickCount64 - Volatile.Read(ref lastTune) >= 2000)
                        info += " · tune not confirmed (shared tuner)";
                    if (reading.Label.Length > 0) info += " · " + reading.Label;
                    if (info != lastStatus) { lastStatus = info; Status?.Invoke(info); }
                }
                message.SetLength(0);
            }
        }
        catch (Exception ex) when (stop.IsCancellationRequested || ex is IOException or WebSocketException or InvalidOperationException or OperationCanceledException)
        {
            Fail(ex is OperationCanceledException && !stop.IsCancellationRequested
                ? new IOException("FM-DX tuner stopped sending status.") : ex);
        }
    }

    private async Task ReadAudio()
    {
        IMp3FrameDecompressor? decoder = null;
        try
        {
            // WebSocket fragments and MPEG frames have independent boundaries.
            const int readSize = 16 * 1024;
            var bytes = new byte[2 * readSize + 8];
            var pending = 0;
            var pcm = new byte[32 * 1024];
            while (!stop.IsCancellationRequested)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                idle.CancelAfter(TimeSpan.FromSeconds(15));
                var part = await stream.ReceiveAsync(bytes.AsMemory(pending, readSize), idle.Token).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) throw new IOException("FM-DX audio stream closed.");
                if (part.MessageType != WebSocketMessageType.Binary) continue;
                pending += part.Count;
                using var data = new MemoryStream(bytes, 0, pending, writable: false);
                var keep = 0;
                while (data.Position + 4 <= data.Length)
                {
                    var endOfLast = (int)data.Position;
                    var header = Mp3Frame.LoadFromStream(data, readData: false);
                    if (header is null) { keep = Math.Max(endOfLast, pending - 3); break; }
                    if (header.MpegLayer != MpegLayer.Layer3)
                    {
                        data.Position = header.FileOffset + 1;
                        keep = (int)data.Position;
                        continue;
                    }
                    if (data.Position > data.Length) { keep = (int)header.FileOffset; break; }
                    if (decoder is null || header.FileOffset != endOfLast)
                    {
                        // A listener can join in the middle of a frame. An accidental sync
                        // word in compressed audio must not select or initialize the decoder.
                        var nextOffset = data.Position;
                        if (nextOffset + 4 > data.Length) { keep = (int)header.FileOffset; break; }
                        var next = Mp3Frame.LoadFromStream(data, readData: false);
                        if (next is null || next.FileOffset != nextOffset || next.MpegLayer != MpegLayer.Layer3 ||
                            next.SampleRate != header.SampleRate ||
                            (next.ChannelMode == ChannelMode.Mono) != (header.ChannelMode == ChannelMode.Mono))
                        {
                            data.Position = header.FileOffset + 1;
                            keep = (int)data.Position;
                            continue;
                        }
                    }
                    data.Position = header.FileOffset;
                    var frame = Mp3Frame.LoadFromStream(data)!;
                    keep = (int)data.Position;
                    int channels = frame.ChannelMode == ChannelMode.Mono ? 1 : 2;
                    if (decoder is null)
                    {
                        try
                        {
                            decoder = createDecoder(frame);
                        }
                        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException or NotSupportedException or NAudio.MmException)
                        {
                            throw new IOException("Windows MP3 decoder unavailable or incompatible for this FM-DX stream.", ex);
                        }
                        Volatile.Write(ref sampleRate, decoder.OutputFormat.SampleRate);
                    }
                    if (frame.SampleRate != decoder.OutputFormat.SampleRate || channels != decoder.OutputFormat.Channels)
                        throw new IOException("FM-DX audio format changed. Reconnect to resume.");
                    var count = decoder.DecompressFrame(frame, pcm, 0);
                    if (count <= 0) continue;
                    var mono = FmDxWire.ToMono(pcm.AsSpan(0, count), channels);
                    audioReady.TrySetResult();
                    Audio?.Invoke(mono);
                }
                if (keep > 0)
                {
                    Buffer.BlockCopy(bytes, keep, bytes, 0, pending - keep);
                    pending -= keep;
                }
                if (pending > readSize) throw new IOException("Invalid FM-DX MP3 frame.");
            }
        }
        catch (Exception ex) when (stop.IsCancellationRequested || ex is IOException or WebSocketException or InvalidOperationException or OperationCanceledException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Fail(ex is OperationCanceledException && !stop.IsCancellationRequested
                ? new IOException("FM-DX receiver stopped sending MP3 audio.") : ex);
        }
        finally { decoder?.Dispose(); }
    }

    private void Fail(Exception ex)
    {
        if (stop.IsCancellationRequested || Interlocked.Exchange(ref failed, 1) != 0) return;
        audioReady.TrySetException(ex);
        controlReady.TrySetException(ex);
        stop.Cancel();
        control.Abort();
        stream.Abort();
        Disconnected?.Invoke(ex.Message);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        tunes.Writer.TryComplete();
        control.Abort();
        stream.Abort();
        try { await Task.WhenAll(readControl ?? Task.CompletedTask, readAudio ?? Task.CompletedTask, writeTunes ?? Task.CompletedTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        finally
        {
            control.Dispose();
            stream.Dispose();
            stop.Dispose();
        }
    }
}

internal sealed record FmDxReading(double FrequencyHz, string Label);

internal static class FmDxWire
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 };

    internal static Uri BaseUri(string address)
    {
        if (!Discovery.Validate(address, out var uri) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Use the FM-DX receiver’s HTTP or HTTPS address (without a query or fragment).");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    internal static Uri SocketUri(Uri uri, string endpoint) =>
        new UriBuilder(new Uri(uri, endpoint)) { Scheme = uri.Scheme == "https" ? "wss" : "ws" }.Uri;

    internal static async Task<bool> CheckPublicTuningAsync(Uri uri, CancellationToken cancellationToken)
    {
        var html = await Http.GetStringAsync(new Uri(uri, "?noPlugins=true"), cancellationToken).ConfigureAwait(false);
        return !html.Contains("class=\"tuner-status ", StringComparison.Ordinal) &&
               !html.Contains("Only people with tune password can tune.", StringComparison.OrdinalIgnoreCase) &&
               !html.Contains("Tuner is currently locked to admin.", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool ValidFrequency(double hz) => hz is >= 87_500_000 and <= 108_000_000;
    internal static string TuneCommand(double hz) => !ValidFrequency(hz)
        ? throw new ArgumentOutOfRangeException(nameof(hz))
        : "T" + Math.Round(hz / 1000).ToString("0", CultureInfo.InvariantCulture);

    internal static bool TryRead(ReadOnlyMemory<byte> data, out FmDxReading reading)
    {
        reading = new(0, "");
        try
        {
            using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 12 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("freq", out var raw)
                || !double.TryParse(raw.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz)
                || mhz is < 0.1 or > 108 || !double.IsFinite(mhz))
                return false;
            var parts = new[] { Field(root, "ps", 16), Field(root, "lps", 64), Field(root, "rt0", 64), Field(root, "rt1", 64) };
            reading = new(mhz * 1e6, string.Join(" · ", parts.Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)));
            return true;
        }
        catch (JsonException) { return false; }
    }

    internal static string Field(JsonElement root, string key, int limit) =>
        root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? new string((v.GetString() ?? "").Take(limit).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray()).Trim()
            : "";

    internal static byte[] ToMono(ReadOnlySpan<byte> pcm, int channels)
    {
        if (channels == 1 && pcm.Length % 2 == 0) return pcm.ToArray();
        if (channels != 2 || pcm.Length % 4 != 0) throw new IOException("Invalid FM-DX PCM frame.");
        var mono = new byte[pcm.Length / 2];
        for (var i = 0; i < mono.Length; i += 2)
        {
            var pair = pcm[(i * 2)..];
            var sample = (short)((BinaryPrimitives.ReadInt16LittleEndian(pair) + BinaryPrimitives.ReadInt16LittleEndian(pair[2..])) / 2);
            BinaryPrimitives.WriteInt16LittleEndian(mono.AsSpan(i), sample);
        }
        return mono;
    }
}
