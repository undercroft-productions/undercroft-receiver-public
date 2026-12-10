using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ZstdSharp;

static class UberSdrChecks {
 public static async Task RunLiveAsync(string address){
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(20));
  await using var radio=new UberSdrClient();
  int byteCount=0,nonzeroFrames=0;
  radio.Audio+=pcm=>{
   Interlocked.Add(ref byteCount,pcm.Length);
   if(Array.Exists(pcm,b=>b!=0))Interlocked.Increment(ref nonzeroFrames);
  };
  await radio.ConnectAsync(address,9_395_000,"AM",8000,deadline.Token);
  await Task.Delay(3000,deadline.Token);
  Require(radio.IsConnected&&Volatile.Read(ref byteCount)>=48000&&Volatile.Read(ref nonzeroFrames)>1,"live audio on 9395 kHz AM");
  Console.WriteLine($"Live UberSDR 9395 kHz AM: {byteCount} decoded bytes, {nonzeroFrames} nonzero audio frames.");
 }
 public static async Task RunAsync(){
  var b=WebApplication.CreateBuilder();
  b.Logging.ClearProviders();
  b.WebHost.UseUrls("http://127.0.0.1:0");
  await using var app=b.Build();
  app.UseWebSockets();
  var tune=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
  Guid session=Guid.Empty;
  app.MapPost("/connection",(JsonElement value)=>{
   bool allowed=Guid.TryParse(value.GetProperty("user_session_id").GetString(),out session);
   return new{allowed};
  });
  app.Map("/ws",async (HttpContext c)=>{
   var q=c.Request.Query;
   Require(c.WebSockets.IsWebSocketRequest&&q["format"]=="pcm-zstd"&&q["version"]=="2"&&q["frequency"]=="9395000"&&q["user_session_id"]==session.ToString(),"initial WebSocket query");
   using var socket=await c.WebSockets.AcceptWebSocketAsync();
   var raw=Packet();
   using var encoder=new Compressor();
   byte[] wire=encoder.Wrap(raw).ToArray();
   await socket.SendAsync(wire.AsMemory(0,wire.Length/2),WebSocketMessageType.Binary,false,c.RequestAborted);
   await socket.SendAsync(wire.AsMemory(wire.Length/2),WebSocketMessageType.Binary,true,c.RequestAborted);
   var buffer=new byte[1024];
   var received=await socket.ReceiveAsync(buffer.AsMemory(),c.RequestAborted);
   tune.TrySetResult(Encoding.UTF8.GetString(buffer.AsSpan(0,received.Count)));
  });
  await app.StartAsync();
  var until=TimeSpan.FromSeconds(5);
  try{
   await using var radio=new UberSdrClient();
   var audio=new TaskCompletionSource<short>(TaskCreationOptions.RunContinuationsAsynchronously);
   var snr=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
   radio.Audio+=pcm=>audio.TrySetResult(BinaryPrimitives.ReadInt16LittleEndian(pcm));
   radio.Snr+=db=>snr.TrySetResult(db);
   await radio.ConnectAsync(app.Urls.Single(),9_395_000,"AM",5000);
   Require(radio.AudioSampleRate==12000&&await audio.Task.WaitAsync(until)==800,"fragmented compressed PCM, stereo averaging and output rate");
   Require(Math.Abs(await snr.Task.WaitAsync(until)-(50-10*Math.Log10(5000)))<0.0001,"noise-density to passband SNR");
   radio.Tune(9_397_000,"USB",2400);
   using var msg=JsonDocument.Parse(await tune.Task.WaitAsync(until));
   Require(msg.RootElement.GetProperty("mode").GetString()=="usb"&&msg.RootElement.GetProperty("frequency").GetInt32()==9_397_000&&msg.RootElement.GetProperty("bandwidthLow").GetInt32()==300,"retuning command");

   var decoder=new UberSdrPcm();
   var wrongMagic=Packet();
   "PC"u8.CopyTo(wrongMagic);
   Require(!decoder.TryDecode(wrongMagic,false,out _,out _,out _,out _),"reject byte-swapped full header");
   var malformed=Packet();
   malformed[24]=0;
   Require(!decoder.TryDecode(malformed,false,out _,out _,out _,out _),"malformed channel count");
   byte[] minimal=new byte[13+8];"MP"u8.CopyTo(minimal);minimal[2]=2;
   Require(!decoder.TryDecode(minimal,false,out _,out _,out _,out _),"minimal frame before format discovery");
   Require(decoder.TryDecode(Packet(),false,out _,out _,out _,out _)&&decoder.TryDecode(minimal,false,out byte[] silence,out _,out _,out _)
     &&silence.AsSpan().SequenceEqual(new byte[2]),"minimal packet with cached format");

   var known=UberSdrDirectory.Parse("""
    {"instances":[
      {"name":"Test","host":"test.tunnel.ubersdr.org","port":443,"tls":true,"latitude":33.3,"longitude":-76.4},
      {"name":"Duplicate","host":"TEST.tunnel.ubersdr.org","port":443,"tls":true},
      {"name":"Loopback","host":"127.0.0.1","port":8080},
      {"name":"Invalid port","host":"example.com","port":70000}
    ]}
    """u8.ToArray());
   Require(known.Length==1&&known[0].Address=="https://test.tunnel.ubersdr.org"&&known[0].Lat==33.3,"parse/deduplicate trusted public directory entries");
   Require((await UberSdrDirectory.ProbeAsync(new[]{new ReceiverEntry("Mock private",app.Urls.Single(),"UberSDR","Local")},9_395_000,"AM",5000,CancellationToken.None)).Length==0,"never probe private addresses");
   Console.WriteLine("UberSDR checks passed (registration, audio, SNR, tuning, discovery).");
  }finally{
   await app.StopAsync();
  }
  await PlaybackFreshnessAsync();
 }
 static async Task PlaybackFreshnessAsync(){
  var builder=WebApplication.CreateBuilder();
  builder.Logging.ClearProviders();
  builder.WebHost.UseUrls("http://127.0.0.1:0");
  await using var app=builder.Build();
  app.UseWebSockets();
  app.MapPost("/connection",()=>new {allowed=true});
  int connection=0;
  app.Map("/ws",async (HttpContext c)=>{
   using var socket=await c.WebSockets.AcceptWebSocketAsync();
   using var encoder=new Compressor();
   var payload=Packet();
   int current=Interlocked.Increment(ref connection);
   if(current>1)payload.AsSpan(37).Clear();
   byte[] audio=encoder.Wrap(payload).ToArray();
   byte[] status=Encoding.UTF8.GetBytes("""{"type":"status","message":"Receiver ready"}""");
   try{
    await socket.SendAsync(audio.AsMemory(),WebSocketMessageType.Binary,true,c.RequestAborted);
    while(!c.RequestAborted.IsCancellationRequested){
     await Task.Delay(60,c.RequestAborted);
     if(current>1)await socket.SendAsync(audio.AsMemory(),WebSocketMessageType.Binary,true,c.RequestAborted);
     await socket.SendAsync(status.AsMemory(),WebSocketMessageType.Text,true,c.RequestAborted);
    }
   }catch(Exception ex) when(ex is OperationCanceledException or WebSocketException or IOException){}
  });
  await app.StartAsync();
  try{
   async Task Open(UberSdrClient radio)=>await radio.ConnectAsync(app.Urls.Single(),9_395_000,"AM",5000);
   var timeout=TimeSpan.FromMilliseconds(900);
   await using(var radio=new UberSdrClient(false,timeout)){
    var stopped=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    int stops=0;
    radio.Disconnected+=reason=>{Interlocked.Increment(ref stops);stopped.TrySetResult(reason);};
    await Open(radio);
    Require((await stopped.Task.WaitAsync(TimeSpan.FromSeconds(4))).Contains("waiting for audio",StringComparison.OrdinalIgnoreCase),"status-only tail expires with audio reason");
    await Task.Delay(100);
    Require(!radio.IsConnected&&Volatile.Read(ref stops)==1,"one disconnect after audio stalls");
   }
   await using(var radio=new UberSdrClient(false,timeout)){
    int samples=0,nonzero=0;
    radio.Audio+=pcm=>{Interlocked.Add(ref samples,pcm.Length);if(Array.Exists(pcm,x=>x!=0))Interlocked.Increment(ref nonzero);};
    await Open(radio);
    await Task.Delay(1400);
    Require(radio.IsConnected&&Volatile.Read(ref samples)>2&&Volatile.Read(ref nonzero)==0,"reconnect and silent PCM stay connected");
   }
  }finally{await app.StopAsync();}
  Console.WriteLine("PASS: UberSDR expires status-only playback once and reconnects with valid silent PCM.");
 }
 static byte[] Packet(){
  byte[] p=new byte[37+8];
  "CP"u8.CopyTo(p);p[2]=2;p[3]=2;
  BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(20),24000);p[24]=2;
  BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(25),-50);
  BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(29),-100);
  BinaryPrimitives.WriteInt16BigEndian(p.AsSpan(37),500);
  BinaryPrimitives.WriteInt16BigEndian(p.AsSpan(39),700);
  BinaryPrimitives.WriteInt16BigEndian(p.AsSpan(41),900);
  BinaryPrimitives.WriteInt16BigEndian(p.AsSpan(43),1100);
  return p;
 }
 static void Require(bool ok,string detail){
  if(!ok)throw new InvalidOperationException("UberSDR check failed: "+detail);
 }
}
