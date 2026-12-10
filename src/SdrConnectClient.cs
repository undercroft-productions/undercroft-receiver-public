// SDRplay's published SDRconnect WebSocket API (1.0.4):
// https://sdrplay.com/websocket-api/
// Independently implemented; no SDRplay SDK or example code is bundled.
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

internal sealed class SdrConnectClient : IPreviewReceiverClient
{
    private const int MaximumMessageBytes = 1_048_576;
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(12);
    private readonly ClientWebSocket socket = new();
    private readonly CancellationTokenSource stop = new();
    private readonly CancellationTokenSource audioDeadline;
    private readonly TimeSpan audioIdleLimit;
    public SdrConnectClient(TimeSpan? audioIdleLimit = null)
    {
        this.audioIdleLimit = audioIdleLimit ?? TimeSpan.FromSeconds(18);
        audioDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    }
    private readonly TaskCompletionSource firstAudio = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<Settings> tuning = Channel.CreateBounded<Settings>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly SdrConnectAudio audioFormat = new();
    private readonly object sync = new();
    private Task? receiving, sending;
    private Settings current;
    private double center, sampleRate, frequency, viewCenter, viewSpan, requestedCenter;
    private bool gotSpectrum;
    private int disposing, streamReady, failureReported;
    public bool IsConnected => socket.State == WebSocketState.Open && !stop.IsCancellationRequested;
    public int AudioSampleRate => SdrConnectAudio.OutputSampleRate;
    public double Center { get { lock(sync) return center; } }
    public double SampleRate { get { lock(sync) return sampleRate; } }
    public double Frequency { get { lock(sync) return frequency; } }
    public event Action<byte[]>? Audio, Spectrum;
    public event Action<double>? Level;
    public event Action<string>? Status, Disconnected;
    public event Action<double,double,double>? Configuration;
    private readonly record struct Settings(long Hertz, string Mode, int Bandwidth);

    public static Uri Endpoint(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("ws" or "wss" or "http" or "https") ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Enter an SDRconnect WebSocket URL such as ws://127.0.0.1:5454.");
        var builder = new UriBuilder(uri) { Scheme = uri.Scheme is "wss" or "https" ? "wss" : "ws" };
        if (uri.IsDefaultPort && !HasPort(address)) builder.Port = 5454;
        return builder.Uri;

        // Uri.IsDefaultPort is also true when an explicit :80/:443 was entered.
        static bool HasPort(string address)
        {
            var rest = address.Trim().AsSpan();
            rest = rest[(rest.IndexOf("://", StringComparison.Ordinal) + 3)..];
            int slash = rest.IndexOf('/');
            if (slash >= 0) rest = rest[..slash];
            int bracket = rest.LastIndexOf(']');
            return rest[(bracket+1)..].Contains(':');
        }
    }

    Task IPreviewReceiverClient.ConnectAsync(string address, double hz, string mode, int bandwidth) =>
        ConnectAsync(address, hz, mode, bandwidth, CancellationToken.None);

