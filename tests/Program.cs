using Undercroft.Images;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Hosting;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using KiwiDX;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NAudio.Wave;

if(args is ["--ubersdr-live", var receiverAddress]){
 await UberSdrChecks.RunLiveAsync(receiverAddress);
 return;
}

var activity=new AudioActivity();
if(activity.Read(0)!=0)throw new InvalidOperationException("Initial audio activity must be quiet.");
activity.Observe(new byte[]{0,64},1000);
if(activity.Read(1000)!=1||activity.Read(1241)!=0)throw new InvalidOperationException("Audio activity must react and expire.");
activity.Observe(new byte[]{0,0},1250);
if(activity.Read(1250)!=0)throw new InvalidOperationException("Digital silence must not pulse.");
Console.WriteLine("PASS: Audio activity detects PCM level, silence and stale frames.");
PresetChecks.VerifyPresetCatalog();
LocalWeatherChecks.Verify();
BackupPackageChecks.Verify();
var builder=WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseSetting("urls","http://127.0.0.1:0");
await using var app=builder.Build();
var observed=new ConcurrentQueue<string>();
string faultMode="";
app.UseWebSockets();
app.MapGet("/fixture-commands",()=>Results.Text(string.Join("\n",observed)));
app.MapPost("/fixture-fault/{next}",(string next)=>{Volatile.Write(ref faultMode,next is "busy" or "slow-waterfall" or "waterfall"?next:"");return Results.NoContent();});
app.MapGet("/status",()=>Results.Text("name=Loopback test receiver\nusers=1\nusers_max=4\n"));
app.Map("/ws/kiwi/{id}/{**channel}",async context=>{
 using var ws=await context.WebSockets.AcceptWebSocketAsync();
 using var stop=new CancellationTokenSource();
 bool waterfall=context.Request.Path.Value!.EndsWith("/W/F");
 string simulation=Volatile.Read(ref faultMode);
 if(simulation!="busy" && !(waterfall && simulation=="slow-waterfall"))await ws.SendAsync(Encoding.ASCII.GetBytes(waterfall?"MSG wf_setup=1":"MSG audio_rate=12000"),WebSocketMessageType.Binary,true,stop.Token);
 var send=Task.Run(async ()=>{
  byte[] b=new byte[waterfall?1040:522];
  Encoding.ASCII.GetBytes(waterfall?"W/F":"SND").CopyTo(b,0);
  if(waterfall)Array.Fill(b,(byte)145,16,b.Length-16);
  else {b[3]=128;b[8]=1;b[9]=214; for(int i=10;i<b.Length;i+=2){b[i]=0xe8;b[i+1]=3;}}
  try{
   if(simulation=="busy"){
    if(!waterfall)await ws.SendAsync(Encoding.ASCII.GetBytes("MSG too_busy=4"),WebSocketMessageType.Binary,true,stop.Token);
    await Task.Delay(Timeout.Infinite,stop.Token);return;
   }
   int frameCount=0;
   while(!stop.IsCancellationRequested){
    if(++frameCount==19){
     if(simulation=="waterfall"&&waterfall){await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"fixture waterfall close",stop.Token);return;}
     if(simulation=="waterfall"&&!waterfall)await ws.SendAsync(Encoding.ASCII.GetBytes("MSG audio_adpcm_state=bogus,7 other=metadata"),WebSocketMessageType.Binary,true,stop.Token);
     if(simulation=="limit"&&!waterfall){
      await ws.SendAsync(Encoding.ASCII.GetBytes("MSG ip_limit=15"),WebSocketMessageType.Binary,true,stop.Token);
      await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation,"owner limit",stop.Token);return;
     }
    }
    await ws.SendAsync(b,WebSocketMessageType.Binary,true,stop.Token);await Task.Delay(30,stop.Token);
   }
  }catch(OperationCanceledException){}catch(WebSocketException){}
 });
 try{
  var buffer=new byte[1024];
  while(ws.State==WebSocketState.Open){var m=await ws.ReceiveAsync(buffer,CancellationToken.None);
   if(m.MessageType==WebSocketMessageType.Close){stop.Cancel();await send;await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"test complete",CancellationToken.None);break;}
   observed.Enqueue(Encoding.UTF8.GetString(buffer,0,m.Count));}
 }catch(WebSocketException){}finally{stop.Cancel();await send;}
});
// Local fixture for the beta UI's ordinary receiver and retune states.
app.MapPost("/beta-uber/connection",()=> Results.Json(new { allowed=true }));
app.Map("/beta-uber/ws",async context=>{
 using var ws=await context.WebSockets.AcceptWebSocketAsync();
 using var encoder=new ZstdSharp.Compressor();
 var raw=new byte[37+480];
 "CP"u8.CopyTo(raw);raw[2]=2;raw[3]=2;
 System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(20),12000);raw[24]=1;
 var packet=encoder.Wrap(raw).ToArray();
 await ws.SendAsync(packet.AsMemory(),WebSocketMessageType.Binary,true,context.RequestAborted);
 var buffer=new byte[1024];
 try {
  var msg=await ws.ReceiveAsync(buffer.AsMemory(),context.RequestAborted);
  if(msg.MessageType!=WebSocketMessageType.Text)return;
  await ws.SendAsync("""{"type":"error","error":"Requested frequency is outside the active range."}"""u8.ToArray().AsMemory(),
   WebSocketMessageType.Text,true,context.RequestAborted);
  if((await ws.ReceiveAsync(buffer.AsMemory(),context.RequestAborted)).MessageType==WebSocketMessageType.Close)
   await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"done",context.RequestAborted);
 }catch(WebSocketException){}catch(OperationCanceledException){}
});
app.Map("/open/ws",async context=>{
 using var socket=await context.WebSockets.AcceptWebSocketAsync();
 var buf=new byte[4096];
 while(socket.State==WebSocketState.Open){
  var msg=await socket.ReceiveAsync(buf,CancellationToken.None);
  if(msg.MessageType==WebSocketMessageType.Close)break;
  string raw=Encoding.UTF8.GetString(buf,0,msg.Count);
  if(raw.Contains("connectionproperties")){
   async Task Send(string content)=>await socket.SendAsync(Encoding.UTF8.GetBytes(content),WebSocketMessageType.Text,true,CancellationToken.None);
   await Send("""{"type":"profiles","value":[{"id":"test","name":"Test HF"}]}""");
   await Send("""{"type":"config","value":{"center_freq":15770000,"samp_rate":40000,"audio_compression":"none","fft_compression":"none","sdr_id":"mock","profile_id":"hf"}}""");
   await Send("""{"type":"smeter","value":0}""");
   await Send("""{"type":"smeter","value":1e-8}""");
  }else if(raw.Contains("offset_freq")){
   var levels=new byte[257];levels[0]=1;
   for(int i=1;i<levels.Length;i+=4)BitConverter.GetBytes(-100f).CopyTo(levels,i);
   await socket.SendAsync(levels,WebSocketMessageType.Binary,true,CancellationToken.None);
   await socket.SendAsync(new byte[]{2,232,3},WebSocketMessageType.Binary,true,CancellationToken.None);
  }
 }
});
await app.StartAsync();
var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
if(args.Contains("--serve-ui-fixture")){
 string sink=Environment.GetEnvironmentVariable("UNDERCROFT_FIXTURE_ADDRESS")??throw new InvalidOperationException("Missing fixture address path.");
 File.WriteAllText(sink,address);await app.WaitForShutdownAsync();return;
}
if(!ReceiverCapabilities.Accepts("SDRconnect",119400)||ReceiverCapabilities.Accepts("KiwiSDR",119400)||
  !ReceiverCapabilities.Accepts("FM-DX",99500)||ReceiverCapabilities.Accepts("FM-DX",9395)||
  ReceiverCapabilities.Mode("FM-DX","AM")!="WFM"||ReceiverCapabilities.Mode("KiwiSDR","WFM")!="AM"||
  !ReceiverCapabilities.TryAddress("SDRconnect","ws://127.0.0.1:5454",out _)||
  ReceiverCapabilities.TryAddress("SDRconnect","ws://user:pass@host.example",out _))
 throw new InvalidOperationException("Receiver preview band/mode isolation failed.");
