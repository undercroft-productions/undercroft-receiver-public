using KiwiDX;

interface IDesktopProfiledReceiver : IPreviewReceiverClient
{
    event Action<double,double,double>? Configuration;
    event Action<(string Id,string Name)[]>? Profiles;
    Task ConnectAsync(string address,double hz,string mode,int bandwidth,CancellationToken cancellationToken);
    void SelectProfile(string id);
}

static class ExtraDesktopReceivers
{
    internal static IDesktopProfiledReceiver? Create(string protocol) => protocol switch
    {
        "OpenWebRX" => new OpenWeb(),
        "SDRconnect" => new Shack(),
        _ => null
    };

    private sealed class OpenWeb : IDesktopProfiledReceiver
    {
        readonly OpenWebRxClient client = new();
        int disposeStarted;
        public OpenWeb()
        {
            client.Status += text =>
            {
                if (Volatile.Read(ref disposeStarted) != 0) return;
                if (client.IsConnected) Status?.Invoke(text);
                else Disconnected?.Invoke(text);
            };
        }
        public bool IsConnected => client.IsConnected;
        public int AudioSampleRate => 12_000; // Negotiated output_rate and hd_output_rate, mono PCM16.
        public event Action<byte[]>? Audio { add => client.Audio += value; remove => client.Audio -= value; }
        public event Action<byte[]>? Spectrum { add => client.Spectrum += value; remove => client.Spectrum -= value; }
        public event Action<double>? Level { add => client.Level += value; remove => client.Level -= value; }
        public event Action<string>? Disconnected, Status;
        public event Action<double,double,double>? Configuration { add => client.Configuration += value; remove => client.Configuration -= value; }
        public event Action<(string Id,string Name)[]>? Profiles { add => client.Profiles += value; remove => client.Profiles -= value; }

        public Task ConnectAsync(string address,double hz,string mode,int bandwidth) =>
            ConnectAsync(address,hz,mode,bandwidth,CancellationToken.None);

        public async Task ConnectAsync(string address,double hz,string mode,int bandwidth,CancellationToken cancellationToken)
        {
            if (!ReceiverCapabilities.TryAddress("OpenWebRX",address,out var root) ||
                root.Query.Length != 0 || root.Fragment.Length != 0)
                throw new ArgumentException("Enter an OpenWebRX base address without credentials, query or fragment.");
            try { await client.ConnectAsync(root.AbsoluteUri,hz,mode.ToLowerInvariant(),bandwidth,cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("OpenWebRX did not provide audio and waterfall. Try another receiver or profile.");
            }
        }
        public void Tune(double hz,string mode,int bandwidth) => client.Tune(hz,mode.ToLowerInvariant(),bandwidth);
        public void SetView(double centerHz,double spanHz) => client.SetView(centerHz,spanHz);
        public void SelectProfile(string id) => client.SelectProfile(id);
        public ValueTask DisposeAsync() => Interlocked.Exchange(ref disposeStarted,1)==0 ? client.DisposeAsync() : ValueTask.CompletedTask;
    }

    private sealed class Shack : IDesktopProfiledReceiver
    {
        readonly SdrConnectClient client = new();
        public bool IsConnected => client.IsConnected;
        public int AudioSampleRate => client.AudioSampleRate;
        public event Action<byte[]>? Audio { add => client.Audio += value; remove => client.Audio -= value; }
        public event Action<byte[]>? Spectrum { add => client.Spectrum += value; remove => client.Spectrum -= value; }
        public event Action<double>? Level { add => client.Level += value; remove => client.Level -= value; }
        public event Action<string>? Disconnected { add => client.Disconnected += value; remove => client.Disconnected -= value; }
        public event Action<string>? Status { add => client.Status += value; remove => client.Status -= value; }
        public event Action<double,double,double>? Configuration { add => client.Configuration += value; remove => client.Configuration -= value; }
        public event Action<(string Id,string Name)[]>? Profiles { add { } remove { } }

        public Task ConnectAsync(string address,double hz,string mode,int bandwidth) =>
            ConnectAsync(address,hz,mode,bandwidth,CancellationToken.None);
        public Task ConnectAsync(string address,double hz,string mode,int bandwidth,CancellationToken cancellationToken) =>
            client.ConnectAsync(address,hz,mode,bandwidth,cancellationToken);
        public void Tune(double hz,string mode,int bandwidth) => client.Tune(hz,mode,bandwidth);
        public void SetView(double centerHz,double spanHz) => client.SetView(centerHz,spanHz);
        public void SelectProfile(string id) { } // SDRconnect shares its device center/span, not OpenWebRX profiles.
        public ValueTask DisposeAsync() => client.DisposeAsync();
    }
}