    public async Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken = default)
    {
        current = Validate(hz, mode, bandwidth);
        frequency = current.Hertz;
        var endpoint = Endpoint(address);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        timeout.CancelAfter(StartupLimit);
        try
        {
            await socket.ConnectAsync(endpoint, timeout.Token).ConfigureAwait(false);
            receiving = Receive();
            await Send("device_stream_enable", "", "true", timeout.Token).ConfigureAwait(false);
            await ApplyTuning(current, default, timeout.Token).ConfigureAwait(false);
            foreach (var property in new[] { "device_center_frequency", "device_vfo_frequency", "device_sample_rate" })
                await Send("get_property", property, "", timeout.Token).ConfigureAwait(false);
            await Send("spectrum_enable", "", "true", timeout.Token).ConfigureAwait(false);
            await Send("audio_stream_enable", "", "true", timeout.Token).ConfigureAwait(false);
            await firstAudio.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            Interlocked.Exchange(ref streamReady, 1);
            if (!IsConnected) throw new IOException("SDRconnect closed the connection during startup.");
            sending = SendTuning();
            bool hasSpectrum;
            lock (sync) hasSpectrum = gotSpectrum;
            if (!hasSpectrum) Status?.Invoke("My Shack audio connected; waiting for SDRconnect spectrum.");
        }
        catch (Exception) when (firstAudio.Task.IsFaulted)
        {
            // Receive may reject authentication or close while setup sends are still pending.
            await firstAudio.Task.ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Stop();
            throw new TimeoutException("No audio from SDRconnect. Enable its WebSocket API, select the RSP1B, and check it can play in SDRconnect.");
        }
        catch (WebSocketException ex)
        {
            Stop();
            throw new IOException("Could not reach SDRconnect. Check the WebSocket API address and port.", ex);
        }
        catch { Stop(); throw; }
    }

    public void Tune(double hz, string mode, int bandwidth)
    {
        if (Volatile.Read(ref streamReady) == 0 || !IsConnected) return;
        try { tuning.Writer.TryWrite(Validate(hz, mode, bandwidth)); }
        catch (ArgumentException ex) { Status?.Invoke(ex.Message); }
    }

    private static Settings Validate(double hz, string mode, int bandwidth)
    {
        if (!double.IsFinite(hz) || hz is < 1000 or > 2_000_000_000)
            throw new ArgumentException("Tune between 1 kHz and 2 GHz for the RSP1B.");
        string demodulator = mode.ToUpperInvariant() switch {
            "FM" => "NFM", "AM" or "SAM" or "CW" or "USB" or "LSB" or "NFM" or "WFM" => mode.ToUpperInvariant(),
            _ => throw new ArgumentException("Unsupported SDRconnect demodulator.")
        };
        int filter = demodulator == "WFM" && bandwidth < 80_000 ? 180_000 : Math.Clamp(bandwidth, 100, 250_000);
        return new((long)Math.Round(hz), demodulator, filter);
    }

    private async Task SendTuning()
    {
        try
        {
            await foreach (var next in tuning.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                var prior = current;
                if (next == prior) continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await ApplyTuning(next, prior, timeout.Token).ConfigureAwait(false);
                current = next;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            if (!stop.IsCancellationRequested) Fail("SDRconnect could no longer accept tuning commands.");
        }
    }

    private async Task ApplyTuning(Settings next, Settings prior, CancellationToken token)
    {
        if (next.Hertz != prior.Hertz)
        {
            var hz = next.Hertz.ToString(CultureInfo.InvariantCulture);
            // Only move the hardware LO when necessary. Inside its passband use the VFO.
            double lo, span, pending;
            lock (sync) { lo = center; span = sampleRate; pending = requestedCenter; }
            bool Fits(double c) => c > 0 && span > 0 && Math.Abs(next.Hertz - c) + next.Bandwidth/2.0 < span*.45;
            if (!Fits(lo) || (pending > 0 && !Fits(pending)))
            {
                lock(sync) requestedCenter = next.Hertz;
                await Send("set_property", "device_center_frequency", hz, token).ConfigureAwait(false);
            }
            await Send("set_property", "device_vfo_frequency", hz, token).ConfigureAwait(false);
        }
        if (next.Mode != prior.Mode)
            await Send("set_property", "demodulator", next.Mode, token).ConfigureAwait(false);
        if (next.Mode != prior.Mode || next.Bandwidth != prior.Bandwidth)
            await Send("set_property", "filter_bandwidth", next.Bandwidth.ToString(CultureInfo.InvariantCulture), token)
                .ConfigureAwait(false);
    }

    private ValueTask Send(string type, string property, string value, CancellationToken token)
        => socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { event_type = type, property, value }).AsMemory(),
            WebSocketMessageType.Text, true, token);

    public void SetView(double centerHz, double spanHz)
    {
        if (!double.IsFinite(centerHz) || !double.IsFinite(spanHz) || spanHz <= 0) return;
        lock (sync) { viewCenter = centerHz; viewSpan = spanHz; }
    }

    private async Task Receive()
    {
        var bytes = ArrayPool<byte>.Shared.Rent(32768);
        try
        {
            using var message = new MemoryStream();
            while (!stop.IsCancellationRequested)
            {
                audioDeadline.Token.ThrowIfCancellationRequested();
                var part = await socket.ReceiveAsync(bytes.AsMemory(), audioDeadline.Token).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) throw new IOException("The server closed the connection.");
                if (message.Length + part.Count > MaximumMessageBytes) throw new IOException("SDRconnect sent an oversized message.");
                message.Write(bytes, 0, part.Count);
                if (!part.EndOfMessage) continue;
                var data = message.GetBuffer().AsMemory(0, (int)message.Length);
                if (part.MessageType == WebSocketMessageType.Text) ReadEvent(data);
                else ReadBinary(data.Span);
                message.SetLength(0);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or WebSocketException or OperationCanceledException or NotSupportedException or ObjectDisposedException)
        {
            if (!stop.IsCancellationRequested) Fail(ex is OperationCanceledException ? "Audio stalled. Try reconnecting or checking SDRconnect." : ex.Message);
        }
        finally { ArrayPool<byte>.Shared.Return(bytes); }
    }

    private void ReadEvent(ReadOnlyMemory<byte> data)
    {
        using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 8 });
        if (document.RootElement.ValueKind != JsonValueKind.Object) return;
        var root = document.RootElement;
        static string? Field(JsonElement root, string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var type = Field(root,"event_type");
        if (type == "auth_request")
            throw new NotSupportedException("My Shack supports the SDRconnect WebSocket API, not receivers that require API authentication.");
        if (type is not ("get_property_response" or "property_changed") || Field(root,"device") == "secondary") return;
        if (!double.TryParse(Field(root,"value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value)) return;
        var property = Field(root,"property");
        if (property == "signal_power")
        {
            if (value is >= -250 and <= 30) Level?.Invoke(value);
            return;
        }
        double lo, rate, dial;
        lock(sync)
        {
            switch(property)
            {
                case "device_center_frequency" when value is > 0 and <= 2_100_000_000:
                    center = value;
                    if (requestedCenter == value) requestedCenter = 0;
                    break;
                case "device_sample_rate" when value is > 0 and <= 100_000_000: sampleRate = value; break;
                case "device_vfo_frequency" when value is > 0 and <= 2_100_000_000: frequency = value; break;
                default: return;
            }
            (lo, rate, dial) = (center,sampleRate,frequency);
        }
        if (rate > 0 && lo > 0) Configuration?.Invoke(lo,rate,dial);
    }

    private void ReadBinary(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2) return;
        ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data);
        var payload = data[2..];
        if (type == 1)
        {
            if (payload.Length % 4 != 0) throw new IOException("Invalid SDRconnect audio packet.");
            var pcm = audioFormat.Push(payload);
            if (pcm.Length == 0) return;
            audioDeadline.CancelAfter(audioIdleLimit);
            Audio?.Invoke(pcm);
            firstAudio.TrySetResult();
        }
        else if (type == 3 && payload.Length >= 64)
        {
            double c, r, vc, vs;
            lock(sync) { (c,r,vc,vs)=(center,sampleRate,viewCenter,viewSpan); }
            if (c <= 0 || r <= 0) return;
            lock(sync) gotSpectrum = true;
            Spectrum?.Invoke(RemapSpectrum(payload,c,r,vc,vs));
        }
    }

    internal static byte[] RemapSpectrum(ReadOnlySpan<byte> data, double center, double rate, double viewCenter, double viewSpan)
    {
        if (viewSpan <= 0) (viewCenter,viewSpan) = (center,rate);
        var line = new byte[1200];
        var left = (viewCenter-viewSpan/2-(center-rate/2))/rate;
        var scale = viewSpan/rate;
        for (int i = 0; i < line.Length; i++)
        {
            var x = left + (i + .5) * scale / line.Length;
            if (x < 0 || x >= 1) continue;
            // The server sends normalized display values, not calibrated dBm.
            line[i] = (byte)(105 + data[(int)(x * data.Length)] * 85 / 255);
        }
        return line;
    }

    private void Fail(string reason)
    {
        if (Interlocked.Exchange(ref failureReported, 1) != 0) return;
        firstAudio.TrySetException(new IOException("SDRconnect: " + reason));
        Stop();
        if (Volatile.Read(ref streamReady) != 0) Disconnected?.Invoke("SDRconnect: " + reason);
    }

    private void Stop()
    {
        stop.Cancel();
        tuning.Writer.TryComplete();
        socket.Abort();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposing,1) != 0) return;
        Stop();
        try
        {
            if (receiving is not null) await receiving.ConfigureAwait(false);
            if (sending is not null) await sending.ConfigureAwait(false);
        }
        finally { socket.Dispose(); audioDeadline.Dispose(); stop.Dispose(); }
    }
}

