using System.Net.WebSockets;
using System.Text;
using KiwiDX;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

internal static class AudioFreshnessChecks
{
    public static void AddFixtures(WebApplication app)
    {
        app.Map("/pcm/{variant}/ws", ctx => Serve(ctx, false));
        app.Map("/pcm-sdr/{variant}", ctx => Serve(ctx, true));
    }

    static async Task Serve(HttpContext ctx, bool sdrConnect)
    {
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
        var token = ctx.RequestAborted;
        var variant = ctx.Request.RouteValues["variant"]?.ToString();
        try
        {
            var setup = new byte[4096];
            while (true)
            {
                var message = await socket.ReceiveAsync(setup, token);
                if (message.MessageType == WebSocketMessageType.Close) return;
                var text = Encoding.UTF8.GetString(setup, 0, message.Count);
                if (sdrConnect && text.Contains("audio_stream_enable", StringComparison.Ordinal)) break;
                if (!sdrConnect && text.Contains("connectionproperties", StringComparison.Ordinal))
                {
                    await Send("""{"type":"config","value":{"center_freq":9395000,"samp_rate":40000}}""");
                    break;
                }
            }
            var pcm = sdrConnect ? new byte[2402] : new byte[65];
            pcm[0] = sdrConnect ? (byte)1 : (byte)2;
            if (!sdrConnect)
            {
                var fft = new byte[257]; fft[0]=1;
                await socket.SendAsync(fft, WebSocketMessageType.Binary, true, token);
            }
            int frame = 0;
            while (!token.IsCancellationRequested)
            {
                if (frame++ == 0 || variant=="silent")
                    await socket.SendAsync(pcm, WebSocketMessageType.Binary, true, token);
                await Send(sdrConnect
                    ? """{"event_type":"property_changed","property":"signal_power","value":"-73.125"}"""
                    : """{"type":"smeter","value":1e-8}""");
                await Task.Delay(35, token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }

        Task Send(string json) => socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, token);
    }

    public static async Task VerifyAsync(string fixture)
    {
        var idle = TimeSpan.FromMilliseconds(650);
        foreach (var sdr in new[]{ false, true })
        {
            foreach (var variant in new[]{ "stalled", "silent" })
            {
                int pcm = 0, metadata = 0, faults = 0;
                var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var name = sdr ? "SDRconnect" : "OpenWebRX";
                void Audio(byte[] bytes)
                {
                    if (bytes.Any(b => b != 0)) throw new Exception($"{name} fixture sent non-silent PCM.");
                    Interlocked.Increment(ref pcm);
                }
                void Level(double value) => Interlocked.Increment(ref metadata);
                void Fault(string reason) { Interlocked.Increment(ref faults); failed.TrySetResult(reason); }
                await using var owner = sdr ? (IAsyncDisposable)new SdrConnectClient(idle) : new OpenWebRxClient(idle);
                Func<bool> connected;
                if (owner is SdrConnectClient sc)
                {
                    sc.Audio+=Audio;sc.Level+=Level;sc.Disconnected+=Fault;
                    await sc.ConnectAsync($"{fixture}/pcm-sdr/{variant}",9395000,"AM",8000);
                    connected=()=>sc.IsConnected;
                }
                else
                {
                    var web=(OpenWebRxClient)owner;
                    web.Audio+=Audio;web.Level+=Level;
                    web.Status+=reason=>{if(!web.IsConnected)Fault(reason);};
                    await web.ConnectAsync($"{fixture}/pcm/{variant}",9395000,"am",8000);
                    connected=()=>web.IsConnected;
                }
                if (!connected()) throw new Exception($"{name} did not accept initial PCM.");
                if (variant=="stalled")
                {
                    var reason=await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    await Task.Delay(50);
                    if (connected()||pcm!=1||metadata<2||faults!=1||
                        !reason.Contains("Audio stalled",StringComparison.OrdinalIgnoreCase))
                        throw new Exception($"{name} did not terminate once when PCM stopped and metadata continued: {reason}");
                }
                else
                {
                    await Task.Delay(idle+idle);
                    if (!connected()||pcm<3||faults!=0)throw new Exception($"{name} treated valid digital silence as stale.");
                }
            }
        }
        Console.WriteLine("PASS: OpenWebRX and SDRconnect expire metadata-only sessions once; fresh silent PCM stays connected.");
    }
}