await SdrConnectChecks.RunAsync();
await FmDxChecks.VerifyAsync();
await UberSdrChecks.RunAsync();
var tape=Path.Combine(Path.GetTempPath(),$"undercroft-smoke-{Guid.NewGuid():N}.wav");
try{
 await using var client=new KiwiClient(playbackEnabled:false);
 var frame=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
 var demod=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
 client.DemodulatedAudio+=data=>demod.TrySetResult(data);
 client.WaterfallLine+=(_,bytes)=>frame.TrySetResult(bytes);
 await client.ConnectAsync(address,15_770_000,"AM",8000);
 byte[] actual=await frame.Task.WaitAsync(TimeSpan.FromSeconds(4));
 if(actual.Length!=1024||actual[500]!=145)throw new Exception("Invalid waterfall data.");
 byte[] tap=await demod.Task.WaitAsync(TimeSpan.FromSeconds(4));
 if(tap.Length==0||BitConverter.ToInt16(tap,0)!=1000)throw new Exception("Image decoder audio tap did not receive PCM.");
 client.StartRecording(tape);
 await Task.Delay(500);
 if(client.StopRecording()!=tape)throw new Exception("Recording path mismatch.");
 using(var wav=new WaveFileReader(tape)){
  if(wav.WaveFormat.SampleRate!=12000||wav.WaveFormat.BitsPerSample!=16||wav.WaveFormat.Channels!=1)throw new Exception("Invalid WAV format.");
  var sample=new byte[2];
  if(wav.Read(sample,0,2)!=2||BitConverter.ToInt16(sample)!=1000)throw new Exception("Wrong WAV sample.");
 }
 client.SetFrequency(10_000_000);
 client.SetWaterfallView(9,10_000_000);
 await Task.Delay(300);
 if(!observed.Any(x=>x.Contains("freq=15770.000"))||!observed.Any(x=>x.Contains("freq=10000.000"))||!observed.Any(x=>x.Contains("zoom=9 cf=10000.000")))
  throw new Exception("Tuning or waterfall command missing: "+string.Join(", ",observed));
 client.StartRecording(tape+".partial.wav");await Task.Delay(200);await client.DisconnectAsync();
 using(var partial=new WaveFileReader(tape+".partial.wav")){if(partial.Length<2)throw new Exception("Failed to preserve recording on disconnect.");}
 Console.WriteLine("PASS: Kiwi handshake, tuning, waterfall, PCM/WAV, clean disconnect and recording preservation (loopback fixture).");
}finally{File.Delete(tape);File.Delete(tape+".partial.wav");}


