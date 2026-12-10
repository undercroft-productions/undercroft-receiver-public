partial class ConsoleWindow {
 readonly Label recommendationHint=new(), programmeHint=new(), onAirActionStatus=new();
 readonly Button hearHere=ButtonFor("Listen here");
 Task? onAirAction;
 readonly Button recommendedListen=ButtonFor("Try receiver");
 ReceiverEntry? offeredReceiver,shownOnAirDestination;
 Broadcast? onAirAttempt;
 ReceiverEntry? onAirAttemptReceiver;
 RadioSession? onAirEvidenceSession;
 string? onAirFailure,onAirCompared;
 bool onAirConnecting;
 int onAirSignalHits;
 long onAirAfter,onAirSampleAt,onAirSignalAt;
 double onAirSampleCenter,onAirSampleSpan;
 void RefreshQuickReceivers(){
  var starred=ReceiverSuggestions.Favorites(localReceivers.Concat(directory).Concat(recentReceivers),pinned);
  receiver.BeginUpdate();
  receiver.Items.Clear();
  receiver.Items.AddRange(starred.Cast<object>().ToArray());
  if(selectedRoute is not null&&!starred.Any(x=>RxKey(x).Equals(RxKey(selectedRoute),StringComparison.OrdinalIgnoreCase)))receiver.Items.Add(selectedRoute);
  receiver.Items.Add(ManualReceiver);
  receiver.SelectedIndex=selectedRoute is null?receiver.Items.Count-1:
   receiver.Items.Cast<object>().ToList().FindIndex(x=>x is ReceiverEntry e&&RxKey(e).Equals(RxKey(selectedRoute),StringComparison.OrdinalIgnoreCase));
  receiver.EndUpdate();
  details.SetToolTip(receiver,(selectedRoute is null?"":selectedRoute.Name+"\n")+"Star a receiver in the library to add it here.");
 }
 Broadcast? SelectedBroadcast=>scheduleList.SelectedIndex>=0&&scheduleList.SelectedIndex<visibleBroadcasts.Count?
  visibleBroadcasts[scheduleList.SelectedIndex]:null;
 ReceiverSuggestions.Suggestion? Suggest(Broadcast b)=>ReceiverSuggestions.For(b,localReceivers.Concat(directory),pinned,hfcc);
 ReceiverEntry OnAirDestination()=>radio?.IsConnected==true&&connectedReceiver is { } active?active:CurrentReceiver();
 static bool SameOnAirDestination(ReceiverEntry a,ReceiverEntry b)=>
  RxKey(a).Equals(RxKey(b),StringComparison.OrdinalIgnoreCase);
 ReceiverEntry? NextOnAirDestination(Broadcast b,ReceiverSuggestions.Suggestion? hint,ReceiverEntry here,ReceiverEntry? failed){
  bool Usable(ReceiverEntry? r)=>r is not null&&r.Protocol is ("KiwiSDR" or "OpenWebRX")&&
   ReceiverCapabilities.Accepts(r.Protocol,b.Khz)&&!SameOnAirDestination(r,here)&&
   (failed is null||!SameOnAirDestination(r,failed));
  if(hint?.Receiver is {} first&&Usable(first))return first;
  if(hint?.Alternate is {} second&&Usable(second))return second;
  return localReceivers.Concat(directory).Where(r=>Usable(r)).OrderBy(r=>r.Distance).FirstOrDefault();
 }
 void ShowRecommendation(){
  var b=SelectedBroadcast;
  var here=OnAirDestination();
  shownOnAirDestination=here;
  var pick=b is null?null:Suggest(b);
  var failed=b is not null&&Equals(b,onAirAttempt)&&onAirFailure is not null?onAirAttemptReceiver:null;
  offeredReceiver=b is null?null:NextOnAirDestination(b,pick,here,failed);
  hearHere.Enabled=b is not null;
  clearest.Enabled=b is not null&&!probingClear;
  recommendedListen.Visible=offeredReceiver is not null;
  recommendedListen.Enabled=offeredReceiver is not null;
  recommendedListen.Text=failed is null?"Switch receiver":"Try alternative";
  hearHere.AccessibleDescription=b is null?"Select a scheduled listing first.":"Listen using "+here.Name+".";
  details.SetToolTip(hearHere,hearHere.AccessibleDescription);
  var picked=offeredReceiver is { } offered&&pick is not null&&SameOnAirDestination(offered,pick.Receiver);
  string route=offeredReceiver is { } next?
   $"{(failed is null?(picked?"Suggested":"Other receiver"):"Alternative")}: {ShortReceiverName(next)}":
   loadingHfcc?"Looking up the transmitter…":"";
  if(offeredReceiver is not null){
   recommendedListen.AccessibleDescription="Switch to "+offeredReceiver.Name+" and try the listed frequency.";
   details.SetToolTip(recommendedListen,recommendedListen.AccessibleDescription);
  }
  string guide=b is not null&&Programme(b) is { } show
   ?(show.Title is { } title?$"Scheduled program: {title}":show.Detail):"";
  string timing=b is null?"":$"{ListingAt(b).Label} · {b.Hours} UTC";
  // Keep the programme caption bounded; a long title must not push out the route names.
  programmeHint.Text=b is null?"":string.Join(" · ",new[]{timing,guide}.Where(x=>x.Length>0));
  programmeHint.AccessibleDescription=programmeHint.Text;
  details.SetToolTip(programmeHint,programmeHint.Text);
  recommendationHint.Text=b is null?"Select a listing to see its airtime and receiver options.":
   string.Join("\n",new[]{"Listen here: "+ShortReceiverName(here),route}.Where(x=>x.Length>0));
  var full=string.Join("\n",new[]{recommendationHint.Text,programmeHint.Text,picked?pick!.Reason:"",
   "Listed airtimes and signal detection do not verify the program."}.Where(x=>x.Length>0));
  recommendationHint.AccessibleDescription=full;
  details.SetToolTip(recommendationHint,full);
  RefreshOnAirEvidence();
 }
 async Task ListenRecommended(){
  if(SelectedBroadcast is not { } b||offeredReceiver is not { } rx)return;
  // Use exactly the destination shown in the summary, not a second ranking on click.
  if(SameOnAirDestination(rx,OnAirDestination())){
   ShowRecommendation();return;
  }
  await ListenScheduleRow(b,rx);
 }
 void SetOnAirEvidence(string text){
  if(onAirActionStatus.Text==text)return;
  onAirActionStatus.Text=text;details.SetToolTip(onAirActionStatus,text);
 }
 void RefreshOnAirEvidence(){
  var b=SelectedBroadcast;
  if(b is not null&&scheduleList.Visible&&!busy&&
     (shownOnAirDestination is null||!SameOnAirDestination(shownOnAirDestination,OnAirDestination()))){
   ShowRecommendation();return;
  }
  if(probingClear&&!Equals(b,onAirAttempt))return;
  if(b is not null&&Equals(lastComparisonStation,b)&&comparisonNote is not null){SetOnAirEvidence(comparisonNote);return;}
  if(b is null){SetOnAirEvidence("");return;}
  if(!Equals(b,onAirAttempt)){
   SetOnAirEvidence("Reception unchecked · schedule only");return;
  }
  if(onAirConnecting){SetOnAirEvidence("Opening "+ShortReceiverName(onAirAttemptReceiver!));return;}
  if(onAirFailure is { } failure){SetOnAirEvidence(failure);return;}
  if(!MatchesOnAirDial(b)){SetOnAirEvidence("Reception unchecked · schedule only");return;}
  if(onAirCompared is not null){SetOnAirEvidence(onAirCompared);return;}
  var label=onAirSignalAt!=0&&Environment.TickCount64-onAirSignalAt<=3500?"Signal detected · station unverified":"Tuned · no signal confirmed";
  SetOnAirEvidence(label);
 }
 bool MatchesOnAirDial(Broadcast b)=>onAirEvidenceSession is {IsConnected:true} r&&ReferenceEquals(r,radio)&&
  !busy&&!scanning&&Math.Abs(b.Khz-tuned)<.001&&ReceiverSuggestions.Mode(b)==activeMode;
 void ResetOnAirSignal(){
  onAirSignalHits=0;onAirSampleAt=0;onAirSignalAt=0;onAirCompared=null;
  onAirAfter=Environment.TickCount64+1200;
 }
 void ObserveOnAirWaterfall(RadioSession client,byte[] bins){
  var b=SelectedBroadcast;
  if(b is null||!Equals(b,onAirAttempt)||!MatchesOnAirDial(b)||client!=onAirEvidenceSession||spectrum.AudioOnly)return;
  long now=Environment.TickCount64;
  if(now<onAirAfter||now-onAirSampleAt<250)return;
  if(now-onAirSampleAt>1100||spectrum.Center!=onAirSampleCenter||spectrum.Span!=onAirSampleSpan){onAirSignalHits=0;onAirSignalAt=0;}
  onAirSampleCenter=spectrum.Center;onAirSampleSpan=spectrum.Span;onAirSampleAt=now;
  if(HasOnAirContrast(bins,spectrum.Center,spectrum.Span,b.Khz*1000,activeMode)){
   if(++onAirSignalHits>=3){onAirSignalHits=3;onAirSignalAt=now;}
  }else onAirSignalHits=0;
 }
 static bool HasOnAirContrast(byte[] bins,double center,double span,double dial,string mode){
  if(bins.Length<64||!double.IsFinite(center)||!double.IsFinite(span)||span<=0)return false;
  double origin=center-span/2,bw=span/bins.Length;
  double lo=mode=="USB"?350:-650,hi=mode=="USB"?2600:650;
  double outerLo=mode=="USB"?-4400:-5600,outerHi=mode=="USB"?6100:5600;
  if(dial+outerLo<origin||dial+outerHi>origin+span)return false;
  var localNoise=new int[256];int n=0,peak=-1,signalBins=0;
  int start=Math.Max(0,(int)Math.Ceiling((dial+outerLo-origin)/bw));
  int end=Math.Min(bins.Length-1,(int)Math.Floor((dial+outerHi-origin)/bw));
  for(int j=start;j<=end;j++){
   double offset=origin+j*bw-dial;
   if(offset>=lo&&offset<=hi){peak=Math.Max(peak,bins[j]);signalBins++;}
   else if(offset<lo-2100||offset>hi+1800){localNoise[bins[j]]++;n++;}
  }
  if(n<10||signalBins<2)return false;
  for(int k=0,seen=0;k<localNoise.Length;k++)if((seen+=localNoise[k])>n/2)return peak-k>=12;
  return false;
 }
 void ObserveOnAirFault(RadioSession client,string reason){
  if(ReferenceEquals(client,onAirEvidenceSession)&&SelectedBroadcast is { } b&&Equals(b,onAirAttempt)&&
     Math.Abs(b.Khz-tuned)<.001&&ReceiverSuggestions.Mode(b)==activeMode){
   onAirFailure=ReceiverFailure(reason);ResetOnAirSignal();ShowRecommendation();
  }
 }
 static string ReceiverFailure(string reason){
  bool full=reason.Contains("receiver busy",StringComparison.OrdinalIgnoreCase)||
   reason.Contains("all public channels",StringComparison.OrdinalIgnoreCase)||
   reason.Contains("server is full",StringComparison.OrdinalIgnoreCase);
  return full?"Receiver busy or unavailable":"Receiver did not tune · "+reason;
 }
 public async Task VerifyOnAirClick(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_RX") is not { Length:>0 } fixture)return;
  var blank=Enumerable.Repeat((byte)75,1024).ToArray();
  var carrier=(byte[])blank.Clone();carrier[512]=100;
  if(HasOnAirContrast(blank,9395000,58000,9395000,"AM")||
     !HasOnAirContrast(carrier,9395000,58000,9395000,"AM")||
     HasOnAirContrast(carrier,9395000,58000,9470000,"AM")||
     !ReceiverFailure("Receiver busy: all public channels are in use.").StartsWith("Receiver busy"))
   throw new InvalidOperationException("On Air RF contrast or busy-state checks failed.");
  var wrmi=new Broadcast(9395,"0000-2400","","USA","WRMI","E","NAm");
  var utility=new Broadcast(8933,"0000-2400","","USA","New York Radio","E","NAO");
  var primary=new ReceiverEntry("Current receiver",fixture,"KiwiSDR","Test");
  var suggested=new ReceiverEntry("Suggested receiver","http://127.0.0.1:61001","KiwiSDR","Test");
  var alternative=new ReceiverEntry("Alternative receiver","http://127.0.0.1:61002","KiwiSDR","Test");
  var suggestion=new ReceiverSuggestions.Suggestion(suggested,"fixture",alternative);
  if(NextOnAirDestination(wrmi,suggestion,primary,null)!=suggested||
     NextOnAirDestination(wrmi,suggestion,suggested,null)!=alternative||
     NextOnAirDestination(wrmi,suggestion,primary,suggested)!=alternative)
   throw new InvalidOperationException("On Air duplicated the active or failed destination.");
  selectedRoute=new ReceiverEntry("Loopback test",fixture,"KiwiSDR","Test");
  schedules=new(){wrmi,utility};
  side.SelectedIndex=2;
  findStation.Text="9395";scheduleList.SelectedIndex=0;
  using var http=new HttpClient { Timeout=TimeSpan.FromSeconds(4) };
  async Task SetFixture(string mode){using var result=await http.PostAsync(fixture+"/fixture-fault/"+mode,null);result.EnsureSuccessStatusCode();}
  string noteBeforeBusy=logNote.Text;
  await SetFixture("busy");
  try{
   onAirAction=null;hearHere.PerformClick();
   await (onAirAction??throw new InvalidOperationException("Busy fixture click did not execute.")).WaitAsync(TimeSpan.FromSeconds(10));
   if(radio is not null||busy||!link.Enabled||logNote.Text!=noteBeforeBusy||!onAirActionStatus.Text.StartsWith("Receiver busy",StringComparison.Ordinal))
    throw new InvalidOperationException("On Air did not recover to a retryable busy state: "+onAirActionStatus.Text);
   if(offeredReceiver is { } retry&&(SameOnAirDestination(retry,selectedRoute!)||
      !recommendationHint.Text.Contains("Alternative: "+ShortReceiverName(retry),StringComparison.Ordinal)))
    throw new InvalidOperationException("On Air did not name a distinct recovery destination.");
  }finally{await SetFixture("none");}
  onAirAction=null;
  hearHere.PerformClick();
  if(onAirAction is null)throw new InvalidOperationException("On Air Listen here did not execute.");
  await onAirAction.WaitAsync(TimeSpan.FromSeconds(16));
  if(radio?.IsConnected!=true||tuned!=9395||activeMode!="AM"||!onAirActionStatus.Text.StartsWith("Tuned"))
   throw new InvalidOperationException("On Air did not open the fixture on 9395 AM: "+onAirActionStatus.Text);
  var sameRadio=radio;
  findStation.Text="8933";scheduleList.SelectedIndex=0;
  hearHere.PerformClick();
  await (onAirAction??throw new InvalidOperationException("Second On Air Listen here did not execute.")).WaitAsync(TimeSpan.FromSeconds(8));
  if(radio!=sameRadio||tuned!=8933||activeMode!="USB")
   throw new InvalidOperationException("On Air did not retune the active receiver to 8933 USB.");
  string got="";
  for(int i=0;i<15;i++){
   got=await http.GetStringAsync(fixture+"/fixture-commands");
   if(got.Split('\n').Any(l=>l.Contains("mod=am")&&l.Contains("freq=9395.000"))&&
      got.Split('\n').Any(l=>l.Contains("mod=usb")&&l.Contains("freq=8933.000")))break;
   await Task.Delay(100);
  }
  if(!got.Split('\n').Any(l=>l.Contains("mod=am")&&l.Contains("freq=9395.000"))||
     !got.Split('\n').Any(l=>l.Contains("mod=usb")&&l.Contains("freq=8933.000")))
   throw new InvalidOperationException("On Air click did not send the expected receiver commands.");
  side.SelectedIndex=1;memoryBank.SelectedIndex=0;memoryFind.Text="BWI Tower";memoryList.SelectedIndex=0;
  string priorNote=logNote.Text;TuneMemory();
  if(tuned!=8933||activeMode!="USB"||logNote.Text!=priorNote||!status.Text.Contains("OpenWebRX",StringComparison.Ordinal))
   throw new InvalidOperationException("Rejected VHF preset changed the tuned station or its logbook label.");
  memoryFind.Text="9395";memoryList.SelectedIndex=0;TuneMemory();
  if(tuned!=9395||activeMode!="AM"||!logNote.Text.Contains("WRMI",StringComparison.Ordinal))
   throw new InvalidOperationException("Presets did not tune or fill the logbook label after a rejected preset.");
  memoryFind.Clear();
  side.SelectedIndex=3;
  var originalEntries=entries;
  try{
   entries=new(){
    new(DateTimeOffset.UtcNow,9300,"AM","Fixture","Note only"),
    new(DateTimeOffset.UtcNow,9400,"AM","Fixture","Recording","missing-fixture.wav")};
   RenderLog();
   if(logPlayback.Enabled)throw new InvalidOperationException("Logbook action enabled without a selection.");
   logList.SelectedIndex=0;
   if(!logPlayback.Enabled||logPlayback.Text!="Tune to catch")throw new InvalidOperationException("Note action is mislabeled.");
   logPlayback.PerformClick();
   if(tuned!=9300)throw new InvalidOperationException("Logbook note did not retune.");
   logList.SelectedIndex=1;
   if(logPlayback.Text!="Play WAV")throw new InvalidOperationException("Recording action is mislabeled.");
   logPlayback.PerformClick();
   if(tuned!=9300)throw new InvalidOperationException("Logbook recording changed the dial.");
  }finally{entries=originalEntries;RenderLog();}
  await Disconnect();
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_LOG") is {Length:>0} log)
   File.WriteAllText(log,"PASS: On Air busy rejection and retry, AM/USB retune, and preset/logbook integrity verified.");
 }
 async Task ListenHere(){
  var b=SelectedBroadcast;
  if(b is null){onAirActionStatus.Text="Select a station first.";return;}
  var here=OnAirDestination();
  if(shownOnAirDestination is not null&&!SameOnAirDestination(shownOnAirDestination,here))ShowRecommendation();
  await ListenScheduleRow(b,here);
 }
 async Task ListenScheduleRow(Broadcast b,ReceiverEntry rx){
  if(busy||closing||onAirConnecting){SetOnAirEvidence("The receiver is changing. Try again when it is ready.");return;}
  if(capture is not null){SetOnAirEvidence("Stop recording before changing frequency.");return;}
  if(rx.Protocol=="WebSDR"){SetOnAirEvidence("Browser-only receiver. Pick a KiwiSDR or OpenWebRX to tune here.");return;}
  if(!ReceiverCapabilities.Accepts(rx.Protocol,b.Khz)){SetOnAirEvidence("This receiver does not cover the selected frequency.");return;}
  var mode=ReceiverSuggestions.Mode(b);
  comparisonNote=null;
  onAirAttempt=b;onAirAttemptReceiver=rx;onAirEvidenceSession=null;onAirFailure=null;
  onAirConnecting=true;ResetOnAirSignal();
  RefreshOnAirEvidence();
  try{
   await ListenAt(rx,new QuickDial(b.Khz,mode));
   if(IsDisposed||closing)return;
   if(radio is {IsConnected:true} connected&&Math.Abs(b.Khz-tuned)<.001&&mode==activeMode&&
      SameOnAirDestination(OnAirDestination(),rx)){
    logNote.Text=b.Name;
    onAirEvidenceSession=connected;
    ResetOnAirSignal();
   }else onAirFailure=ReceiverFailure(fault??status.Text);
  }finally{
   onAirConnecting=false;
   if(!IsDisposed&&!closing){ShowRecommendation();UpdateReceiverStrip();}
  }
 }
}
