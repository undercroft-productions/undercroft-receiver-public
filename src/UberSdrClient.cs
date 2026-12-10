// Independent receive-only client for the public UberSDR wire protocol.
// https://github.com/madpsy/ka9q_ubersdr/blob/main/pcm_binary.go
using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using ZstdSharp;

sealed class UberSdrClient : IPreviewReceiverClient {
 static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(8)};
 readonly CancellationTokenSource stop=new();
 readonly ClientWebSocket socket=new();
 readonly Channel<Tuning> tunes=Channel.CreateBounded<Tuning>(new BoundedChannelOptions(1){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true,SingleWriter=false});
 readonly TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
 readonly bool probe;
 readonly TimeSpan playbackTimeout;
 readonly byte[] pcm=new byte[128*1024];
 readonly UberSdrPcm converter=new();
 Task? receiving,sending;
 int disposed,terminal,currentWidth=5000;
 // v2 is supported by older receivers; convert reported per-Hz noise to filter power.
 const int ProtocolVersion=2;
 public UberSdrClient():this(false){}
 internal UberSdrClient(bool probe,TimeSpan? playbackTimeout=null){
  this.probe=probe;this.playbackTimeout=playbackTimeout??TimeSpan.FromSeconds(18);
  if(this.playbackTimeout<=TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(playbackTimeout));
 }
 public bool IsConnected=>!stop.IsCancellationRequested&&socket.State==WebSocketState.Open&&ready.Task.IsCompletedSuccessfully;
 public int AudioSampleRate=>UberSdrPcm.OutputRate;
 public event Action<byte[]>? Audio;
 public event Action<byte[]>? Spectrum { add {} remove {} }
 public event Action<double>? Level { add {} remove {} } // RF-instrument scale is dBm; UberSDR reports dBFS.
 public event Action<string>? Disconnected,Status;
 internal event Action<double>? Snr;
 internal static bool Supports(string mode)=>WireMode(mode) is not null;
 static string? WireMode(string mode)=>mode.ToLowerInvariant() switch {
  "am" or "amn"=>"am", "sam"=>"sam", "usb" or "usn"=>"usb", "lsb" or "lsn"=>"lsb",
  "cw" or "cwn" or "cwu"=>"cwu", "cwl"=>"cwl", "fm" or "nfm"=>"nfm", _=>null
 };
 internal readonly record struct Tuning(long Hz,string Mode,int Low,int High);
 static Tuning GetTuning(double hz,string mode,int width){
  if(!double.IsFinite(hz)||hz<1_000||hz>1_000_000_000)throw new ArgumentOutOfRangeException(nameof(hz),"Enter a valid receiver frequency.");
  var wire=WireMode(mode)??throw new NotSupportedException("UberSDR supports AM, SAM, USB, LSB, CW, and narrow FM.");
  width=Math.Clamp(width<=0?wire switch{"am" or "sam"=>6000,"cwu" or "cwl"=>500,"nfm"=>10000,_=>2700}:width,100,12000);
  (int low,int high)=wire switch{"usb"=>(300,Math.Max(400,width)),"lsb"=>(-Math.Max(400,width),-300),"cwu" or "cwl"=>(-width/2,width/2),_=>(-width/2,width/2)};
  return new((long)Math.Round(hz),wire,low,high);
 }
 static Uri Endpoint(Uri address,string path)=>new UriBuilder(address){Path=address.AbsolutePath.TrimEnd('/')+"/"+path,Query="",Fragment=""}.Uri;
 static string SafeText(string? s,string fallback){
  if(string.IsNullOrWhiteSpace(s))return fallback;
  return new string(s.Where(c=>!char.IsControl(c)).Take(220).ToArray());
 }
 static string? StringProperty(JsonElement e,string key)=>e.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;
 static async Task RegisterAsync(Uri root,string session,CancellationToken ct){
  using var request=new HttpRequestMessage(HttpMethod.Post,Endpoint(root,"connection"));
  request.Headers.UserAgent.ParseAdd("UndercroftReceiver/1.1");
  request.Content=JsonContent.Create(new{user_session_id=session});
  using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
  if(!response.IsSuccessStatusCode&&response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
   throw new IOException($"UberSDR session request failed (HTTP {(int)response.StatusCode}).");
  using var storage=new MemoryStream();
  using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
  byte[] b=new byte[4096];
  int n;
  while((n=await stream.ReadAsync(b.AsMemory(),ct).ConfigureAwait(false))>0){
   if(storage.Length+n>32768)throw new IOException("UberSDR session response is too large.");
   storage.Write(b,0,n);
  }
  using var reply=JsonDocument.Parse(storage.ToArray(),new JsonDocumentOptions{MaxDepth=16});
  var r=reply.RootElement;
  if(!response.IsSuccessStatusCode||!r.TryGetProperty("allowed",out var permit)||permit.ValueKind!=JsonValueKind.True)
   throw new IOException(SafeText(StringProperty(r,"reason"),"UberSDR did not admit the session (it may be full or private)."));
 }
 public Task ConnectAsync(string address,double hz,string mode,int bandwidth)=>ConnectAsync(address,hz,mode,bandwidth,CancellationToken.None);
 internal async Task ConnectAsync(string address,double hz,string mode,int bandwidth,CancellationToken ct){
  if(!Discovery.Validate(address,out var root))throw new ArgumentException("Enter an HTTP or HTTPS UberSDR address.",nameof(address));
  if(root.Query.Length>0||root.Fragment.Length>0)throw new ArgumentException("Use the receiver base address without query parameters.",nameof(address));
  var tuning=GetTuning(hz,mode,bandwidth);
  currentWidth=tuning.High-tuning.Low;
  string session=Guid.NewGuid().ToString();
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token,ct);
  deadline.CancelAfter(TimeSpan.FromSeconds(probe?6:13));
  var token=deadline.Token;
  try{
   await RegisterAsync(root,session,token).ConfigureAwait(false);
   var query=FormattableString.Invariant($"frequency={tuning.Hz}&mode={tuning.Mode}&bandwidthLow={tuning.Low}&bandwidthHigh={tuning.High}&format=pcm-zstd&version={ProtocolVersion}&user_session_id={session}");
   var endpoint=new UriBuilder(Endpoint(root,"ws")){Scheme=root.Scheme=="https"?"wss":"ws",Query=query};
   socket.Options.SetRequestHeader("Origin",root.GetLeftPart(UriPartial.Authority));
   socket.Options.SetRequestHeader("User-Agent","UndercroftReceiver/1.1");
   socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);
   await socket.ConnectAsync(endpoint.Uri,token).ConfigureAwait(false);
   receiving=Task.Run(ReceiveAsync);
   await ready.Task.WaitAsync(token).ConfigureAwait(false);
   if(!probe)sending=Task.Run(SendTuningAsync);
  }catch(OperationCanceledException) when(!ct.IsCancellationRequested&&!stop.IsCancellationRequested){
   Shutdown();throw new TimeoutException("The UberSDR receiver did not send audio in time.");
  }catch{Shutdown();throw;}
 }
 public void Tune(double hz,string mode,int bandwidth){
  if(!IsConnected)return;
  try{tunes.Writer.TryWrite(GetTuning(hz,mode,bandwidth));}
  catch(Exception ex) when(ex is ArgumentException or NotSupportedException){Status?.Invoke(ex.Message);}
 }
 public void SetView(double centerHz,double spanHz) { } // This client is audio-only.
 async Task SendTuningAsync(){
  try{
   while(await tunes.Reader.WaitToReadAsync(stop.Token).ConfigureAwait(false)){
    await Task.Delay(120,stop.Token).ConfigureAwait(false);
    if(!tunes.Reader.TryRead(out var request))continue;
    Volatile.Write(ref currentWidth,request.High-request.Low);
    byte[] json=JsonSerializer.SerializeToUtf8Bytes(new{type="tune",frequency=request.Hz,mode=request.Mode,bandwidthLow=request.Low,bandwidthHigh=request.High});
    await socket.SendAsync(json.AsMemory(),WebSocketMessageType.Text,true,stop.Token).ConfigureAwait(false);
   }
  }catch(Exception ex){Fail(ex);}
 }
 async Task ReceiveAsync(){
  try{
   using var zstd=new Decompressor();
   byte[] frame=new byte[128*1024];
   long lastAudio=Environment.TickCount64;
   while(!stop.IsCancellationRequested){
    // Status chatter must not extend playback or an in-flight fragment's PCM deadline.
    TimeSpan remaining=probe?TimeSpan.FromSeconds(7):playbackTimeout-TimeSpan.FromMilliseconds(Environment.TickCount64-lastAudio);
    if(remaining<=TimeSpan.Zero)throw new IOException("Timed out waiting for audio.");
    using var idle=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    idle.CancelAfter(remaining);
    var token=idle.Token;
    int length=0;
    ValueWebSocketReceiveResult part;
    do{
     if(length==frame.Length)throw new IOException("UberSDR sent an oversized packet.");
     part=await socket.ReceiveAsync(frame.AsMemory(length),token).ConfigureAwait(false);
     if(part.MessageType==WebSocketMessageType.Close)throw new IOException("The receiver closed this session.");
     length+=part.Count;
    }while(!part.EndOfMessage);
    if(length==0)continue;
    if(part.MessageType==WebSocketMessageType.Text){
     using var msg=JsonDocument.Parse(frame.AsMemory(0,length),new JsonDocumentOptions{MaxDepth=16});
     var r=msg.RootElement;
     if(StringProperty(r,"type") is "error"){
      var detail=SafeText(StringProperty(r,"error"),"The receiver rejected the request.");
      if(!ready.Task.IsCompletedSuccessfully)throw new IOException(detail);
      Status?.Invoke(detail);
     }
     continue;
    }
    int count=zstd.Unwrap(frame.AsSpan(0,length),pcm);
    if(Decode(pcm.AsSpan(0,count)))lastAudio=Environment.TickCount64;
   }
  }catch(Exception ex){Fail(ex);}
 }
 bool Decode(ReadOnlySpan<byte> bytes){
  if(!converter.TryDecode(bytes,probe,out var data,out var power,out var noise,out int version))return false;
  if(probe||data.Length>0)ready.TrySetResult();
  if(!probe && data.Length>0)Audio?.Invoke(data);
  if(double.IsFinite(power)&&double.IsFinite(noise)&&power>-998&&noise>-998){
   int width=Volatile.Read(ref currentWidth);
   var snr=power-noise-(version==2?10*Math.Log10(Math.Max(1,width)):0);
   if(double.IsFinite(snr)&&snr is >=-80 and <=100)Snr?.Invoke(snr);
  }
  return probe||data.Length>0; // Zero-valued samples are still valid audio.
 }
 void Fail(Exception ex){
  if(stop.IsCancellationRequested||Interlocked.Exchange(ref terminal,1)!=0)return;
  var error=ex is OperationCanceledException?"Timed out waiting for audio.":SafeText(ex.Message,"Receiver connection ended.");
  bool wasConnected=ready.Task.IsCompletedSuccessfully;
  ready.TrySetException(new IOException(error,ex));
  Shutdown();
  if(wasConnected&&Volatile.Read(ref disposed)==0)Disconnected?.Invoke("UberSDR: "+error);
 }
 void Shutdown(){
  stop.Cancel();
  tunes.Writer.TryComplete();
  socket.Abort();
 }
 public async ValueTask DisposeAsync(){
  if(Interlocked.Exchange(ref disposed,1)!=0)return;
  Shutdown();
  if(receiving is not null)await receiving.ConfigureAwait(false);
  if(sending is not null)await sending.ConfigureAwait(false);
  socket.Dispose();
  stop.Dispose();
 }
}