Volatile.Write(ref faultMode,"waterfall");
await using(var client=new KiwiClient(playbackEnabled:false)){
 var lost=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
 int audioEvents=0;
 client.WaterfallUnavailable+=(_,reason)=>lost.TrySetResult(reason);
 client.Level+=_=>Interlocked.Increment(ref audioEvents);
 await client.ConnectAsync(address,9_395_000,"AM",8000);
 string why=await lost.Task.WaitAsync(TimeSpan.FromSeconds(5));
 int count=audioEvents;
 await Task.Delay(750);
 if(!why.Contains("Audio is still connected")||!client.IsConnected||audioEvents<=count)
  throw new Exception("Waterfall closure or optional metadata incorrectly interrupted audio.");
}
Volatile.Write(ref faultMode,"limit");
await using(var client=new KiwiClient(playbackEnabled:false)){
 var lost=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
 client.Error+=(_,reason)=>lost.TrySetResult(reason);
 await client.ConnectAsync(address,9_395_000,"AM",8000);
 string why=await lost.Task.WaitAsync(TimeSpan.FromSeconds(5));
 if(!why.Contains("daily listening limit"))throw new Exception("Receiver session limit was masked: "+why);
}
Volatile.Write(ref faultMode,"");
Console.WriteLine("PASS: optional metadata, audio survives waterfall-only close, receiver time limit reported.");

