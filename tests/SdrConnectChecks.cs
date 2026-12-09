using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal static class SdrConnectChecks
{
    public static async Task RunAsync()
    {
        static void Assert(bool yes, string explanation){if(!yes) throw new Exception(explanation);}
        static async Task Until(Func<bool> p) {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            while(!p()) await Task.Delay(20,timeout.Token);
        }
        Assert(SdrConnectClient.Endpoint("http://localhost").Port==5454,"default port");
        Assert(SdrConnectClient.Endpoint("ws://localhost:80").Port==80,"explicit port");
        Assert(SdrConnectClient.Endpoint("https://[::1]:443/custom").AbsoluteUri=="wss://[::1]/custom","IPv6/TLS path");
        try { SdrConnectClient.Endpoint("ws://user:pwd@localhost"); throw new Exception("Accepted credentials"); }
        catch(ArgumentException){}
        var input=new byte[48_000*4];
        for(int i=0;i<48_000;i++){
            short x=(short)Math.Round(8000*Math.Sin(2*Math.PI*1000*i/48000));
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(4*i),x);
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(4*i+2),x);
        }
        var full=new SdrConnectAudio().Push(input);var split=new SdrConnectAudio();
        Assert(full.Length==24000 && split.Push(input.AsSpan(0,1004)).Concat(split.Push(input.AsSpan(1004))).SequenceEqual(full),"SdrConnectAudio sample rate or packet phase incorrect");
        Assert(Enumerable.Range(100,12).Max(i=>Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(full.AsSpan(i*2))))>7000,"No test tone");
        var builder=WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app=builder.Build();
        app.UseWebSockets();
        var observed=new ConcurrentQueue<(string Type,string Property,string Value)>();
        app.Map("/radio",async ctx=>{
            using var ws=await ctx.WebSockets.AcceptWebSocketAsync();
            var bytes=new byte[4096];string lo="9395000";string vfo=lo;
            Task SendText(string type,string prop,string value)
                => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new {event_type=type,property=prop,value}),WebSocketMessageType.Text,true,CancellationToken.None);
            while(ws.State==WebSocketState.Open){
                WebSocketReceiveResult message;
                try {message=await ws.ReceiveAsync(bytes,CancellationToken.None);}catch(WebSocketException){return;}
                if(message.MessageType==WebSocketMessageType.Close) return;
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,message.Count));
                string GET(string f)=>doc.RootElement.GetProperty(f).GetString()!;
                var (type,prop,value)=(GET("event_type"),GET("property"),GET("value"));
                observed.Enqueue((type,prop,value));
                if (type=="get_property")
                    await SendText("get_property_response",prop,prop switch{"device_center_frequency"=>lo,"device_sample_rate"=>"2000000",_=>vfo});
                if (type=="set_property"){
                    if (prop=="device_center_frequency")lo=value;
                    if (prop=="device_vfo_frequency")vfo=value;
                    await SendText("property_changed",prop,value);
                }
                if (type=="audio_stream_enable"){
                    await SendText("property_changed","signal_power","-73.125");
                    var spectrum=new byte[514];spectrum[0]=3;spectrum[2+256]=255;
                    await ws.SendAsync(spectrum,WebSocketMessageType.Binary,true,CancellationToken.None);
                    var frame=new byte[2402];frame[0]=1;input.AsSpan(0,2400).CopyTo(frame.AsSpan(2));
                    await ws.SendAsync(frame.AsMemory(0,7),WebSocketMessageType.Binary,false,CancellationToken.None);
                    await ws.SendAsync(frame.AsMemory(7),WebSocketMessageType.Binary,true,CancellationToken.None);
                }
                if (prop=="device_vfo_frequency" && value=="162550000"){
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"fixture complete",CancellationToken.None);return;
                }
            }
        });
        app.Map("/auth",async ctx=>{
            using var ws=await ctx.WebSockets.AcceptWebSocketAsync();
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new {event_type="auth_request",property="",value=""}),WebSocketMessageType.Text,true,CancellationToken.None);
            await Task.Delay(100);
        });
        await app.StartAsync();
        var add=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        await using var client=new SdrConnectClient();
        var audio=new TaskCompletionSource<byte[]>();var spectrum=new TaskCompletionSource<byte[]>();var level=new TaskCompletionSource<double>();
        var disco=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Audio+=data=>audio.TrySetResult(data);
        client.Spectrum+=data=>spectrum.TrySetResult(data);
        client.Level+=v=>level.TrySetResult(v);
        client.Disconnected+=v=>disco.TrySetResult(v);
        client.SetView(9395000,2000000);
        await client.ConnectAsync(add+"/radio",9395000,"AM",8000);
        Assert(client.IsConnected&&client.Center==9395000&&client.SampleRate==2000000,"Not connected or no metadata");
        Assert((await audio.Task).Length==300&&client.AudioSampleRate==12000,"Wrong audio framing or sample rate");
        Assert((await spectrum.Task)[600]==190&&Math.Abs(await level.Task+73.125)<1e-9,"Spectrum or meter wrong");
        foreach(var tuple in new[]{("device_stream_enable","","true"),("spectrum_enable","","true"),("audio_stream_enable","","true")})
            Assert(observed.Contains(tuple),"Missing mandatory command "+tuple);
        client.Tune(9570000,"USB",2700);
        await Until(()=>observed.Contains(("set_property","filter_bandwidth","2700")));
        Assert(!observed.Contains(("set_property","device_center_frequency","9570000")),"Retuned hardware LO unnecessarily");
        for(int i=0;i<50;i++) client.Tune(9800000+i*1000,"LSB",3000);
        await Until(()=>observed.Contains(("set_property","device_vfo_frequency","9849000")));
        client.Tune(162550000,"NFM",8500);
        Assert((await disco.Task.WaitAsync(TimeSpan.FromSeconds(4))).StartsWith("SDRconnect:"),"No disconnect notification");
        Assert(observed.Contains(("set_property","device_center_frequency","162550000")),"Did not retune LO for new band");
        Assert(!client.IsConnected,"Connection not cleared");
        await using var unauthorized=new SdrConnectClient();
        try {await unauthorized.ConnectAsync(add+"/auth",9395000,"AM",8000);throw new Exception("Accepted authenticated receiver");}
        catch(IOException ex){Assert(ex.Message.Contains("authentication"),"Auth failure not actionable");}
        await app.StopAsync();
        Console.WriteLine("SDRconnect loopback PASS: URI, PCM filtering/chunking, fragmented audio, spectrum, S-meter, local VFO and cross-band LO tune, retune coalescing, auth rejection, shutdown.");
    }
}
