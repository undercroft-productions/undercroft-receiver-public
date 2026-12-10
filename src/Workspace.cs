using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

partial class ConsoleWindow {
 readonly NavigationDeck side=new();
 readonly TextBox findRx=new(),findStation=new(),logNote=new();
 readonly ComboBox protocolFilter=new PanelCombo(),profile=new PanelCombo(),bandwidth=new PanelCombo();
 readonly CheckBox nearby=new(){Text="Nearest Baltimore",AutoSize=true,Checked=true};
 readonly ComboBox scheduleTimeFilter=new PanelCombo();
 readonly Dictionary<Broadcast,ListingTime> listingTimes=new();
 readonly Dictionary<(long,string),List<Broadcast>> currentFrequencies=new();
 readonly ListBox receiverList=new(),scheduleList=new(),logList=new();
 Label? logHeader;
 readonly Label lookupStatus=new(), scheduleStatus=new(),meter=new();
 readonly Button logPlayback=ButtonFor("Play WAV");
 readonly Button scanButton=ButtonFor("Scan favorites");
 readonly System.Windows.Forms.Timer scanClock=new(){Interval=350};
 List<ReceiverEntry> directory=new(Discovery.Local);
 List<ReceiverEntry> visibleReceivers=new();
 List<ReceiverEntry> localReceivers=new();
 List<Broadcast> schedules=new();
 List<Broadcast> visibleBroadcasts=new();
 List<LogEntry> entries=new();
 (string Id,string Name)[] rxProfiles=Array.Empty<(string,string)>();
 ReceiverEntry? selectedRoute;
 bool scanning,hold, profileBusy, loadingDirectory,loadingSchedules;
 int scanIndex;
 long tuneAt;
 double signal=-127;
 string Protocol=>selectedRoute?.Protocol??"KiwiSDR";
 string StationText=>selectedRoute?.Name??Address;
 static string Paths(string filename)=>Path.Combine(Data,filename);
 static List<T> ReadList<T>(string path){
  if(UiSmoke)return new();
  try {return File.Exists(path)?JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path))??new():new();}
  catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return new();}
 }
 static void SaveList<T>(string path,List<T> value){
  Directory.CreateDirectory(Data);File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value));File.Move(path+".tmp",path,true);
 }
 void InitWorkspace(){
  localReceivers=ReadList<ReceiverEntry>(Paths("receivers.json"));
  entries=ReadList<LogEntry>(Paths("logbook.json"));
  LoadFeedCache();
  CaptionControl(lookupStatus);CaptionControl(scheduleStatus);
  var memories=InitMemories();recentReceivers.AddRange(ReadList<ReceiverEntry>(Paths("recent-receivers.json")).Take(20));
  Style(findRx,100,"Search receivers");findRx.PlaceholderText="City, station, country…"; findRx.Dock=DockStyle.Fill;
  Style(findStation,100,"Search shortwave schedule");findStation.PlaceholderText="Station, program, language, kHz…";findStation.Dock=DockStyle.Fill;
  Style(protocolFilter,118,"Filter receiver types");protocolFilter.Items.AddRange(new object[]{"All types","KiwiSDR","OpenWebRX","WebSDR","UberSDR","SDRconnect","FM-DX"});protocolFilter.SelectedIndex=0;
  foreach(var list in new[]{receiverList,scheduleList,logList}){
   list.BackColor=PanelInk;list.ForeColor=Paper;list.Dock=DockStyle.Fill;list.BorderStyle=BorderStyle.FixedSingle;list.IntegralHeight=false;list.Font=new Font("Segoe UI",9);
   list.HorizontalScrollbar=true;
  }
  Style(rxScope,98,"Receiver list");rxScope.Items.AddRange(new object[]{"Starter","All","Favorites","Recent"});rxScope.SelectedItem=hasDirectory?"All":"Starter";rxScope.SelectedIndexChanged+=(_,_)=>RenderReceivers();
  var receiverButtons=SideRow(ButtonFor("Listen",async()=>await OpenSelected()),ButtonFor("Refresh",async()=>await Task.WhenAll(LoadDirectory(),DownloadPreviewDirectory())),ButtonFor("Add…",async()=>await AddReceiver()),ButtonFor("Map",async()=>await ShowMap()));
  var receiverFilters=SideRow(rxScope,protocolFilter);
  var rxPage=Page("Receivers",new[]{42,43,43,28,-1,46},findRx,receiverFilters,SideRow(nearby,ButtonFor("★ Favorite",PinReceiver)),lookupStatus,receiverList,receiverButtons);
  findRx.TextChanged+=(_,_)=>RenderReceivers();
  protocolFilter.SelectedIndexChanged+=(_,_)=>RenderReceivers();
  nearby.CheckedChanged+=(_,_)=>RenderReceivers();
  receiverList.DoubleClick+=async (_,_)=>await OpenSelected();
  receiverList.KeyDown+=async(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;await OpenSelected();}};
  Style(onAirFilter,164,"Scheduled broadcast filter");
  onAirFilter.Items.AddRange(new object[]{"All listings","N. America AM","English","Spanish","Aviation USB","Broadcasts"});onAirFilter.SelectedIndex=1;
  onAirFilter.SelectedIndexChanged+=(_,_)=>RenderSchedule();
  Style(scheduleTimeFilter,142,"Filter by published airtime");
  scheduleTimeFilter.Items.AddRange(new object[]{"Scheduled now","Next 24 hours","All times"});
  scheduleTimeFilter.SelectedIndex=0;
  var stationFilters=SideRow(scheduleTimeFilter,onAirFilter);
  CaptionControl(recommendationHint);CaptionControl(programmeHint);CaptionControl(onAirActionStatus);
  recommendedListen.Click+=(_,_)=>onAirAction=ListenRecommended();
  hearHere.Click+=(_,_)=>onAirAction=ListenHere();
  var stationButtons=SideRow(hearHere,recommendedListen);
  clearest.Click+=async(_,_)=>await FindClearestAsync();
  var scheduleTools=SideRow(ButtonFor("Update",async()=>await Task.WhenAll(LoadSchedule(),LoadHfcc(),LoadWrmiPrograms(),LoadWbcqPrograms())),ButtonFor("Import",ImportSchedule),clearest);
  var schedulePage=Page("On Air",new[]{42,43,43,28,-1,28,46,31,46},findStation,stationFilters,scheduleTools,scheduleStatus,scheduleList,programmeHint,recommendationHint,onAirActionStatus,stationButtons);
  scheduleList.SelectedIndexChanged+=(_,_)=>ShowRecommendation();
  findStation.TextChanged+=(_,_)=>RenderSchedule();
  scheduleTimeFilter.SelectedIndexChanged+=(_,_)=>RenderSchedule();
  scheduleList.DoubleClick+=(_,_)=>onAirAction=ListenHere();
  scheduleList.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;onAirAction=ListenHere();}};
  Style(logNote,100,"Logbook note");logNote.PlaceholderText="What did you hear?";logNote.Dock=DockStyle.Fill;
  logPlayback.Click+=(_,_)=>PlayLogged();
  var logButtons=SideRow(ButtonFor("Log catch",SaveCatch),logPlayback,ButtonFor("Export",ExportLog));
  logHeader=SectionHeading("LOCAL LOG  /  UTC");
  var logPage=Page("Logbook",new[]{42,28,-1,46},logNote,logHeader,logList,logButtons);
  logList.SelectedIndexChanged+=(_,_)=>UpdateLogAction();
  logList.DoubleClick+=(_,_)=>PlayLogged();
  logList.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;PlayLogged();}};
  logNote.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;SaveCatch();dial.Focus();}};
  side.AddPages(rxPage,memories,schedulePage,logPage);
  schedulePage.VisibleChanged+=(_,_)=>{if(schedulePage.Visible)RenderSchedule();};
  memories.VisibleChanged+=(_,_)=>{if(memories.Visible)RefreshPresetSchedule(DateTimeOffset.UtcNow);};
  scanButton.Click+=(_,_)=>StartOrStopScan();
  scanClock.Tick+=(_,_)=>ScanTick();
  Style(profile,190,"OpenWebRX receiver profile");profile.Visible=false;
  profile.SelectionChangeCommitted+=(_,_)=>{if(!profileBusy&&capture is null&&profile.SelectedIndex>=0&&profile.SelectedIndex<rxProfiles.Length){StopScan();radio?.SelectProfile(rxProfiles[profile.SelectedIndex].Id);}};
  Style(bandwidth,128,"Filter bandwidth");bandwidth.Items.AddRange(new object[]{"Auto BW","Narrow BW","Wide BW"});bandwidth.SelectedIndex=0;
  bandwidth.SelectedIndexChanged+=(_,_)=>{radio?.SetBandwidth(Bandwidth);UpdatePassband();};
  meter.Font=new Font("Consolas",10);meter.ForeColor=Brass;meter.Text="RX  — dBm";meter.AutoSize=true;meter.Margin=new Padding(5,9,0,0);
  DesignLists();RenderReceivers();RenderSchedule();RenderLog();
 }
 static void CaptionControl(Label v){
  v.Dock=DockStyle.Fill;v.AutoSize=false;v.UseMnemonic=false;v.AutoEllipsis=true;v.ForeColor=Dim;v.Font=SmallUi;
  v.TextAlign=ContentAlignment.MiddleLeft;v.Margin=Padding.Empty;
 }
 static FlowLayoutPanel SideRow(params Control[] controls){
  var r=Row(); foreach(var c in controls){if(c is Button b){b.Padding=new Padding(8,0,8,0);b.Font=SmallUi;b.MinimumSize=new Size(0,34);}r.Controls.Add(c);}return r;
 }
 readonly List<Action> fitLibraryPages=new();
 Label SectionHeading(string text){
  var v=new Label{Text=text};CaptionControl(v);v.ForeColor=Brass;v.Font=HeaderCaps;return v;
 }
 Panel Page(string name,int[] rows,params Control[] elements){
  var p=new Panel{Text=name,AccessibleName=name,Dock=DockStyle.Fill,BackColor=PanelInk,ForeColor=Paper};
  var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows.Length,BackColor=PanelInk};
  table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  bool sizing=false;
  for(int i=0;i<rows.Length;i++){
   table.RowStyles.Add(rows[i]<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,rows[i]));
   if(elements[i] is TextBox){elements[i].Margin=new Padding(0,3,0,3);elements[i].Dock=DockStyle.Fill;}
   if(elements[i] is ListBox){elements[i].Margin=new Padding(0,1,0,7);}
   if(elements[i] is Label caption){
    caption.UseMnemonic=false;
    caption.TextAlign=(caption==recommendationHint||caption==memoryHint||caption==onAirActionStatus)?ContentAlignment.TopLeft:ContentAlignment.MiddleLeft;
    caption.AutoSize=false;caption.Margin=Padding.Empty;
    if(caption==recommendationHint||caption==memoryHint||caption==onAirActionStatus)caption.AutoEllipsis=false;
   }
   table.Controls.Add(elements[i],0,i);
  }
  void Refit(){
   if(sizing||!p.IsHandleCreated)return;
   sizing=true;table.SuspendLayout();
   try{
    var pad=new Padding(Px(13),Px(9),Px(13),Px(7));
    if(table.Padding!=pad)table.Padding=pad;
    for(int i=0;i<rows.Length;i++){
     if(rows[i]<0)continue;
     var c=elements[i];int h=Px(rows[i]);
     if(c is Label caption){
      bool wrap=caption==recommendationHint||caption==memoryHint||caption==onAirActionStatus;
      int width=Math.Max(1,table.ClientSize.Width-pad.Horizontal-Px(3));
      using var g=caption.CreateGraphics();
      var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|
       (wrap?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine);
      var measure=TextRenderer.MeasureText(g,caption.Text.Length==0?"Ag":caption.Text,caption.Font,new Size(width,1000),flags);
      h=Math.Max(h,Math.Min(Px(168),measure.Height+Px(6)));
     }
     if(table.RowStyles[i].Height!=h)table.RowStyles[i].Height=h;
    }
   }finally{table.ResumeLayout(true);sizing=false;}
  }
  fitLibraryPages.Add(Refit);
  foreach(var c in elements.OfType<Label>())c.TextChanged+=(_,_)=>Refit();
  p.HandleCreated+=(_,_)=>Refit();
  p.VisibleChanged+=(_,_)=>Refit();
  p.SizeChanged+=(_,_)=>Refit();
  p.DpiChangedAfterParent+=(_,_)=>Refit();
  p.Controls.Add(table);return p;
 }
 static bool Matches(string query,params string[] fields)=>query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(w=>fields.Any(f=>f.Contains(w,StringComparison.OrdinalIgnoreCase)));
 void RenderReceivers(){
  string filter=protocolFilter.SelectedItem?.ToString()??"All types";
  var scope=rxScope.SelectedItem?.ToString()??"Starter";
  var all=localReceivers.Concat(directory).Concat(additionalDirectory).Append(MyShack);
  var source=scope switch{"Favorites"=>all.Where(IsPinned),"Recent"=>recentReceivers,
   "Starter"=>localReceivers.Concat(Catalog.Featured).Append(MyShack),_=>all};
  var rows=source.DistinctBy(x=>x.Address.TrimEnd('/'),StringComparer.OrdinalIgnoreCase)
   .Where(v=>(filter=="All types"||filter==v.Protocol)&&Matches(findRx.Text,v.Name,v.Place,v.Address,v.Protocol));
  visibleReceivers=(scope=="Recent"?rows:nearby.Checked?rows.OrderBy(v=>v.Distance):rows.OrderBy(v=>v.Name)).Take(1500).ToList();
  receiverList.BeginUpdate();receiverList.Items.Clear();
  receiverList.Items.AddRange(visibleReceivers.Select(v=>(IsPinned(v)?"★ ":"")+v.Name+"   ·   "+v.Protocol+(nearby.Checked&&double.IsFinite(v.Distance)?$" · {v.Distance:0} mi":"")).Cast<object>().ToArray());receiverList.EndUpdate();
  lookupStatus.Text=DirectoryMeta(visibleReceivers.Count);
  details.SetToolTip(lookupStatus,publicRefreshSummary);RefreshQuickReceivers();ShowRecommendation();
 }
 async Task LoadDirectory(bool focusScope=true){
  if(loadingDirectory)return;loadingDirectory=true;directoryIssue=null;lookupStatus.Text=DirectoryMeta(visibleReceivers.Count);
  try{
   string html=await Discovery.Fetch(Discovery.DirectoryUrl);
   if(IsDisposed||closing)return;
   var expanded=Discovery.ParseDirectory(html);
   if(expanded.Count<=Discovery.Local.Length)throw new InvalidDataException("The directory returned no additional receivers.");
   directory=expanded;hasDirectory=true;
   rxStamp=new(RxKeyVersion,DateTimeOffset.UtcNow);
   if(focusScope||rxScope.SelectedItem?.ToString()=="Starter")rxScope.SelectedItem="All";
   try{SaveFeed("directory",html,rxStamp);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
  }catch(Exception ex){directoryIssue=ex.Message;}
  finally{loadingDirectory=false;if(!IsDisposed&&!closing)RenderReceivers();}
 }
 async Task OpenSelected(){
  if(receiverList.SelectedIndex<0){lookupStatus.Text="Select a receiver first.";return;}
  var entry=visibleReceivers[receiverList.SelectedIndex];
  await ListenAt(entry);
 }
 void OpenInBrowser(ReceiverEntry entry){
  if(!Discovery.Validate(entry.Address,out var url))return;
  try{Process.Start(new ProcessStartInfo(url.ToString()){UseShellExecute=true});PaintState("Classic WebSDR opened in your browser.");}
  catch(Exception ex){PaintState("Could not open browser: "+ex.Message);}
 }
 async Task ListenAt(ReceiverEntry entry, QuickDial? target=null){
  if(busy||closing)return;
  if(entry.Protocol=="WebSDR"){OpenInBrowser(entry);return;}
  if(capture is not null){PaintState("Stop recording before switching receivers.");return;}
  var current=CurrentReceiver();
  if(!RxKey(current).Equals(RxKey(entry),StringComparison.OrdinalIgnoreCase))previousReceiver=current;
  if(target is not null&&radio?.IsConnected==true&&SameOnAirDestination(connectedReceiver??current,entry)){ApplyDial(target);return;}
  StopScan();if(radio is not null)await Disconnect();
  if(closing||IsDisposed)return;
  selectedRoute=entry;custom.Text=entry.Address;RefreshQuickReceivers();
  if(target is null||!ApplyDial(target))NormalizeReceiverDial();
  Persist();await Toggle();
 }
 async Task AddReceiver(){
  using var f=new Form{Text="Add a receiver",ClientSize=new Size(440,198),BackColor=Ink,ForeColor=Paper,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
  var name=new TextBox{Text="My receiver"};Style(name,395,"Receiver name");name.Location=new Point(16,35);
  var address=new TextBox{PlaceholderText="http://192.168.1.20:8073"};Style(address,395,"Receiver address");address.Location=new Point(16,88);
  var kind=new PanelCombo();Style(kind,130,"Receiver protocol");kind.Items.AddRange(new object[]{"KiwiSDR","OpenWebRX","WebSDR","UberSDR","SDRconnect","FM-DX"});kind.SelectedIndex=0;kind.Location=new Point(16,141);
  var ok=ButtonFor("Save receiver");ok.Location=new Point(278,135);
  var msg=new Label{Text="Name",Location=new Point(16,10),AutoSize=true};
  var addrMsg=new Label{Text="Public URL or local network address",Location=new Point(16,63),AutoSize=true};
  kind.SelectedIndexChanged+=(_,_)=>{
   bool shack=Equals(kind.SelectedItem,"SDRconnect");
   address.PlaceholderText=shack?"ws://127.0.0.1:5454":"https://receiver.example";
   addrMsg.Text=shack?"SDRconnect WebSocket API address (default port 5454)":"Public URL or local network address";
  };
  f.Controls.AddRange(new Control[]{name,address,kind,ok,msg,addrMsg});f.AcceptButton=ok;
  ReceiverEntry? entry=null;
  ok.Click+=(_,_)=>{if(!ReceiverCapabilities.TryAddress(kind.SelectedItem!.ToString()!,address.Text.Trim(),out var uri)){addrMsg.Text="Enter a valid receiver address.";return;}
   entry=new(name.Text.Trim().Length>0?name.Text.Trim():uri.Authority,uri.ToString(),kind.SelectedItem!.ToString()!,"Saved receiver");
   f.DialogResult=DialogResult.OK;};
  if(f.ShowDialog(this)!=DialogResult.OK||entry is null)return;
  localReceivers.RemoveAll(x=>x.Address.Equals(entry.Address,StringComparison.OrdinalIgnoreCase));localReceivers.Insert(0,entry);
  try{SaveList(Paths("receivers.json"),localReceivers);}catch(Exception ex){lookupStatus.Text="Could not save: "+ex.Message;return;}
  findRx.Text=entry.Name;RenderReceivers();
  if(receiverList.Items.Count>0)receiverList.SelectedIndex=0;
  await Task.CompletedTask;
 }
 async Task LoadSchedule(){
  if(loadingSchedules)return;loadingSchedules=true;scheduleIssue=null;scheduleStatus.Text=ScheduleMeta(visibleBroadcasts.Count);
  var season=Discovery.Season(DateTime.UtcNow);
  try{
   var data=await Discovery.Fetch($"http://www.eibispace.de/dx/sked-{season}.csv",latin1:true);
   if(!IsDisposed&&!closing)SetSchedule(data,season);
  }catch(Exception ex){scheduleIssue=ex.Message;}
  finally{loadingSchedules=false;if(!IsDisposed&&!closing)RenderSchedule();}
 }
 void ImportSchedule(){
  using var f=new OpenFileDialog{Filter="EiBi schedule (*.csv)|*.csv",CheckFileExists=true};
  if(f.ShowDialog(this)!=DialogResult.OK)return;
  try{if(new FileInfo(f.FileName).Length>3_000_000)throw new IOException("File is too large.");SetSchedule(File.ReadAllText(f.FileName,Encoding.Latin1),"Imported");}
  catch(Exception ex){scheduleIssue=ex.Message;scheduleStatus.Text="Could not import schedule: "+ex.Message;}
 }
 void SetSchedule(string data,string key){
  var parsed=Discovery.ParseSchedule(data);if(parsed.Count<1)throw new InvalidDataException("No EiBi schedule entries recognized.");
  schedules=parsed;scheduleIssue=null;scheduleStamp=new(key,DateTimeOffset.UtcNow);
  try{SaveFeed("schedule",data,scheduleStamp);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
  if(!IsDisposed&&!closing)RenderSchedule();
 }
 static (long,string) ScheduleDialKey(double khz,string mode)=>((long)Math.Round(khz*1000),mode.ToUpperInvariant());
 ListingTime ListingAt(Broadcast row)=>listingTimes.TryGetValue(row,out var time)?time:SchedulePresentation.At(row,DateTimeOffset.UtcNow);
 void RefreshPresetSchedule(DateTimeOffset now){
  currentFrequencies.Clear();
  foreach(var row in schedules){
   if(!row.IsOn(now))continue;
   var key=ScheduleDialKey(row.Khz,ReceiverSuggestions.Mode(row));
   if(!currentFrequencies.TryGetValue(key,out var hits))currentFrequencies[key]=hits=new();
   hits.Add(row);
  }
  memoryList.Invalidate();
  ShowMemory();
 }
 List<Broadcast>? ListingsAt(Memory preset)=>currentFrequencies.GetValueOrDefault(ScheduleDialKey(preset.Khz,preset.Mode));
 string PresetSchedule(Memory preset){
  if(ListingsAt(preset) is not {Count:>0}||scheduleStamp is null)return "Preset · schedule not verified";
  var now=DateTimeOffset.UtcNow;
  return FeedState.Fresh(scheduleStamp,Discovery.Season(now.UtcDateTime),TimeSpan.FromHours(36),now)&&scheduleIssue is null?
   "Schedule match · signal unchecked":"Cached schedule · signal unchecked";
 }
 void RenderSchedule(){
  var now=DateTimeOffset.UtcNow;
  var previous=scheduleList.SelectedIndex>=0&&scheduleList.SelectedIndex<visibleBroadcasts.Count?visibleBroadcasts[scheduleList.SelectedIndex]:null;
  var search=findStation.Text.Trim();
  var numeric=SchedulePresentation.TryFrequency(search,out var khz);
  var want=scheduleTimeFilter.SelectedIndex switch{0=>ListingState.ScheduledNow,1=>ListingState.Upcoming,_=>(ListingState?)null};
  listingTimes.Clear();
  var unique=schedules.Where(x=>(search.Length>0||MatchStationFilter(x))&&
   (numeric?Math.Abs(x.Khz-khz)<0.001:Matches(search,x.Name,x.Country,x.Language,x.Target,Format(x.Khz))||
    (search.Length>0&&Programme(x)?.Title is { } title&&Matches(search,title,x.Name,Format(x.Khz)))))
   .DistinctBy(x=>(x.Khz,x.Name,x.Language,x.Hours,x.Days,x.Target,x.SiteCode,x.From,x.Until))
   .Select(x=>(Row:x,Time:SchedulePresentation.At(x,now))).Where(x=>want is null||x.Time.State==want)
   .OrderBy(x=>x.Time.State).ThenBy(x=>x.Time.Begins).ThenBy(x=>StationRank(x.Row)).ThenBy(x=>x.Row.Khz).Take(1601).ToArray();
  visibleBroadcasts=unique.Take(1600).Select(x=>x.Row).ToList();
  foreach(var item in unique.Take(1600))listingTimes[item.Row]=item.Time;
  scheduleList.BeginUpdate();scheduleList.Items.Clear();
  scheduleList.Items.AddRange(visibleBroadcasts.Select(x=>$"{ListingAt(x).Label}: {Format(x.Khz)} kHz {ReceiverSuggestions.Mode(x)} · {x.Name}").Cast<object>().ToArray());
  if(previous is not null)scheduleList.SelectedIndex=visibleBroadcasts.IndexOf(previous);
  scheduleList.EndUpdate();
  scheduleStatus.Text=visibleBroadcasts.Count==0&&schedules.Count>0?"No matches · change time, category, or search":
   ScheduleMeta(visibleBroadcasts.Count)+(unique.Length>visibleBroadcasts.Count?" · narrow the search":"");
  details.SetToolTip(scheduleStatus,ScheduleMeta(visibleBroadcasts.Count)+"\nUTC listings are schedule evidence only, not live signal detection.");
  RefreshPresetSchedule(now);
  ShowRecommendation();
 }
 void TuneBroadcast(){
  if(scheduleList.SelectedIndex<0)return;
  var chosen=visibleBroadcasts[scheduleList.SelectedIndex];
  if(capture is not null||busy)return;
  if(ApplyDial(new(chosen.Khz,ReceiverSuggestions.Mode(chosen))))logNote.Text=chosen.Name;
 }
 void SaveCatch()=>LogCatch(null,logNote.Text.Trim());
 void LogCatch(string? file,string note){
  entries.Insert(0,new(DateTimeOffset.UtcNow,tuned,activeMode,StationText,note,file));
  if(entries.Count>2000)entries.RemoveRange(2000,entries.Count-2000);
  try{SaveList(Paths("logbook.json"),entries);RenderLog();logNote.Clear();PaintState(file is null?"Catch logged.":"Saved "+Path.GetFileName(file)+" and added it to the logbook.");}
  catch(Exception ex){PaintState("Logbook could not save: "+ex.Message);}
 }
 void RenderLog(){
  logList.Items.Clear();
  logList.Items.AddRange(entries.Select(x=>$"{x.Utc:MM-dd HH:mm}Z · {Format(x.Khz)} {x.Mode} · {(x.Wav is null?"":"WAV · ")}{x.Note}").Cast<object>().ToArray());
  UpdateLogAction();
 }
 LogEntry? SelectedLogEntry=>logList.SelectedIndex>=0&&logList.SelectedIndex<entries.Count?entries[logList.SelectedIndex]:null;
 void UpdateLogAction(){
  var chosen=SelectedLogEntry;
  logPlayback.Enabled=chosen is not null;
  logPlayback.Text=chosen is { Wav:null }?"Tune to catch":"Play WAV";
  var hint=chosen is null?"Select a logbook entry first.":chosen.Wav is null?
   $"Recall {Format(chosen.Khz)} kHz {chosen.Mode} on the current receiver.":"Open this recording without changing the dial.";
  logPlayback.AccessibleDescription=hint;
  details.SetToolTip(logPlayback,hint);
 }
 void PlayLogged(){
  if(SelectedLogEntry is not { } entry)return;var file=entry.Wav;
  if(file is null){ApplyDial(new(entry.Khz,entry.Mode));return;}
  try{
   if(!Path.IsPathFullyQualified(file))throw new IOException("Only WAV files in Airchecks can be opened.");
   var full=Path.GetFullPath(file);
   if(!string.Equals(Path.GetDirectoryName(full),Path.GetFullPath(Tapes),StringComparison.OrdinalIgnoreCase)
      ||!string.Equals(Path.GetExtension(full),".wav",StringComparison.OrdinalIgnoreCase))
    throw new IOException("Only WAV files in Airchecks can be opened.");
   if(!File.Exists(full)){PaintState("WAV is no longer at its recorded path.");return;}
   if((File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked WAV files cannot be opened from the logbook.");
   Process.Start(new ProcessStartInfo(full){UseShellExecute=true});
  }catch(Exception ex){PaintState("Could not open WAV: "+ex.Message);}
 }
 static string Cell(string s){if(s.Length>0&&"=+-@\t\r".Contains(s[0]))s="'"+s;return '"'+s.Replace("\"","\u0022\u0022")+'"';}
 void ExportLog(){
  using var dialog=new SaveFileDialog{Filter="CSV (*.csv)|*.csv",FileName="Undercroft-listening-log.csv",OverwritePrompt=true};
  if(dialog.ShowDialog(this)!=DialogResult.OK)return;
  try{
   using var writer=new StreamWriter(dialog.FileName,false,new UTF8Encoding(true));writer.WriteLine("UTC,kHz,Mode,Receiver,Note,WAV");
   foreach(var x in entries)writer.WriteLine(string.Join(",",new[]{x.Utc.ToString("O"),Format(x.Khz),x.Mode,x.Receiver,x.Note,x.Wav??""}.Select(Cell)));
   PaintState("Logbook exported.");
  }catch(Exception ex){PaintState("Could not export logbook: "+ex.Message);}
 }
 void StartOrStopScan(){
  if(scanning){StopScan();PaintState("Favorite scan stopped.");return;}
  StartScan(presets);
 }
 void StopScan(){if(!scanning)return;scanning=false;hold=false;scanClock.Stop();scanList=Array.Empty<Preset>();scanButton.Text="Scan favorites";}
 void ScanNext(){
  if(scanList.Length<2){StopScan();return;}
  var p=scanList[scanIndex];scanIndex=(scanIndex+1)%scanList.Length;signal=-127;hold=false;mode.SelectedItem=p.Mode;Tune(p.Khz,true,fromScan:true);
  tuneAt=Environment.TickCount64;PaintState($"{(radio?.IsWeb==true?"Timed scan":"Scanning")} · {p.Name} · {Format(p.Khz)} kHz");
 }
 void ScanTick(){
  if(!scanning)return;
  if(radio?.IsConnected!=true||capture is not null){StopScan();return;}
  long elapsed=Environment.TickCount64-tuneAt;
  if(radio.IsWeb){if(elapsed>=3200)ScanNext();return;}
  if(!hold&&elapsed>=1400&&elapsed<2400&&signal>=scanThreshold){
   hold=true;PaintState($"Signal above {scanThreshold:0} dBm · listening for 8 seconds");
  }
  if(elapsed>=(hold?8000:2400))ScanNext();
 }
}