await using(var client=new OpenWebRxClient()){
 var audio=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
 var spec=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
 var profiles=new TaskCompletionSource<int>();
 var level=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
 client.Level+=v=>level.TrySetResult(v);
 client.Audio+=a=>audio.TrySetResult(a);client.Spectrum+=a=>spec.TrySetResult(a);client.Profiles+=p=>profiles.TrySetResult(p.Length);
 await client.ConnectAsync(address+"/open",15_770_000,"am",8_000);
 if(!(await audio.Task).SequenceEqual(new byte[]{232,3})||(await spec.Task)[600]!=155||(await profiles.Task)!=1||Math.Abs(await level.Task.WaitAsync(TimeSpan.FromSeconds(3))+80)>.05)
  throw new Exception("OpenWebRX fixture returned incorrect audio, FFT, or profile data.");
}
Console.WriteLine("PASS: OpenWebRX control handshake, profile discovery, binary PCM and FFT (loopback fixture).");
var compressedAudio=new OpenWebRxAdpcm();
if(compressedAudio.DecodeAudio(new byte[]{(byte)'S',(byte)'Y'}).Length!=0||
   !compressedAudio.DecodeAudio(new byte[]{(byte)'N',(byte)'C',0,0,0,0,0x17}).SequenceEqual(new byte[]{11,0,17,0}))
 throw new Exception("OpenWebRX ADPCM sync and low-nibble-first sample order failed.");

var json="""<script>var receivers = [{"label":"Test Maryland","location":{"coordinates":[-76,39],"type":"Point"},"receivers":[{"label":"Alpha &amp; Beta","type":"KiwiSDR","url":"http://example.com:8073"},{"label":"Unsafe","type":"KiwiSDR","url":"javascript:alert(1)"}]}];</script>""";
var directory=Discovery.ParseDirectory(json);
if(directory.Count!=Catalog.Featured.Length+1||directory[^1].Name!="Alpha & Beta"||directory[^1].Distance>100)throw new Exception("Directory fixture failed.");
var mixedDirectory=Discovery.ParseDirectory("""<script>var receivers = [null,{"label":"Receiver with incomplete map data","location":{"coordinates":[null,39]},"receivers":[null,{"label":"Still usable","type":"KiwiSDR","url":"https://example.org:8073"}]}];</script>""");
if(mixedDirectory.Count!=Catalog.Featured.Length+1||mixedDirectory[^1].Name!="Still usable"||mixedDirectory[^1].Lat is not null)
 throw new Exception("Directory must retain valid receivers when optional coordinates are missing.");
var b=Discovery.ParseSchedule("9395;2300-0100;Mo;USA;Test;E;NAm;;1;;")[0];
if(!b.IsOn(new DateTimeOffset(2026,12,8,0,30,0,TimeSpan.Zero))||b.IsOn(new DateTimeOffset(2026,12,9,0,30,0,TimeSpan.Zero)))throw new Exception("UTC/day crossover failed.");
if(Discovery.Season(new DateTime(2026,12,8))!="b26"||Discovery.Season(new DateTime(2027,1,1))!="b26")throw new Exception("Season mapping failed.");
if(Environment.GetEnvironmentVariable("UNDERCROFT_DIRECTORY_FIXTURE") is string dirFile)
 Console.WriteLine($"Parsed {Discovery.ParseDirectory(File.ReadAllText(dirFile)).Count} Receiverbook and built-in receivers.");
if(Environment.GetEnvironmentVariable("UNDERCROFT_SCHEDULE_FIXTURE") is string skedFile)
 Console.WriteLine($"Parsed {Discovery.ParseSchedule(File.ReadAllText(skedFile,System.Text.Encoding.Latin1)).Count} EiBi shortwave schedule entries.");
Console.WriteLine("PASS: directory parsing, URL validation, distance, and UTC scheduling.");