// Decodes full/minimal PCM frames into the application's stable little-endian mono format.
// All offsets are wire-defined; the implementation shares no upstream source code.
sealed class UberSdrPcm {
 public const int OutputRate=12000;
 int rate,channels,phase,total,count,packetVersion;
 internal bool TryDecode(ReadOnlySpan<byte> b,bool metadataOnly,out byte[] audio,out double power,out double noise,out int version){
  audio=Array.Empty<byte>();power=noise=double.NaN;version=0;
  if(b.Length<13)return false;
  // The wire writes the numeric magic little-endian ("CP" or "MP").
  // Header numbers are little-endian; only the PCM samples are big-endian.
  ushort magic=BinaryPrimitives.ReadUInt16LittleEndian(b);
  int header;
  if(magic==0x5043){
   byte v=b[2];
   if(v is not (1 or 2 or 3)||b[3] is not (0 or 2))return false;
   header=v==1?29:37;
   if(b.Length<header)return false;
   uint r=BinaryPrimitives.ReadUInt32LittleEndian(b[20..24]);
   int ch=b[24];
   if(r is <8000 or >192000||ch is not (1 or 2))return false;
   if(rate!=r||channels!=ch){phase=total=count=0;rate=(int)r;channels=ch;}
   packetVersion=v;
   if(v>=2){power=BinaryPrimitives.ReadSingleLittleEndian(b[25..29]);noise=BinaryPrimitives.ReadSingleLittleEndian(b[29..33]);}
  }else if(magic==0x504D&&rate>0&&b[2]==packetVersion){
   header=13;
  }else return false;
  version=packetVersion;
  var samples=b[header..];
  int stride=channels*2;
  if(samples.Length==0||samples.Length%stride!=0)return false;
  if(metadataOnly)return true;
  int frames=samples.Length/stride;
  audio=new byte[((frames*OutputRate+phase)/rate)*2];
  int index=0;
  for(int i=0;i<samples.Length;i+=stride){
   int s=BinaryPrimitives.ReadInt16BigEndian(samples[i..]);
   if(channels==2)s=(s+BinaryPrimitives.ReadInt16BigEndian(samples[(i+2)..]))/2;
   total+=s;count++;phase+=OutputRate;
   while(phase>=rate){
    BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(index),count==0?(short)s:(short)(total/count));
    index+=2;phase-=rate;total=count=0;
   }
  }
  return true;
 }
}
