partial class ConsoleWindow {
 static readonly ReceiverEntry MyShack =new("My Shack · SDRconnect","ws://127.0.0.1:5454","SDRconnect","Local computer");
 readonly Button clearest=ButtonFor("Find clearest");
 bool loadingPreview,probingClear;
 string publicRefreshSummary="";
 Broadcast? lastComparisonStation;
 string? comparisonNote;
 void ComparisonNote(Broadcast station,string note){lastComparisonStation=station;comparisonNote=note;SetOnAirEvidence(note);}
 readonly List<ReceiverEntry> additionalDirectory=new();
 async Task DownloadPreviewDirectory(bool switchScope=true){
  if(loadingPreview)return;
  loadingPreview=true;
  try{
   using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
   async Task<(string Kind,ReceiverEntry[]? Rows)> Get(string kind,Func<CancellationToken,Task<ReceiverEntry[]>> fetch){
    try{return(kind,await fetch(deadline.Token));}
    catch(Exception ex) when(ex is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException or FormatException){return(kind,null);}
   }
   var results=await Task.WhenAll(Get("UberSDR",UberSdrDirectory.FetchAsync),Get("FM-DX",FmDxDirectory.FetchAsync));
   if(closing||IsDisposed)return;
   foreach(var result in results){
    if(result.Rows is null)continue;
    additionalDirectory.RemoveAll(r=>r.Protocol==result.Kind);
    additionalDirectory.AddRange(result.Rows);
   }
   publicRefreshSummary=string.Join(" · ",results.Select(x=>x.Rows is null?$"{x.Kind} unavailable":$"{x.Rows.Length} {x.Kind}"));
   if(switchScope)rxScope.SelectedItem="All";
  }finally{
   loadingPreview=false;
   if(!closing&&!IsDisposed)RenderReceivers();
  }
 }
 async Task FindClearestAsync(){
  var station=SelectedBroadcast;
  if(probingClear||station is null||busy||closing||capture is not null)return;
  var before=radio;var beforeRoute=selectedRoute;double beforeTune=tuned;
  probingClear=true;clearest.Enabled=false;comparisonNote=null;
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(23));
  try{
   SetOnAirEvidence("Looking for available UberSDR receivers…");
   if(!additionalDirectory.Any(r=>r.Protocol=="UberSDR")){
    var available=await UberSdrDirectory.FetchAsync(deadline.Token);
    if(closing||IsDisposed||!ReferenceEquals(SelectedBroadcast,station))return;
    additionalDirectory.AddRange(available);
    RenderReceivers();
   }
   var reference=Suggest(station)?.Receiver;
   var choices=additionalDirectory.Where(r=>r.Protocol=="UberSDR")
    .OrderBy(r=>reference?.Lat is double lat&&reference.Lon is double lon&&r.Lat is double y&&r.Lon is double x?
      Discovery.Distance(lat,lon,y,x):r.Distance);
   string modulation=ReceiverSuggestions.Mode(station);
   SetOnAirEvidence("Comparing signal-to-noise on a few receivers…");
   var results=await UberSdrDirectory.ProbeAsync(choices,station.Khz*1000,modulation,modulation=="AM"?8000:2700,deadline.Token);
   if(closing||IsDisposed||!ReferenceEquals(SelectedBroadcast,station))return;
   var best=results.Where(x=>double.IsFinite(x.SnrDb)).OrderByDescending(x=>x.SnrDb).FirstOrDefault();
   if(best is null||best.SnrDb<3){
    ComparisonNote(station,"No clear signal in the sampled receivers. Audio unchanged.");return;
   }
   if(busy||capture is not null||before!=radio||beforeRoute!=selectedRoute||beforeTune!=tuned){ComparisonNote(station,"The listening desk changed during the check. Try again.");return;}
   await ListenScheduleRow(station,best.Receiver);
   if(!closing&&!IsDisposed&&Equals(SelectedBroadcast,station)&&radio?.IsConnected==true&&
    RxKey(CurrentReceiver()).Equals(RxKey(best.Receiver),StringComparison.OrdinalIgnoreCase))
   {
    onAirCompared=$"{best.SnrDb:0.0} dB SNR · best of {results.Length} sampled · station unverified";
    RefreshOnAirEvidence();
   }
  }
  catch(Exception ex) when(ex is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException or FormatException){
   if(!closing&&!IsDisposed&&Equals(SelectedBroadcast,station))ComparisonNote(station,"Live comparison unavailable. Try a receiver manually.");
  }finally{
   probingClear=false;
   if(!IsDisposed&&!closing)clearest.Enabled=SelectedBroadcast is not null;
  }
 }
}