if(Catalog.Featured.Length<48||Catalog.Memories.Length<60)throw new Exception("Missing built-in catalog data.");
if(Catalog.Featured.Select(x=>x.Address.TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Catalog.Featured.Length||
 Catalog.Featured.Any(x=>!Discovery.Validate(x.Address,out _)))throw new Exception("Duplicate or invalid built-in receiver.");
if(Catalog.Memories.Any(x=>x.Khz<10||x.Khz>6_000_000||x.Mode is not ("AM" or "USB" or "LSB" or "CW" or "NFM")))throw new Exception("Bad preset frequency or mode.");
if(!Catalog.Memories.Any(x=>x.Name=="NMF Boston · 6340.5"&&x.Khz==6338.6&&x.Mode=="USB"))throw new Exception("Weatherfax preset is not dial-adjusted.");
Console.WriteLine($"PASS: {Catalog.Featured.Length} built-in receivers and {Catalog.Memories.Length} presets across {Catalog.Memories.Select(x=>x.Bank).Distinct().Count()} banks.");

var checkTime=new DateTimeOffset(2026,12,8,22,0,0,TimeSpan.Zero);
var feed=new FeedStamp("b26",checkTime.AddHours(-4));
if(!FeedState.Fresh(feed,"b26",TimeSpan.FromHours(24),checkTime)||FeedState.Fresh(feed,"a27",TimeSpan.FromHours(24),checkTime)||FeedState.Fresh(feed,"b26",TimeSpan.FromHours(3),checkTime)||FeedState.Fresh(feed,"b26",TimeSpan.FromHours(24),checkTime.AddHours(-5)))throw new Exception("Incorrect feed freshness.");
if(FeedState.Age(feed,checkTime)!="4h ago")throw new Exception("Incorrect freshness badge.");
Console.WriteLine("PASS: schedule and directory cache age, season rollover, and clock rollback.");
var midAtlantic=new ReceiverEntry("Maryland","http://md.test:8073","KiwiSDR","Maryland",39.4,-76.7);
var europe=new ReceiverEntry("Germany","http://de.test:8073","KiwiSDR","Germany",49,8);
var unknown=new ReceiverEntry("No coordinates","http://unknown.test:8073","KiwiSDR","Unknown");
var browserRx=new ReceiverEntry("Browser","https://browser.test","WebSDR","Germany",49,8);
var candidates=new[]{midAtlantic,europe,unknown,browserRx};
var broadcast=new Broadcast(5950,"0000-2400","","USA","Station","E","Eu");
if(ReceiverSuggestions.For(broadcast,candidates,new[]{midAtlantic.Address})?.Receiver!=europe||
   ReceiverSuggestions.For(broadcast with{Target="NAm"},candidates,Array.Empty<string>()) is not null||
   ReceiverSuggestions.For(broadcast with{Target="?"},candidates,Array.Empty<string>()) is not null||
   ReceiverSuggestions.For(broadcast,new[]{unknown,browserRx},Array.Empty<string>()) is not null||
   ReceiverSuggestions.For(broadcast with{Khz=449475},candidates,Array.Empty<string>()) is not null||
   !ReceiverSuggestions.Favorites(candidates,new[]{europe.Address+"/",europe.Address,midAtlantic.Address}).SequenceEqual(new[]{europe,midAtlantic}))
 throw new Exception("Receiver favorites or On Air ranking failed.");
Console.WriteLine("PASS: pinned receiver order, regional recommendations, exclusions, and fallback.");

if(!FeedState.NorthAmerica("ENA")||!FeedState.NorthAmerica("WNAm")||FeedState.NorthAmerica("SAm"))throw new Exception("North America target codes incorrectly classified.");

static string HfccRow(string call,string site,string start="1800",string stop="2400"){
 char[] row=Enumerable.Repeat(' ',150).ToArray();
 void At(int i,string v)=>v.CopyTo(0,row,i,v.Length);
 At(0," 5950");At(6,start);At(11,stop);At(47,site);At(117,call);return new(row);
}
string Site(string code,string name,string adm,string lat,string lon)=>$"{code,-4}{name,-31}{adm,-4}{lat,-6}{lon}";
var table=Site("WOF","Woofferton","G","52N19","002W43")+"\n"+Site("RMI","Okeechobee","USA","27N28","080W56");
var bbc=new Broadcast(5950,"1900-1930","","G","BBC World Service","E","NAm");
var hf=Hfcc.Parse(table,HfccRow("BBC","WOF")+"\n"+HfccRow("RMI","RMI")+"\n"+HfccRow("BBC","RMI","1000","1200"));
if(hf.SiteCount!=2||hf.ScheduleCount!=3||hf.Match(bbc).Site?.Name!="Woofferton"||
   Hfcc.Parse(table,HfccRow("BBC","WOF")+"\n"+HfccRow("BBC","RMI")).Match(bbc)!=(null,true))
 throw new Exception("HFCC site parsing or conservative identity/time match failed.");
var ny=Discovery.ParseSchedule("8933;0000-2400;;USA;New York Radio;E;NAO;bg;;;").Single();
var calverton=new ReceiverEntry("Calverton","http://calverton.test:8073","KiwiSDR","NY",40.92,-72.75);
var near=ReceiverSuggestions.For(ny,candidates.Append(calverton),Array.Empty<string>(),hf);
if(ny.SiteCode!="bg"||ReceiverSuggestions.Mode(ny)!="USB"||near?.Receiver!=calverton||near.Alternate is null||
   !near.Reason.Contains("Riverhead")||ReceiverSuggestions.VerifiedSite(ny with{Target="SAm"}) is not null||
   ReceiverSuggestions.VerifiedSite(ny with{Khz=6604})?.Name!="Barnegat, NJ")
 throw new Exception("Known utility site, mode, alternate, or regional ambiguity failed.");
Console.WriteLine("PASS: HFCC package rows, time and identity match, ambiguous fallback, and verified USB utility routes.");

var doubleRx=new[]{new ReceiverEntry("Westminster · Europe V Beam","http://beam.test:8074","KiwiSDR","MD",39.704,-76.974),
 new ReceiverEntry("Westminster · Sky Loop","http://loop.test:8077","KiwiSDR","MD",39.704,-76.974)};
var florida=new ReceiverEntry("FL Loop","http://florida.test:8073","KiwiSDR","FL",27.9,-81);
var wrmi=new Broadcast(9395,"0000-2400","","USA","WRMI","E","NAm");
var choose=ReceiverSuggestions.For(wrmi,doubleRx.Append(florida),new[]{doubleRx[0].Address});
if(choose?.Receiver!=doubleRx[1]||choose.Alternate!=florida)throw new Exception("North America broadcast must prefer the broad receive antenna and keep a nearby TX alternative.");
if(ReceiverSuggestions.For(broadcast with{Target="NAm"},doubleRx,new[]{doubleRx[0].Address}) is not null)
 throw new Exception("Unknown North American transmitter must not silently nominate a Westminster antenna.");
var wwvh=new Broadcast(10000,"0000-2400","","USA","WWVH Hawaii (f.ann.)","E","WNA");
var oahu=Catalog.Featured.Single(r=>r.Name.StartsWith("Kaʻena Point",StringComparison.Ordinal));
var kfs=Catalog.Featured.Single(r=>r.Name.Contains("Half Moon Bay southwest",StringComparison.Ordinal));
var hi=ReceiverSuggestions.For(wwvh,new[]{oahu,kfs,doubleRx[0]},Array.Empty<string>());
if(hi?.Receiver!=oahu||hi.Alternate!=kfs||ReceiverSuggestions.For(wwvh,new[]{doubleRx[0],kfs},Array.Empty<string>())?.Receiver!=kfs||
   ReceiverSuggestions.ListeningBroadcast(ny)||!ReceiverSuggestions.ListeningBroadcast(wrmi))
 throw new Exception("Hawaii path preference or broadcast filter failed.");
Console.WriteLine("PASS: broad-vs-directional tie-breaking, Hawaii fallback, distinct path recommendation, and broadcast filter.");

using(var zipBytes=new MemoryStream()){
 using(var workbook=new System.IO.Compression.ZipArchive(zipBytes,System.IO.Compression.ZipArchiveMode.Create,true)){
  using var stream=workbook.CreateEntry("xl/worksheets/sheet1.xml").Open();
  using var outFile=new StreamWriter(stream);
  string Cell(string a,string v)=>$"<c r='{a}' t='inlineStr'><is><t>{v}</t></is></c>";
  outFile.Write("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>");
  outFile.Write("<row>"+Cell("C3","7730 kHz")+Cell("G3","9395 kHz")+Cell("I3","5950 kHz")+Cell("L3","9955 kHz")+"</row>");
  outFile.Write("<row>"+Cell("A5","0000")+Cell("G5","G")+"</row>");
  outFile.Write("<row>"+Cell("A9","0100")+Cell("G9","G")+"</row>");
  outFile.Write("<row>"+Cell("A377","WRMI System G Schedule")+"</row>");
  outFile.Write("<row>"+Cell("A380","ET")+Cell("B380","Monday")+Cell("H380","Sunday")+"</row>");
  outFile.Write("<row>"+Cell("A386","7:00 pm")+Cell("B386","Radio Prague International")+Cell("I386","9395.0")+"</row>");
  outFile.Write("<row>"+Cell("A387","7:15 pm")+Cell("I387","9395.0")+"</row>");
  outFile.Write("<row>"+Cell("A388","7:30 pm")+Cell("C388","New Beginning")+Cell("I388","9395.0")+"</row>");
  outFile.Write("<row>"+Cell("A390","8:00 pm")+Cell("C390","Blues Radio Intl")+Cell("I390","9395.0")+"</row>");
  outFile.Write("<row>"+Cell("A391","8:30 pm")+Cell("C391","World of Radio")+Cell("I391","9395.0")+"</row>");
  outFile.Write("</sheetData><mergeCells><mergeCell ref='B386:F386'/></mergeCells></worksheet>");
 }
 var titles=WrmiProgrammes.Parse(zipBytes.ToArray());
 var utc=new DateTimeOffset(2026,12,9,0,5,0,TimeSpan.Zero);
 if(titles.Find(9395,utc)?.Title!="Radio Prague International"||titles.Find(9395,utc.AddMinutes(15)) is not {Title:null,System:'G'}||
    titles.Find(9395,utc.AddHours(1))?.Title!="Blues Radio Intl"||titles.Find(5950,utc) is not null)
  throw new Exception("WRMI system routing, merged weekday, midnight conversion, or unknown title failed.");
 Console.WriteLine("PASS: WRMI timetable resolves merged weekday titles and keeps unlabeled slots unknown.");
}

var routeWithoutCoords=new ReceiverEntry("Manual Kiwi","http://loopback.test:8073","KiwiSDR","Manual");
string serialized=System.Text.Json.JsonSerializer.Serialize(routeWithoutCoords);
if(serialized.Contains("Distance",StringComparison.Ordinal)||System.Text.Json.JsonSerializer.Deserialize<ReceiverEntry>(serialized)!=routeWithoutCoords)
 throw new Exception("Optional receiver coordinates must not prevent history or preference saves.");
Console.WriteLine("PASS: manual receivers without coordinates can be persisted safely.");

string WbcqRow(int freq,string day,string start,string end,string title)=>$"<tr><td>{freq}</td><td>{day}</td><td>{start}</td><td>{end}</td><td>UTC</td><td>Su</td><td>time</td><td>time</td><td>EST</td><td><a href='index.php'>{title}</a></td></tr>";
var wbcq=WbcqGuide.Parse("<table>"+WbcqRow(7490,"Su","2300","0015","Tom Call Theater")+
 WbcqRow(7490,"Mo","0015","0100","Le Show with Harry Shearer")+
 WbcqRow(5130,"Mo","0000","0100","Radio Timtron Worldwide")+
 WbcqRow(7490,"Mo","0200","0330","Plain Old Doug Show")+
 WbcqRow(7490,"Mo","0230","0330","The Warning with Tony Lamb")+"</table>");
var monday=new DateTimeOffset(2026,12,7,0,0,0,TimeSpan.Zero);
if(wbcq.Count!=5||wbcq.At(7490,monday.AddMinutes(2))?.Title!="Tom Call Theater"||
   wbcq.At(7490,monday.AddMinutes(15))?.Title!="Le Show with Harry Shearer"||
   wbcq.At(5130,monday)?.Title!="Radio Timtron Worldwide"||wbcq.At(7490,monday.AddHours(3)) is not { Ambiguous:true,Title:null }||
   wbcq.At(6160,monday) is not null)
 throw new Exception("WBCQ guide title, overlap, or UTC rollover failed.");
Console.WriteLine("PASS: WBCQ titles match UTC frequency slots; overnight and ambiguous cases checked.");

static byte[] TonePcm(IEnumerable<(double Hz,double DurationMs)> runs){
 const int sampleRate=AudioTones.Rate;
 double phase=0,edge=0;
 int sample=0;
 using var ms=new MemoryStream();
 foreach(var (hz,len) in runs){
  edge+=len*sampleRate/1000;
  int stop=(int)Math.Round(edge);
  while(sample<stop){
   phase+=2*Math.PI*hz/sampleRate;
   short pcm=(short)(Math.Sin(phase)*12500);
   ms.WriteByte((byte)pcm);ms.WriteByte((byte)(pcm>>8));sample++;
  }
 }
 return ms.ToArray();
}
static (double Hz,double DurationMs)[] Vis(int mode){
 var x=new List<(double,double)>{(1900,300),(1200,10),(1900,300),(1200,30)};
 int parity=0;
 for(int i=0;i<7;i++){bool one=(mode&(1<<i))!=0;parity^=one?1:0;x.Add((one?1100:1300,30));}
 x.Add((parity==1?1100:1300,30));x.Add((1200,30));
 return x.ToArray();
}
static void PushSegments(AudioTones receiver,byte[] pcm){
 for(int i=0;i<pcm.Length;i+=526)
  receiver.Push(pcm.AsSpan(i,Math.Min(526,pcm.Length-i)));
}
static int Red(int rgb)=>(rgb>>16)&255;
static int Green(int rgb)=>(rgb>>8)&255;
static int Blue(int rgb)=>rgb&255;
var faxRows=new List<int[]>();
var chart=new FaxImage((_,data)=>faxRows.Add(data),()=>{});
PushSegments(new AudioTones(chart.Push),TonePcm(new[]{(0d,500d),(1500d,250d),(2300d,250d),(2300d,250d),(1500d,250d)}));
if(faxRows.Count!=2||faxRows.Any(row=>row.Length!=1810)||Red(faxRows[0][300])>15||Red(faxRows[0][1500])<235||
 Red(faxRows[1][300])<235||Red(faxRows[1][1500])>15)throw new Exception("120/576 radiofax tone-to-image fixture failed.");
Console.WriteLine("PASS: weatherfax from PCM chunks; 120 LPM, IOC 576, black and white levels.");
void TestSstv(int code,string name,int width,int height,(double,double)[] tail,Func<int[][],bool> check){
 var rows=new List<int[]>();var result=(W:0,H:0,Name:"");
 var decoder=new SstvImage(_=>{},(w,h,n)=>result=(w,h,n),(_,p)=>rows.Add(p),()=>{});
 PushSegments(new AudioTones(decoder.Push),TonePcm(Vis(code).Concat(tail).Append((1900d,45d))));
 if(result!=(width,height,name)||!check(rows.ToArray()))
  throw new Exception($"SSTV {name} fixture failed. Result {result}, rows {rows.Count}.");
}
var martinLine=new (double,double)[]{(1200,4.862),(1500,.572),(2300,146.432),(1500,.572),(1500,146.432),(1500,.572),(1500,146.432),(1500,.572)};
TestSstv(44,"Martin M1",320,256,martinLine.Concat(martinLine).ToArray(),
 rows=>rows.Length>=2&&rows.All(a=>Green(a[160])>235&&Red(a[160])<18&&Blue(a[160])<18));
TestSstv(8,"Robot 36",320,240,new (double,double)[]{(1200,9),(1500,3),(1901,88),(1500,4.5),(1900,1.5),(2170,44),
 (1200,9),(1500,3),(1901,88),(2300,4.5),(1900,1.5),(1900,44)},
 rows=>rows.Length>=2&&rows.All(a=>Red(a[160])>210&&Green(a[160])<115&&Blue(a[160]) is >95 and <160));
TestSstv(95,"PD120",640,496,new (double,double)[]{(1200,20),(1500,2.08),(1800,121.6),(1900,121.6),(1900,121.6),(2100,121.6)},
 rows=>rows.Length==2&&Math.Abs(Red(rows[0][320])-96)<15&&Math.Abs(Red(rows[1][320])-191)<15);
Console.WriteLine("PASS: SSTV VIS parity, RGB sequencing, and chroma from synthesized Robot 36, Martin M1, and PD120 PCM.");

var sustained=new List<int[]>();bool complete=false;
var longMartin=new SstvImage(_=>{},(_,_,_)=>{},(_,pixels)=>sustained.Add(pixels),()=>complete=true);
PushSegments(new AudioTones(longMartin.Push),TonePcm(Vis(44).Concat(Enumerable.Range(0,256).SelectMany(_=>martinLine)).Append((1900d,45d))));
if(!complete||sustained.Count!=256||new[]{0,128,255}.Any(i=>Green(sustained[i][160])<235||Blue(sustained[i][160])>18))
 throw new Exception("Full Martin M1 frame did not retain line synchronization.");
Console.WriteLine("PASS: full Martin M1 frame reconstructs all 256 lines and signals completion.");
