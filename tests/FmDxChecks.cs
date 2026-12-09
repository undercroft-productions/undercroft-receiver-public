using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

internal static class FmDxChecks
{
    public static async Task VerifyAsync()
    {
        var list = FmDxDirectory.Read("""
            {"dataset":[
            {"url":"https://tuner.example.org/","name":"Example FM","status":1,"city":"Denver","country":"us","coords":["39.74","-104.99"]},
            {"url":"https://tuner.example.org","name":"Duplicate","status":1},
            {"url":"https://locked.example.org","name":"Locked","status":2},
            {"url":"https://offline.example.org","name":"Offline","status":0},
            {"url":"http://127.0.0.1","name":"Loopback","status":1},
            {"url":"http://10.20.30.40","name":"Private IP","status":1},
            {"url":"http://station.local","name":"mDNS","status":1},
            {"url":"http://user:password@bad.example.org","name":"Authority","status":1}]}
            """u8.ToArray());
        Check(list.Length == 1 && list[0].Place == "Denver, US" && list[0].Lat == 39.74 && list[0].Protocol == "FM-DX",
            "Public directory filters locked/offline/unsafe entries and deduplicates addresses.");
        Check(FmDxWire.TuneCommand(99_500_000) == "T99500" && !FmDxWire.ValidFrequency(double.NaN), "FM-DX tuning units.");
        Check(FmDxWire.SocketUri(new Uri("https://tuner.example.org/proxy/"), "audio").AbsoluteUri ==
              "wss://tuner.example.org/proxy/audio", "FM-DX reverse-proxy prefix.");
        Check(FmDxWire.TryRead("{\"freq\":\"99.500\",\"ps\":\"WTEST\",\"rt0\":\"Test Radio\"}"u8.ToArray(), out var reading) &&
              reading == new FmDxReading(99_500_000, "WTEST · Test Radio"), "FM-DX RDS and frequency parsing.");
        Check(FmDxWire.ToMono([0xe8, 0x03, 0x18, 0xfc], 2).SequenceEqual(new byte[2]), "PCM stereo downmix.");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseWebSockets();
        var tuned = new ConcurrentQueue<string>();
        bool locked = false;
        app.MapGet("/", () => Results.Text(locked ? "<div class=\"tuner-status p-10\"></div>" : "<html>Tuner</html>", "text/html"));
        app.Map("/text", async context =>
        {
            using var ws = await context.WebSockets.AcceptWebSocketAsync();
            await SendStatus(ws, false, context.RequestAborted);
            var bytes = new byte[64];
            var result = await ws.ReceiveAsync(bytes.AsMemory(), context.RequestAborted);
            if (result.MessageType == WebSocketMessageType.Text)
            {
                tuned.Enqueue(Encoding.ASCII.GetString(bytes, 0, result.Count));
                await SendStatus(ws, true, context.RequestAborted);
                await ws.ReceiveAsync(bytes.AsMemory(), context.RequestAborted);
            }
        });
        var audioRequests = new ConcurrentQueue<string>();
        app.Map("/audio", async context =>
        {
            using var ws = await context.WebSockets.AcceptWebSocketAsync();
            var bytes = new byte[128];
            var request = await ws.ReceiveAsync(bytes.AsMemory(), context.RequestAborted);
            audioRequests.Enqueue(Encoding.UTF8.GetString(bytes, 0, request.Count));
            // MPEG-1 layer III stereo 128 kbps/44.1 kHz. Synthetic payload goes to the
            // test decoder; real Windows DMO support needs its own device smoke test.
            var frame = new byte[417];
            new byte[] { 0xff, 0xfb, 0x90, 0x64 }.CopyTo(frame, 0);
            await ws.SendAsync(frame.AsMemory(0, 2), WebSocketMessageType.Binary, false, context.RequestAborted);
            await ws.SendAsync(frame.AsMemory(2, 20), WebSocketMessageType.Binary, true, context.RequestAborted);
            await ws.SendAsync(frame.AsMemory(22), WebSocketMessageType.Binary, true, context.RequestAborted);
            await ws.SendAsync(frame.AsMemory(), WebSocketMessageType.Binary, true, context.RequestAborted);
            await ws.ReceiveAsync(bytes.AsMemory(), context.RequestAborted);
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var rds = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pcm = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (var client = new FmDxClient(_ => new SampleDecoder()))
        {
            client.Status += text => { if (text.Contains("99.500 MHz · WTEST")) rds.TrySetResult(); };
            client.Audio += bytes => pcm.TrySetResult(bytes);
            await client.ConnectAsync(address, 99_500_000, "WFM", 0).WaitAsync(TimeSpan.FromSeconds(6));
            Check(client.IsConnected && client.AudioSampleRate == 44100, "FM-DX starts on valid test MP3 audio.");
            Check((await pcm.Task.WaitAsync(TimeSpan.FromSeconds(4))).SequenceEqual(new byte[] { 0x58, 0x02 }), "FM-DX emits 16-bit mono PCM.");
            await rds.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(tuned.TryDequeue(out var command) && command == "T99500", "FM-DX emits the server's standard tune command.");
        }
        locked = true;
        await using (var client = new FmDxClient(_ => new SampleDecoder()))
        {
            await client.ConnectAsync(address, 99_500_000, "WFM", 0).WaitAsync(TimeSpan.FromSeconds(6));
            client.Tune(100_900_000, "WFM", 0);
            await Task.Delay(400);
            Check(tuned.IsEmpty, "FM-DX never sends tune commands to a receiver known to be locked.");
        }
        Check(audioRequests.Count == 2 && audioRequests.All(r => r == "{\"type\":\"fallback\",\"data\":\"mp3\"}"),
            "FM-DX requests the public MP3 audio service.");
        await app.StopAsync();
    }

    private static async Task SendStatus(WebSocket ws, bool tuned, CancellationToken token)
    {
        var json = tuned ? "{\"freq\":\"99.500\",\"ps\":\"WTEST\"}" : "{\"freq\":\"87.900\",\"ps\":\"\"}";
        await ws.SendAsync(Encoding.ASCII.GetBytes(json).AsMemory(), WebSocketMessageType.Text, true, token);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }

    private sealed class SampleDecoder : IMp3FrameDecompressor
    {
        public WaveFormat OutputFormat { get; } = new(44100, 16, 2);
        public int DecompressFrame(Mp3Frame frame, byte[] dest, int offset)
        {
            new byte[] { 0xe8, 0x03, 0xc8, 0x00 }.CopyTo(dest, offset);
            return 4;
        }
        public void Reset() { }
        public void Dispose() { }
    }
}
