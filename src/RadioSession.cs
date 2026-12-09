using KiwiDX;
using NAudio.Wave;

sealed class RadioSession : IAsyncDisposable {
 readonly KiwiClient? kiwi;
 readonly OpenWebRxClient? web;
 readonly IPreviewReceiverClient? preview;
 double wantedFrequency;
 string wantedMode="AM";
 int wantedBandwidth;
 WaveFormat audioFormat=WebAudioFormat;
 public double PreviewSpan=>(preview as SdrConnectClient)?.SampleRate??0;
 public bool IsPreview=>preview is not null;
 public int SampleRate=>audioFormat.SampleRate;
 public event Action<string>? ReceiverInfo;
 readonly object sync=new();
 static readonly WaveFormat WebAudioFormat=new(12000,16,1);
 readonly bool playbackEnabled;
 int disposeStarted;
 WaveOutEvent? audio;
 BufferedWaveProvider? buffer;
 WaveFileWriter? writer;
 string? recording;
 public bool IsWeb=>web is not null;
 public string ActiveProfileId=>web?.ProfileId??"";
 public bool IsConnected=>kiwi?.IsConnected??web?.IsConnected??preview?.IsConnected??false;
 public bool IsRecording { get { lock(sync)return kiwi?.IsRecording??writer is not null; } }
 public double ProfileCenter=>web?.Center??0;
 public double ProfileSpan=>web?.SampleRate??0;
 public double Frequency=>web?.Frequency??0;
 public event EventHandler<byte[]>? WaterfallLine;
 public event EventHandler<string>? StatusChanged,Error,WaterfallUnavailable;
 public event EventHandler<(int Percent,string Stage)>? ConnectionProgress;
 public event Action<(string Id,string Name)[]>? Profiles;
 public event Action<double,double,double>? Configuration;
 public event Action<double>? Level;
 public event Action<byte[]>? DemodulatedAudio;
 public RadioSession(bool useWeb,bool playbackEnabled=true):this(useWeb?"OpenWebRX":"KiwiSDR",playbackEnabled){}
 public RadioSession(string protocol,bool playbackEnabled=true){
  this.playbackEnabled=playbackEnabled;
  if(ReceiverCapabilities.IsPreview(protocol)){
   preview=protocol switch{
    "UberSDR"=>new UberSdrClient(),
    "SDRconnect"=>new SdrConnectClient(),
    _=>new FmDxClient()
   };
   preview.Level+=v=>Level?.Invoke(v);
   preview.Audio+=ReceivePcm;
   preview.Spectrum+=v=>WaterfallLine?.Invoke(this,v);
   preview.Status+=v=>ReceiverInfo?.Invoke(v);
   preview.Disconnected+=v=>{Error?.Invoke(this,v);NotifyDisconnected();};
  }else if(protocol!="OpenWebRX"){
   kiwi=new(playbackEnabled);
   kiwi.WaterfallLine+=(_,v)=>WaterfallLine?.Invoke(this,v);
   kiwi.StatusChanged+=(_,v)=>StatusChanged?.Invoke(this,v);
   kiwi.Error+=(_,v)=>Error?.Invoke(this,v);
   kiwi.WaterfallUnavailable+=(_,v)=>WaterfallUnavailable?.Invoke(this,v);
   kiwi.ConnectionProgress+=(_,v)=>ConnectionProgress?.Invoke(this,v);
   kiwi.Level+=v=>Level?.Invoke(v);
   kiwi.DemodulatedAudio+=v=>DemodulatedAudio?.Invoke(v);
  }else{
   web=new();
   web.Level+=v=>Level?.Invoke(v);
   web.Spectrum+=v=>WaterfallLine?.Invoke(this,v);
   web.Profiles+=v=>Profiles?.Invoke(v);
   web.Configuration+=(a,b,c)=>Configuration?.Invoke(a,b,c);
   web.Status+=v=>{
    Error?.Invoke(this,v);
    if(!web.IsConnected){
     NotifyDisconnected();
    }
   };
   web.Audio+=ReceivePcm;
  }
 }
 void ReceivePcm(byte[] v){lock(sync){buffer?.AddSamples(v,0,v.Length);writer?.Write(v,0,v.Length);}DemodulatedAudio?.Invoke(v);}
 void NotifyDisconnected(){
  try{lock(sync){try{FinalizeTape();}finally{audio?.Stop();}}}
  catch(Exception ex) when(ex is IOException or InvalidOperationException or NAudio.MmException){Error?.Invoke(this,"Receiver disconnected; cleanup reported: "+ex.Message);}
  finally{StatusChanged?.Invoke(this,"Disconnected");}
 }
 void InitAudio(){
  if(!playbackEnabled)return;
  lock(sync){
   buffer=new BufferedWaveProvider(audioFormat){DiscardOnBufferOverflow=true,BufferDuration=TimeSpan.FromSeconds(1)};
   audio=new WaveOutEvent();audio.Init(buffer);
  }
 }
 public async Task ConnectAsync(string address,double hz,string mode,int width,CancellationToken cancellationToken=default){
  cancellationToken.ThrowIfCancellationRequested();
  if(kiwi is not null){await kiwi.ConnectAsync(address,hz,mode,width,cancellationToken);return;}
  wantedFrequency=hz;wantedMode=mode;wantedBandwidth=width;
  if(preview is not null){
   await preview.ConnectAsync(address,hz,mode,width,cancellationToken);
   cancellationToken.ThrowIfCancellationRequested();
   audioFormat=new WaveFormat(preview.AudioSampleRate,16,1);
   InitAudio();return;
  }
  InitAudio();
  try{await web!.ConnectAsync(address,hz,mode.ToLowerInvariant(),width,cancellationToken);}
  catch(OperationCanceledException) when(!cancellationToken.IsCancellationRequested){throw new TimeoutException("OpenWebRX did not provide both audio and waterfall. Try another receiver or profile.");}
 }
 public void SetFrequency(double hz){if(kiwi is not null)kiwi.SetFrequency(hz);else if(preview is not null){wantedFrequency=hz;RetunePreview();}else web!.Tune(hz:hz);}
 public void SetMode(string v){if(kiwi is not null)kiwi.SetMode(v);else if(preview is not null){wantedMode=v;RetunePreview();}else web!.Tune(modulation:v.ToLowerInvariant());}
 public void SetBandwidth(int v){if(kiwi is not null)kiwi.SetBandwidth(v);else if(preview is not null){wantedBandwidth=v;RetunePreview();}else web!.Tune(bandwidth:v);}
 void RetunePreview()=>preview?.Tune(wantedFrequency,wantedMode,wantedBandwidth);
 public void SetWaterfallView(int zoom,double center,double span){if(kiwi is not null)kiwi.SetWaterfallView(zoom,center);else if(preview is not null)preview.SetView(center,span);else web!.SetView(center,span);}
 public void SelectProfile(string id)=>web?.SelectProfile(id);
 public void PlayAudio(){kiwi?.PlayAudio();lock(sync)audio?.Play();}
 public void SetVolume(float v){kiwi?.SetVolume(v);lock(sync){if(audio is not null)audio.Volume=v;}}
 public void StartRecording(string path){
  if(kiwi is not null){kiwi.StartRecording(path);return;}
  lock(sync){
   if(writer is not null)return;
   var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
   try{writer=new WaveFileWriter(stream,audioFormat);recording=path;}
   catch{stream.Dispose();throw;}
  }
 }
 string? FinalizeTape(){
  var path=recording;var tape=writer;writer=null;recording=null;
  tape?.Dispose();return path;
 }
 public string StopRecording(){if(kiwi is not null)return kiwi.StopRecording();lock(sync)return FinalizeTape()??throw new InvalidOperationException("No recording is active.");}
 public async ValueTask DisposeAsync(){
  if(Interlocked.Exchange(ref disposeStarted,1)!=0)return;
  if(kiwi is not null){await kiwi.DisposeAsync();return;}
  try{
   lock(sync){
    var output=audio;audio=null;buffer=null;
    try{FinalizeTape();}finally{output?.Dispose();}
   }
  }finally{if(web is not null)await web.DisposeAsync();else if(preview is not null)await preview.DisposeAsync();}
 }
}