// Low-pass, decimate 48 kHz stereo PCM to the desk's 12 kHz mono format.
// Delay and decimation phase are retained across WebSocket messages.
internal sealed class SdrConnectAudio
{
    public const int OutputSampleRate = 12_000;
    private const int Taps = 63;
    private static readonly double[] coefficients = MakeFilter();
    private readonly double[] history = new double[Taps];
    private int cursor, phase;

    private static double[] MakeFilter()
    {
        var result = new double[Taps];
        const double cutoff = 4_800d / 48_000;
        for (int i=0;i<Taps;i++)
        {
            var offset = i - (Taps-1)/2;
            var sinc = offset==0 ? 2*cutoff : Math.Sin(2*Math.PI*cutoff*offset)/(Math.PI*offset);
            result[i] = sinc * (.54 - .46*Math.Cos(2*Math.PI*i/(Taps-1)));
        }
        double sum=result.Sum();
        for(int i=0;i<Taps;i++) result[i]/=sum;
        return result;
    }

    public byte[] Push(ReadOnlySpan<byte> pcm)
    {
        int frames=pcm.Length/4;
        var result=new byte[((frames+phase)/4)*2];
        int output=0;
        for (int frame=0;frame<frames;frame++)
        {
            int input=frame*4;
            history[cursor]=.5*(BinaryPrimitives.ReadInt16LittleEndian(pcm[input..])+
                BinaryPrimitives.ReadInt16LittleEndian(pcm[(input+2)..]));
            if (++cursor==Taps) cursor=0;
            if (++phase<4) continue;
            phase=0;
            double filtered=0;
            int pos=cursor;
            for(int tap=0;tap<Taps;tap++)
            {
                if (--pos<0) pos=Taps-1;
                filtered+=history[pos]*coefficients[tap];
            }
            BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(output),(short)Math.Clamp(Math.Round(filtered),short.MinValue,short.MaxValue));
            output+=2;
        }
        return result;
    }
}
