using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using KiwiDX;

internal static class Program {
 [STAThread] static int Main(string[] args) {
  CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
  bool check=args.Contains("--smoke-ui");
  try{
   Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
   ApplicationConfiguration.Initialize();
   using var window=new ConsoleWindow();
   using var timer=new System.Windows.Forms.Timer { Interval=750 };
   if(check){timer.Tick+=async(_,_)=>{timer.Stop();window.VerifyLayout();window.VerifyReceiverPreferences();await window.VerifyReceiverSwitch();await window.VerifyOnAirClick();await window.VerifyCloseTransitions();await window.VerifyListeningSetups();window.VerifySignalDesk();window.VerifyDeskSettings();window.Close();};window.Shown+=(_,_)=>timer.Start();}
   Application.Run(window);return 0;
  }catch(Exception ex){
   if(check){Console.Error.WriteLine(ex);if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_LOG") is {Length:>0} file)File.WriteAllText(file,ex.ToString());}
   else MessageBox.Show(ex.Message,"Undercroft Receiver couldn't start",MessageBoxButtons.OK,MessageBoxIcon.Error);
   return 1;
  }
 }
}

record Preferences(string Receiver,double Khz,string Mode,int Volume,List<Preset> Favorites,ReceiverEntry? Route=null,bool FavoritesSeeded=false);

sealed partial class ConsoleWindow : Form {
 internal static readonly Color Ink=Color.FromArgb(9,11,12), PanelInk=Color.FromArgb(16,20,23),
   Brass=Color.FromArgb(232,190,128), Paper=Color.FromArgb(232,240,239), Dim=Color.FromArgb(162,178,183),
   Rule=Color.FromArgb(65,77,83), Red=Color.FromArgb(248,152,119);
 static readonly string Data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Undercroft Receiver");
 static readonly string Tapes=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Undercroft Receiver","Airchecks");
 static readonly string PrefFile=Path.Combine(Data,"console.json");
 const string ManualReceiver="Enter receiver URL…";
 static readonly string[] Addresses={"http://sdr.hfunderground.com:8077","http://sdr.hfunderground.com:8075"};
 readonly TextBox dial=new(), custom=new();
 readonly ComboBox receiver=new PanelCombo(), mode=new PanelCombo(), favorites=new PanelCombo();
 readonly Button link=ButtonFor("Start receiver"), rec=ButtonFor("● Record WAV"), save=ButtonFor("+ Favorite"), remove=ButtonFor("Remove");
 readonly TrackBar volume=new(){Minimum=0,Maximum=100,Value=40,TickStyle=TickStyle.None,Width=100,Height=40};
 readonly Label status=new(), clock=new(), spanLabel=new();
 readonly ReceiverTicker receiverStatus=new();
 long tickerUpdated;
 readonly Spectrum spectrum=new();
 readonly System.Windows.Forms.Timer tick=new(){Interval=500};
 readonly List<Preset> presets;
 RadioSession? radio;
 Task? connectionAction;
 CancellationTokenSource? startCancellation;
 string? capture;
 bool busy, disconnecting, closing, allowClose, ready;
 double tuned;
 int zoom=9, lastVolume=42;
 string activeMode="AM";
 string? fault;
 ReceiverEntry? connectedReceiver;
 string? receiverStateReason;
 string? tickerReceiverNote;
 string? receiverStateOwner;
 string? tickerPriority,lastAnnouncedReceiverError;
 string lastValidAddress=Addresses[0];
 ReceiverEntry? lastValidRoute;
 bool invalidTuneNotice;

 public ConsoleWindow(){
  SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
  var p=Read(out bool rewritePreferences);
  presets=Catalog.FillFavorites(p.Favorites,p.FavoritesSeeded);
  using(var icon=typeof(ConsoleWindow).Assembly.GetManifestResourceStream("ReceiverIcon")){if(icon is not null){using var art=new Icon(icon);Icon=(Icon)art.Clone();}}
  var version=typeof(ConsoleWindow).Assembly.GetName().Version;
  Text=$"Undercroft Receiver {version?.ToString(version.Build>0?3:2) ?? "1.4"}"; BackColor=Ink; ForeColor=Paper;
  Font=new Font("Segoe UI",10.5f); MinimumSize=new Size(1130,685); Size=new Size(1500,900);
  StartPosition=FormStartPosition.CenterScreen; KeyPreview=true; AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  var go=ButtonFor("Tune");
  BuildInstrument(go);
  lastValidAddress=p.Receiver;lastValidRoute=p.Route;
  selectedRoute=p.Route??Discovery.Local.FirstOrDefault(x=>RxKey(x).Equals(p.Receiver.TrimEnd('/'),StringComparison.OrdinalIgnoreCase));
  custom.Text=p.Receiver;custom.Visible=selectedRoute is null;RefreshQuickReceivers();
  mode.SelectedItem=p.Mode; if(mode.SelectedIndex<0) mode.SelectedIndex=0;
  activeMode=(string)mode.SelectedItem!;
  tuned=p.Khz;NormalizeReceiverDial(); dial.Text=Format(tuned); volume.Value=Math.Clamp(p.Volume,0,100);
  FavoritesRefresh(); Recenter(); PaintState("Ready.");
  link.Click+=(_,_)=>connectionAction=StartOrStopReceiver();
  receiver.SelectionChangeCommitted+=(_,_)=>{
   var before=CurrentReceiver();var choice=receiver.SelectedItem as ReceiverEntry;
   if(choice is not null&&!RxKey(before).Equals(RxKey(choice),StringComparison.OrdinalIgnoreCase))previousReceiver=before;
   selectedRoute=choice;
   ClearReceiverNotice();
   if(choice is not null)custom.Text=choice.Address;
   NormalizeReceiverDial();Recenter();
   PaintState(choice is null?"Enter a receiver URL.":"Selected "+choice.Name);
   Persist();
  };
  custom.TextChanged+=(_,_)=>{
   if(!ready||selectedRoute is not null||radio is not null||busy)return;
   ClearReceiverNotice();
   PaintState(ValidatedTarget() is null?"Enter a receiver address.":"Receiver address ready.");
  };
  custom.Leave+=(_,_)=>Persist();
  custom.KeyDown+=async (_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;if(radio is null)await Toggle();}};
  dial.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ReadDial();}};
  go.Click+=(_,_)=>ReadDial();
  mode.SelectedIndexChanged+=(_,_)=>{ResetOnAirSignal();var selected=ReceiverCapabilities.Mode(Protocol,(string)mode.SelectedItem!);if(!Equals(mode.SelectedItem,selected)){mode.SelectedItem=selected;return;}if(activeMode!=selected)CwSourceChanged("Receive mode changed");activeMode=selected;UpdateReceiverStrip();radio?.SetMode(activeMode);radio?.SetBandwidth(Bandwidth);UpdatePassband();if(!scanning)Persist();};
  favorites.SelectionChangeCommitted+=(_,_)=>{var i=favorites.SelectedIndex-1;if(i>=0){var preset=presets[i];ApplyDial(new(preset.Khz,preset.Mode));}};
  save.Click+=(_,_)=>AddFavorite();
  remove.Click+=(_,_)=>{var i=favorites.SelectedIndex-1;if(i<0)return;presets.RemoveAt(i);FavoritesRefresh();Persist();};
  rec.Click+=(_,_)=>Record();
  volume.ValueChanged+=(_,_)=>{radio?.SetVolume(volume.Value/100f);Persist();};
  spectrum.TuneRequested+=f=>Tune(Math.Round(f/100)/10,false);
  spectrum.MouseWheel+=(_,e)=>Nudge(Math.Sign(e.Delta));
  tick.Tick+=(_,_)=>{clock.Text=DateTime.UtcNow.ToString("HH:mm:ss 'UTC'");ScheduleTick();RefreshOnAirEvidence();if(Environment.TickCount64-tickerUpdated>=15_000)UpdateReceiverStrip();};
  tick.Start(); FormClosing+=CloseGracefully;
  KeyDown+=(_,e)=>{if(e.Control&&e.Shift&&e.KeyCode==Keys.L){e.SuppressKeyPress=true;ShowListeningSetups();}
   else if(e.Control&&e.KeyCode==Keys.L){dial.Focus();dial.SelectAll();e.SuppressKeyPress=true;}
   if(e.Control&&e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;if(link.Enabled)link.PerformClick();}
   if(e.Control&&e.KeyCode==Keys.B){SwapDial();e.SuppressKeyPress=true;}
   if(e.Control&&e.KeyCode==Keys.J){if(!busy){SelectDesk(DeskPage.Library);side.SelectedIndex=3;logNote.Focus();}e.SuppressKeyPress=true;}
   if(e.Control&&e.KeyCode==Keys.R){if(rec.Enabled)Record();e.SuppressKeyPress=true;}
   if(e.Control&&e.KeyCode==Keys.Oemcomma){e.SuppressKeyPress=true;ShowDeskSettings();}
   if(e.Control&&e.Shift&&e.KeyCode==Keys.C){e.SuppressKeyPress=true;CopyTuning();}};
  InitializeDesk();
  ready=true;
  if(!p.FavoritesSeeded||rewritePreferences)Persist();
  Shown+=(_,_)=>{FitInstrument();link.Focus();if(!UiSmoke)_ = StartFeeds();};
 }

 int Px(int value)=>(int)Math.Round(value*(layoutTestDpi??DeviceDpi)/96d);
 public void VerifyLayout(){
  void Within(Control c,string name){
   if(c.Parent is null||c.Left<0||c.Top<0||c.Bottom>c.Parent.ClientSize.Height+1||c.Right>c.Parent.ClientSize.Width+1)
    throw new InvalidOperationException($"Clipped {name}: {c.Bounds} in {c.Parent?.ClientSize}.");
  }
  void Inspect(){
   PerformLayout();
   VerifyInstrument(Within);
   if(dial.Height<MeasureUiText(dial,dial.Font))throw new InvalidOperationException($"Dial text does not fit: {dial.Height}px available, {MeasureUiText(dial,dial.Font)}px text at {DeviceDpi} DPI.");
   for(int i=0;i<4;i++)side.SelectedIndex=i;
   side.SelectedIndex=2;Within(clearest,"On Air Find clearest");
   side.SelectedIndex=0;
   if(side.ClientSize.Width<Px(324))throw new InvalidOperationException($"Library too narrow: {side.ClientSize.Width}.");
   foreach(var list in new[]{receiverList,memoryList,scheduleList,logList})
    if(list.ItemHeight<MeasureUiText(list,CardTitle)+MeasureUiText(list,CardMeta)+Px(7))
     throw new InvalidOperationException("Two-line library row does not fit.");
  }
  string original=dial.Text;
  dial.Text="1296500.125";
  Size=MinimumSize;Inspect();
  spectrum.VerifyBuffer();
  double before=tuned;
  var wheelTest=new KeyEventArgs(Keys.Right);
  tuningWheel.RaiseTestKey(wheelTest);
  if(!wheelTest.Handled||tuned<=before)throw new InvalidOperationException("The tuning wheel did not advance the dial.");
  Tune(before,true);
  bool was=custom.Visible, hadProfile=profile.Visible;
  var originalStatus=receiverStatus.Text;
  try{
   receiverStatus.Text="Active: Westminster · Sky Loop · sdr.hfunderground.com:8077";
   custom.Visible=false;profile.Visible=false;Inspect();VerifyScaledRowBudgets();
   custom.Visible=true;Inspect();VerifyScaledRowBudgets();
   custom.Visible=false;profile.Visible=true;Inspect();VerifyScaledRowBudgets();
  }finally{
   profile.Visible=hadProfile;custom.Visible=was;receiverStatus.Text=originalStatus;
  }
  dial.Text=original;
  Size=new Size(Px(1600),Px(900));Inspect();
  SaveUiPreview();
  WindowState=FormWindowState.Maximized;Inspect();
  VerifyScaledRowBudgets();
  VerifySidebarText(Within);
 }
 static Preferences Read(out bool rewritePreferences){
  rewritePreferences=false;
  if(UiSmoke)return new(Addresses[0],15770,"AM",42,new());
  try {if(File.Exists(PrefFile)&&JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PrefFile)) is {Receiver:not null,Mode:not null,Favorites:not null} p&&double.IsFinite(p.Khz)){
    var route=p.Route;
    if(route is not null&&(route.Protocol is not ("KiwiSDR" or "OpenWebRX" or "WebSDR")&&!ReceiverCapabilities.IsPreview(route.Protocol)
      ||!ReceiverCapabilities.TryAddress(route.Protocol,route.Address,out _)))route=null;
    var candidate=route?.Address??p.Receiver;
    if(ReceiverCapabilities.TryAddress(route?.Protocol??"KiwiSDR",candidate,out var address)){
     var normalized=route is null?null:route with{Address=address.AbsoluteUri};
     rewritePreferences=p.Receiver!=address.AbsoluteUri||p.Route!=normalized;
     return p with{Receiver=address.AbsoluteUri,Route=normalized};
    }
    rewritePreferences=true;
    return p with{Receiver=Addresses[0],Route=null};
   }}
  catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException){}
  return new(Addresses[0],15770,"AM",42,new());
 }
 Preferences CurrentPreferences(){
  if(ValidatedTarget() is { } current){
   lastValidAddress=current.Address;
   lastValidRoute=selectedRoute is null?null:current;
  }
  return new Preferences(lastValidAddress,tuned,activeMode,volume.Value,presets,lastValidRoute,true);
 }
 void Persist(){
  if(!ready||UiSmoke)return;
  try{Directory.CreateDirectory(Data);File.WriteAllText(PrefFile+".tmp",JsonSerializer.Serialize(CurrentPreferences()));File.Move(PrefFile+".tmp",PrefFile,true);}
  catch(Exception ex) when (ex is IOException or UnauthorizedAccessException){status.Text="Could not save console preferences.";}
 }
 static FlowLayoutPanel Row()=>new(){Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
 static Label Caption(string s)=>new(){Text=s,AutoSize=true,ForeColor=Dim,Margin=new Padding(1,9,8,0)};
 static Button ButtonFor(string s,Action? command=null,int width=0){
  var b=new ConsoleButton{Text=s,AutoSize=true,MinimumSize=new Size(width,35),FlatStyle=FlatStyle.Flat,BackColor=ControlInk,ForeColor=Paper,Font=BoldUi,Margin=new Padding(0,2,6,0),Padding=new Padding(8,0,8,0)};
  b.FlatAppearance.BorderColor=Rule;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(54,46,34);
  if(command is not null)b.Click+=(_,_)=>command();return b;
 }
 static void Style(Control c,int width,string label){
  c.Width=width;c.ForeColor=Paper;c.BackColor=ControlInk;c.Margin=new Padding(0,4,8,0);c.AccessibleName=label;
  if(c is ComboBox combo){combo.DropDownStyle=ComboBoxStyle.DropDownList;combo.FlatStyle=c is PanelCombo?FlatStyle.Standard:FlatStyle.Flat;DesignCombo(combo);}
  if(c is TextBox box)box.BorderStyle=BorderStyle.FixedSingle;
  if(c is ComboBox||c is TrackBar)c.HandleCreated+=(_,_)=>UseDarkChrome(c);
 }
 string Address=>selectedRoute?.Address??custom.Text.Trim();
 int Bandwidth=>activeMode switch{"AM"=>bandwidth.SelectedIndex switch{1=>4800,2=>10000,_=>8000},"WFM"=>150_000,"NFM"=>bandwidth.SelectedIndex switch{1=>5000,2=>12000,_=>8500},"CW"=>bandwidth.SelectedIndex switch{1=>300,2=>900,_=>500},_=>bandwidth.SelectedIndex switch{1=>1900,2=>3300,_=>2700}};
 double Span {
  get {
   if(Protocol=="FM-DX")return 1_000_000;
   double span=30_000_000.0/(1<<zoom),limit=radio?.IsWeb==true?radio.ProfileSpan:radio?.PreviewSpan??0;
   return limit>0?Math.Min(span,limit):span;
  }
 }
 void UpdatePassband(){
  spectrum.Limits=activeMode switch{"USB"=>(300,Bandwidth),"LSB"=>(-Bandwidth,-300),_=>(-Bandwidth/2,Bandwidth/2)};
  spectrum.Invalidate();
 }
 static string Format(double f)=>f.ToString("0.###",CultureInfo.InvariantCulture);
 void ReadDial(){
  var raw=dial.Text.Trim();var inMhz=raw.EndsWith("MHz",StringComparison.OrdinalIgnoreCase);
  if(inMhz||raw.EndsWith("kHz",StringComparison.OrdinalIgnoreCase))raw=raw[..^3].Trim();
  if(!double.TryParse(raw,NumberStyles.AllowDecimalPoint|NumberStyles.AllowThousands,CultureInfo.InvariantCulture,out var value)||value<=0){invalidTuneNotice=true;PaintState("Enter a frequency, e.g. 15770 kHz or 15.770 MHz.");return;}
  if(inMhz||(!dial.Text.Trim().EndsWith("kHz",StringComparison.OrdinalIgnoreCase)&&value<30&&raw.Contains('.')))value*=1000;
  if(!ReceiverCapabilities.Accepts(Protocol,value)){invalidTuneNotice=true;PaintState(ReceiverRangeHelp());return;}
  Tune(value,true);
 }
 void Nudge(int sign)=>Tune(tuned+sign*(activeMode=="WFM"?100:activeMode=="AM"?1:0.1),false);
 void Zoom(int delta){zoom=Math.Clamp(zoom+delta,6,13);Recenter();}
 void Tune(double kHz,bool center,bool fromScan=false){
  if(busy)return;
  if(radio?.IsRecording==true){PaintState("Stop recording before tuning.");dial.Text=Format(tuned);return;}
  if(!ReceiverCapabilities.Accepts(Protocol,kHz)){dial.Text=Format(tuned);PaintState(ReceiverRangeHelp());return;}
  var old=new QuickDial(tuned,activeMode);
  if(!fromScan)StopScan();
  if(radio?.IsWeb==true&&radio.ProfileSpan>0&&Math.Abs(kHz*1000-radio.ProfileCenter)>radio.ProfileSpan/2){
   PaintState("Outside this receiver profile. Choose another OpenWebRX profile.");dial.Text=Format(tuned);return;
  }
  if(Math.Abs(tuned-kHz)>.001){imageDecoder?.SourceChanged("Frequency changed");CwSourceChanged("Frequency changed");}
  ResetOnAirSignal();
  tuned=Math.Round(kHz,3);dial.Text=Format(tuned);UpdateReceiverStrip();radio?.SetFrequency(tuned*1000);
  if(center||Math.Abs(tuned*1000-spectrum.Center)>Span*.43)Recenter();
  if(invalidTuneNotice){invalidTuneNotice=false;PaintState("Tuned to "+Format(tuned)+" kHz "+activeMode+".");}
  spectrum.Carrier=tuned*1000;UpdatePassband();spectrum.Invalidate();if(!fromScan){if(old.Khz!=tuned)lastDial=old;Remember(new(tuned,activeMode));Persist();}
 }
 void Recenter(){
  ResetOnAirSignal();
  double half=Span/2;
  var center=radio?.IsWeb==true&&radio.ProfileSpan>0
   ?Math.Clamp(tuned*1000,radio.ProfileCenter-radio.ProfileSpan/2+half,radio.ProfileCenter+radio.ProfileSpan/2-half)
   :Math.Clamp(tuned*1000,half,ReceiverCapabilities.Range(Protocol).Max*1000-half);
  spectrum.SetView(center,Span,tuned*1000);
  UpdateScopeNotice(connectedReceiver??ValidatedTarget(),receiverStateReason);
  UpdatePassband();radio?.SetWaterfallView(zoom,spectrum.Center,Span);
  monitorDeck.Invalidate();
 }
 void FavoritesRefresh(){favorites.Items.Clear();favorites.Items.Add("Choose a favorite…");foreach(var p in presets)favorites.Items.Add($"{p.Name}  ·  {Format(p.Khz)} {p.Mode}");favorites.SelectedIndex=0;if(memoryBank.SelectedItem?.ToString()==Catalog.FavoriteBank)RenderMemories();}
 void AddFavorite(){
  int existing=presets.FindIndex(x=>x.Khz==tuned&&x.Mode==activeMode);
  if(existing>=0){favorites.SelectedIndex=existing+1;PaintState("Already in Favorites: "+presets[existing].Name);return;}
  using var popup=new Form{Text="Name this frequency",ClientSize=new Size(375,130),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterParent,BackColor=Ink,ForeColor=Paper,Font=Font};
  var box=new TextBox{Text=Format(tuned),Location=new Point(15,41),Width=345,MaxLength=45};Style(box,345,"Favorite name");
  var label=new Label{Text=$"Save {Format(tuned)} kHz · {activeMode}",Location=new Point(15,12),AutoSize=true};
  var ok=ButtonFor("Save");ok.Location=new Point(272,80);ok.DialogResult=DialogResult.OK;
  popup.Controls.AddRange(new Control[]{label,box,ok});popup.AcceptButton=ok;box.SelectAll();
  if(popup.ShowDialog(this)!=DialogResult.OK||string.IsNullOrWhiteSpace(box.Text))return;
  presets.Add(new(box.Text.Trim(),tuned,activeMode));FavoritesRefresh();favorites.SelectedIndex=presets.Count;Persist();
 }
 void Post(Action action){if(IsDisposed||!IsHandleCreated)return;try{BeginInvoke(action);}catch(InvalidOperationException){}}
 void PaintState(string message){
  status.Text=message;status.ForeColor=fault is null?Dim:Red;UpdateBadge();
  bool cancelling=startCancellation?.IsCancellationRequested==true;
  link.Text=busy?(disconnecting?"Stopping…":cancelling?"Cancelling…":"Cancel start"):radio is null?(Protocol=="WebSDR"?"Open browser":"Start receiver"):"Stop receiver";
  link.AccessibleName=link.Text;
  details.SetToolTip(link,busy?(disconnecting?"Closing the receiver connection.":"Cancel this connection attempt (Ctrl+Enter)."):radio is null?(Protocol=="WebSDR"?"Open this WebSDR in your browser.":"Start listening to the selected receiver (Ctrl+Enter)."):
   "Stop listening and disconnect from this receiver (Ctrl+Enter).");
  link.Enabled=!closing&&(!busy||!disconnecting&&!cancelling&&startCancellation is not null);receiver.Enabled=radio is null&&!busy;custom.Enabled=receiver.Enabled;
  custom.Visible=receiver.Enabled&&selectedRoute is null;
  rec.Enabled=!busy&&radio?.IsConnected==true;dial.Enabled=!busy;tuningWheel.Enabled=!busy&&capture is null;
  UpdateReceiverStrip();
  rec.Text=capture is null?"● Record WAV":"■ Stop & save";rec.ForeColor=capture is null?Paper:Red;
  favorites.Enabled=profile.Enabled=!busy&&capture is null;
  mode.Enabled=bandwidth.Enabled=!busy&&capture is null&&Protocol!="FM-DX";
 }
 void UpdateReceiverStrip(){
  tickerUpdated=Environment.TickCount64;
  var rx=connectedReceiver??ValidatedTarget();
  var owner=rx is null?null:RouteIdentity(rx);
  if(receiverStateOwner!=owner&&receiverStateReason is not null){
   ClearReceiverNotice();
   if(status.ForeColor==Red){status.Text=rx is null?"Enter a receiver address.":"Receiver address ready.";status.ForeColor=Dim;}
  }
  var issue=receiverStateReason;
  UpdateScopeNotice(rx,issue);
  string brief=issue?.Contains("full",StringComparison.OrdinalIgnoreCase)==true||issue?.Contains("busy",StringComparison.OrdinalIgnoreCase)==true
   ?"Receiver full or busy · try another":issue?.Contains("audio stalled",StringComparison.OrdinalIgnoreCase)==true
   ?"Audio stalled · try reconnecting":issue??"";
  var entries=new List<string>(6);
  if(brief.Length>0)entries.Add(brief);
  if(rx is not null){
   entries.Add((busy?"Target: ":connectedReceiver is not null?"Active: ":"Selected: ")+ShortReceiverName(rx));
   if(!string.IsNullOrWhiteSpace(rx.Place))entries.Add(rx.Place);
   entries.Add(rx.Protocol);
   if(ReceiverCapabilities.TryAddress(rx.Protocol,rx.Address,out var route)
     &&!rx.Name.Equals(route.Authority,StringComparison.OrdinalIgnoreCase))entries.Add(route.Authority);
   if(onAirAttempt is { } b&&MatchesOnAirDial(b)&&b.IsOn(DateTimeOffset.UtcNow)){
    var title=Programme(b)?.Title;
    entries.Add("Scheduled: "+(string.IsNullOrWhiteSpace(title)?b.Name:title+" · "+b.Name));
   }
  }
  if(radio?.IsConnected==true&&IsTickerNotice(tickerReceiverNote))entries.Add(tickerReceiverNote!);
  if(entries.Count==0)entries.Add("Enter a receiver address, or choose one in the library.");
  string next=string.Join("   •   ",entries.Select(e=>string.Join(" ",e.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)))
   .Select(e=>e.Length<=200?e:e[..199].TrimEnd()+"…").Where(e=>e.Length>0));
  if(receiverStatus.LatestText!=next){
   receiverStatus.AccessibleDescription=next+"  Press Enter to open complete details.";
   details.SetToolTip(receiverStatus,next);
  }
  var priority=owner+"\n"+brief+"\n"+(busy?"target":connectedReceiver is null?"selected":"active");
  if(receiverStatus.LatestText!=next||priority!=tickerPriority){
   bool important=tickerPriority!=priority;
   receiverStatus.SetMessage(next,important,stationary:issue is not null);
   tickerPriority=priority;
   var announcement=issue is null?null:owner+"\n"+brief;
   if(announcement is not null&&announcement!=lastAnnouncedReceiverError)receiverStatus.AnnounceError(brief);
   lastAnnouncedReceiverError=announcement;
  }
  receiverStatus.ForeColor=issue is not null?Red:Dim;
 }
 void UpdateScopeNotice(ReceiverEntry? rx,string? issue)=>spectrum.SetNotice(ScopeNotice.For(
  busy,disconnecting,startCancellation?.IsCancellationRequested==true,radio?.IsConnected==true,
  rx is null?null:ShortReceiverName(rx),rx?.Protocol=="WebSDR",
  tuned.ToString("#,0.###",CultureInfo.InvariantCulture)+" kHz "+activeMode,issue));
 static string RouteIdentity(ReceiverEntry r)=>r.Protocol+" "+RxKey(r);
 void ClearReceiverNotice(){fault=receiverStateReason=receiverStateOwner=null;}
 void SetReceiverNotice(string? reason,ReceiverEntry? receiver){fault=receiverStateReason=reason;receiverStateOwner=receiver is null?null:RouteIdentity(receiver);}
 static bool IsSpectrumWaiting(string? value)=>value?.Contains("waiting for SDRconnect spectrum",StringComparison.OrdinalIgnoreCase)==true;
 static bool IsTickerNotice(string? note)=>!string.IsNullOrWhiteSpace(note)&&
  !note.StartsWith("Listening to ",StringComparison.OrdinalIgnoreCase)&&
  !note.StartsWith("Connecting to ",StringComparison.OrdinalIgnoreCase);
 string ReceiverRangeHelp(){
  var (min,max)=ReceiverCapabilities.Range(Protocol);
  return Protocol=="KiwiSDR"?"Choose an OpenWebRX or SDRconnect receiver with matching coverage, or enter 10–30,000 kHz.":$"{Protocol} accepts {min:N0}–{max:N0} kHz.";
 }
 void NormalizeReceiverDial(){
  if(!ReceiverCapabilities.Accepts(Protocol,tuned))tuned=Protocol=="FM-DX"?88_100:15_770;
  activeMode=ReceiverCapabilities.Mode(Protocol,activeMode);
  mode.SelectedItem=activeMode;
  dial.Text=Format(tuned);
 }
 async Task Toggle(){
  if(closing)return;
  if(busy){
   if(!disconnecting&&startCancellation is {IsCancellationRequested:false} attempt){attempt.Cancel();PaintState("Cancelling the connection…");}
   return;
  }
  if(radio is not null){await Disconnect();return;}
  var host=Address;
  if(!ReceiverCapabilities.TryAddress(Protocol,host,out var uri)){
   string problem=Protocol=="SDRconnect"?"Enter a WebSocket base address without credentials or query parameters.":"Enter an HTTP or HTTPS base address without credentials or query parameters.";
   SetReceiverNotice(problem,null);PaintState(problem);custom.Focus();return;
  }
  NormalizeReceiverDial();
  ClearReceiverNotice();
  using var cancellation=new CancellationTokenSource();
  startCancellation=cancellation;busy=true;connectedReceiver=CurrentReceiver();
  var client=new RadioSession(Protocol,playbackEnabled:!UiSmoke);radio=client;profile.Visible=false;rxProfiles=Array.Empty<(string,string)>();
  tickerReceiverNote=null;
  PaintState("Connecting to "+uri.Authority+"…");
  var activity=new AudioActivity();
  spectrum.SetAudioActivity(activity);
  client.DemodulatedAudio+=pcm=>{
   if(!ReferenceEquals(Volatile.Read(ref radio),client))return;
   if(spectrum.AudioOnly)activity.Observe(pcm,Environment.TickCount64);
   if(client.SampleRate==Undercroft.Images.AudioTones.Rate){Volatile.Read(ref imageDecoder)?.Receive(pcm);Volatile.Read(ref cwDesk)?.Receive(pcm); }
  };
  ObserveRfMeter(client);
  string? receiverInfo=null;
  bool previewHasSpectrum=false;
  client.ReceiverInfo+=info=>Post(()=>{
   if(radio!=client||previewHasSpectrum&&IsSpectrumWaiting(info))return;
   receiverInfo=info;tickerReceiverNote=info;
   if(!busy&&fault is null&&capture is null)PaintState(info);
  });
  client.Profiles+=v=>Post(()=>{
   if(radio!=client)return;profileBusy=true;rxProfiles=v;
   profile.Items.Clear();profile.Items.AddRange(v.Select(x=>x.Name).Cast<object>().ToArray());
   if(profile.Items.Count>0)profile.SelectedIndex=0;
   profile.Visible=profile.Items.Count>0;profileBusy=false;
  });
  client.Configuration+=(center,width,frequency)=>Post(()=>{
   if(radio!=client||closing||cancellation.IsCancellationRequested||width<=0)return;
   tuned=frequency/1000;dial.Text=Format(tuned);Recenter();Persist();
  });
  client.WaterfallLine+=(_,line)=>Post(()=>{
   if(radio!=client)return;
   previewHasSpectrum=true;
   bool waiting=IsSpectrumWaiting(tickerReceiverNote);
   if(waiting){tickerReceiverNote=receiverInfo=null;tickerPriority=null;}
   if(spectrum.AudioOnly||waiting){
    spectrum.AudioOnly=false;
    PaintState("Spectrum restored · "+(connectedReceiver?.Name??"Receiver"));
   }
   spectrum.Push(line);ObserveOnAirWaterfall(client,line);
  });
  client.WaterfallUnavailable+=(_,message)=>Post(()=>{if(radio==client){spectrum.Clear();spectrum.AudioOnly=true;spectrum.Invalidate();PaintState(message);}});
  client.ConnectionProgress+=(_,progress)=>Post(()=>{if(busy&&radio==client&&!cancellation.IsCancellationRequested)status.Text=progress.Stage;});
  client.Error+=(_,error)=>Post(()=>{if(radio!=client||cancellation.IsCancellationRequested)return;SetReceiverNotice(error,connectedReceiver);ObserveOnAirFault(client,error);PaintState(error);});
  client.StatusChanged+=(_,state)=>{
   if(state=="Disconnected")Post(()=>{if(radio==client&&!busy)_=FinishRemoteDisconnect(client);});
  };
  try {
   await client.ConnectAsync(uri.ToString(),tuned*1000,activeMode,Bandwidth,cancellation.Token);
   cancellation.Token.ThrowIfCancellationRequested();
   if(!ReferenceEquals(radio,client)||!client.IsConnected)throw new IOException(fault??"Receiver disconnected before audio could start.");
   spectrum.AudioOnly=client.IsPreview&&!previewHasSpectrum;Recenter();client.SetVolume(volume.Value/100f);client.PlayAudio();
   TrackReceiver(CurrentReceiver());PaintState("Listening to "+uri.Authority);
  }catch(Exception ex){
   SetReceiverNotice(cancellation.IsCancellationRequested?null:ex.Message,connectedReceiver);
   if(ReferenceEquals(radio,client))radio=null;
   if(radio is null)connectedReceiver=null;
   spectrum.AudioOnly=false;spectrum.Clear();
   try{await client.DisposeAsync();}catch{}
  }finally{
   startCancellation=null;busy=false;
   PaintState(cancellation.IsCancellationRequested?"Connection cancelled.":fault??(radio?.IsConnected==true?(receiverInfo??"Listening to "+uri.Authority):"Receiver did not connect."));
   CompleteClose();
  }
 }
 async Task FinishRemoteDisconnect(RadioSession client){
  imageDecoder?.SourceChanged("Receiver disconnected");CwSourceChanged("Receiver disconnected");
  var tape=capture;
  string message=tape is null?fault??"Disconnected.":(fault??"Connection ended.")+" Partial WAV saved in Airchecks.";
  radio=null;connectedReceiver=null;tickerReceiverNote=null;capture=null;busy=disconnecting=true;
  StopScan();profile.Visible=false;meter.Text="RX  — dBm";spectrum.AudioOnly=false;spectrum.Clear();
  PaintState(message);
  try{await client.DisposeAsync();}catch{}
  finally{busy=disconnecting=false;PaintState(message);CompleteClose();}
 }
 async Task Disconnect(){
  StopScan();profile.Visible=false;meter.Text="RX  — dBm";var client=radio;if(client is null)return;
  if(capture is not null) FinishRecording();
  imageDecoder?.SourceChanged("Receiver disconnected");CwSourceChanged("Receiver disconnected");radio=null;connectedReceiver=null;tickerReceiverNote=null;ClearReceiverNotice();busy=disconnecting=true;PaintState("Disconnecting…");
  try{await client.DisposeAsync();}catch{}
  finally{busy=disconnecting=false;spectrum.AudioOnly=false;spectrum.Clear();PaintState("Disconnected. Your frequency is saved.");CompleteClose();}
 }
 void Record(){
  if(radio?.IsConnected!=true)return;
  if(capture is not null){FinishRecording();return;}
  StopScan();
  try{
   Directory.CreateDirectory(Tapes);
   string dest=Path.Combine(Tapes,$"{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss-fff'Z'}_{Format(tuned)}kHz_{activeMode}.wav");
   radio.StartRecording(dest);capture=dest;PaintState("Recording an aircheck. Press Ctrl+R to save.");
  }catch(Exception ex){PaintState("Recording could not start: "+ex.Message);}
 }
 void FinishRecording(){
  var dest=capture;capture=null;if(dest is null||radio is null)return;
  try{radio.StopRecording();LogCatch(dest,logNote.Text.Trim());}
  catch(Exception ex){PaintState("Could not finalize the WAV: "+ex.Message);}
 }
 void OpenTapes(){try{Directory.CreateDirectory(Tapes);Process.Start(new ProcessStartInfo(Tapes){UseShellExecute=true});}catch(Exception ex){PaintState("Could not open Airchecks: "+ex.Message);}}
 async void CloseGracefully(object? sender,FormClosingEventArgs e){
  if(allowClose)return;
  if(radio is null&&!busy){Persist();return;}
  e.Cancel=true;if(closing)return;closing=true;Persist();
  if(startCancellation is {IsCancellationRequested:false} attempt)attempt.Cancel();
  if(!busy){await Disconnect();CompleteClose();}
 }
 void CompleteClose(){
  if(!closing||busy||radio is not null||allowClose)return;
  allowClose=true;
  Post(Close);
 }
}

sealed partial class Spectrum : Control {
 const int W=1024,H=250, Ruler=29, Scope=83;
 readonly Bitmap image=new(W,H,PixelFormat.Format32bppRgb);
 readonly int[] pixels=new int[W];
 int waterfallHead,waterfallRows;
 readonly int[] palette=Enumerable.Range(0,256).Select(ColorFor).ToArray();
 byte[]? line;
 PointF[] tracePoints=Array.Empty<PointF>();
 ScopeNotice notice=ScopeNotice.For(false,false,false,false,null,false,"",null);
 internal void SetNotice(ScopeNotice next){
  if(notice==next)return;
  notice=next;AccessibleDescription=next.Title+". "+next.Detail;
  Invalidate();
 }
 [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
 public bool AudioOnly{
  get=>Volatile.Read(ref audioOnly);
  set{
   if(audioOnly==value)return;
   Volatile.Write(ref audioOnly,value);
   beaconLevel=0;beaconPhase=0;
   AccessibleName=value?"Live receiver audio. Spectrum unavailable.":"Spectrum and waterfall. Click to tune.";
   Cursor=value?Cursors.Default:Cursors.Cross;
   UpdateBeaconTimer();Invalidate();
  }
 }
 public double Center{get;private set;}
 public double Span{get;private set;}
 [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
 public double Carrier{get;set;}
 [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
 public (int Low,int High) Limits{get;set;}
 public event Action<double>? TuneRequested;
 public Spectrum(){DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque,true);BackColor=ConsoleWindow.ScopeInk;Cursor=Cursors.Cross;AccessibleName="Spectrum and waterfall. Click to tune.";beaconClock.Tick+=(_,_)=>AdvanceBeacon();VisibleChanged+=(_,_)=>UpdateBeaconTimer();Clear();}
 static int ColorFor(int v){
  var x=Math.Clamp((v-106)/75.0,0,1);
  // Dark navy floor, blue mids, pale cyan for hot signals.
  var r=(int)(7+222*Math.Pow(x,2.6));var g=(int)(14+231*Math.Pow(x,1.45));var b=(int)(24+231*Math.Pow(x,.88));
  return Color.FromArgb(r,g,b).ToArgb();
 }
 public void SetView(double center,double span,double tune){Center=center;Span=span;Carrier=tune;Clear();}
 public void Clear(){line=null;waterfallHead=0;waterfallRows=0;Invalidate();}
 public void Push(byte[] frame){
  if(frame.Length<64)return;
  for(int x=0;x<W;x++)pixels[x]=palette[frame[(int)((long)x*frame.Length/W)]];
  int row=(waterfallHead+H-1)%H;
  var bits=image.LockBits(new Rectangle(0,row,W,1),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
  try{Marshal.Copy(pixels,0,bits.Scan0,W);}finally{image.UnlockBits(bits);}
  waterfallHead=row;waterfallRows=Math.Min(waterfallRows+1,H);line=frame;
  Invalidate();
 }
 protected override void OnMouseDown(MouseEventArgs e){
  base.OnMouseDown(e);if(line!=null&&e.Button==MouseButtons.Left)TuneRequested?.Invoke(Center+(e.X/(double)Math.Max(1,Width)-.5)*Span);
 }
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(BackColor);
  if(Width<=1||Height<=1)return;
  var line=notice.IsReceiving?this.line:null;
  if(notice.IsReceiving&&AudioOnly&&line is null){DrawBeacon(g);return;}
  int ruler=Math.Min(Height,Ruler*DeviceDpi/96),scope=Math.Min(Math.Max(0,Height-ruler),Scope*DeviceDpi/96),start=ruler+scope;
  if(line!=null&&Height>start){
   g.InterpolationMode=InterpolationMode.NearestNeighbor;
   g.PixelOffsetMode=PixelOffsetMode.Half;
   int first=Math.Min(waterfallRows,H-waterfallHead);
   DrawWaterfallSegment(g,start,0,waterfallHead,first);
   DrawWaterfallSegment(g,start,first,0,waterfallRows-first);
   g.PixelOffsetMode=PixelOffsetMode.Default;
  }
  using var grid=new Pen(Color.FromArgb(35,61,84));
  using var tickFont=new Font("Consolas",9);
  var tracePaper=Color.FromArgb(170,208,232);
  g.DrawRectangle(grid,0,0,Width-1,Height-1);
  g.DrawLine(grid,0,ruler,Width,ruler);
  g.DrawLine(grid,0,start,Width,start);
  for(int i=0;i<=16&&Width>0;i++){
   int x=i*(Width-1)/16;
   g.DrawLine(grid,x,ruler-(i%2==0?6:3),x,ruler);
   if(i%2==0)g.DrawLine(grid,x,ruler,x,line is null?Height:start);
   if(i%4==0&&Center>0){
    string f=((Center+(i/16d-.5)*Span)/1000).ToString("0.#");
    int width=TextRenderer.MeasureText(g,f,tickFont).Width;
    TextRenderer.DrawText(g,f,tickFont,new Point(Math.Clamp(x-width/2,1,Math.Max(1,Width-width-1)),3),tracePaper,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
   }
  }
  if(line is null){
   using var badgeFont=new Font("Bahnschrift SemiBold",12);
   using var detailFont=new Font("Segoe UI",10);
   int cx=Width/2,cy=Height/2;
   int badgeW=Math.Min(370*DeviceDpi/96,Math.Max(1,Width-30));
   int badgeH=86*DeviceDpi/96;
   var badge=new Rectangle(cx-badgeW/2,cy-badgeH/2,badgeW,badgeH);
   if(badge.Height>Height-2*ruler)return;
   ConsoleWindow.Rounded(g,badge,Color.FromArgb(15,29,45),6);
   const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
   TextRenderer.DrawText(g,notice.Title,badgeFont,new Rectangle(badge.X+8,badge.Y+6,badge.Width-16,badge.Height/2),ConsoleWindow.MeterBlue,flags);
   TextRenderer.DrawText(g,notice.Detail,detailFont,new Rectangle(badge.X+8,cy+4,badge.Width-16,badge.Height/2-8),ConsoleWindow.Dim,flags);
   return;
  }
  float c=(float)((Carrier-Center)/Math.Max(1,Span)+.5)*Width;
  using var filter=new SolidBrush(Color.FromArgb(42,103,211,255));
  float k=(float)(Width/Math.Max(1,Span));g.FillRectangle(filter,c+k*Limits.Low,ruler,k*(Limits.High-Limits.Low),Height-ruler);
  using var carrierHalo=new Pen(Color.FromArgb(70,ConsoleWindow.MeterBlue),Math.Max(2,3*DeviceDpi/96f));g.DrawLine(carrierHalo,c,ruler,c,Height);
  using var carrier=new Pen(ConsoleWindow.Active);g.DrawLine(carrier,c,ruler,c,Height);
  if(line is not null&&scope>0){
   using var trace=new Pen(ConsoleWindow.MeterBlue);
   using var traceGlow=new Pen(Color.FromArgb(70,ConsoleWindow.MeterBlue),Math.Max(2,3*DeviceDpi/96f));
   // Reuse geometry across live frames; resize only when the control changes width.
   if(tracePoints.Length!=Width)tracePoints=new PointF[Width];
   for(int x=0;x<Width;x++){
    byte v=line[(int)((long)x*line.Length/Width)];
    tracePoints[x]=new PointF(x,start-3-(float)(Math.Clamp((v-105)/85.0,0,1)*(scope-6)));
   }
   g.SmoothingMode=SmoothingMode.AntiAlias;g.DrawLines(traceGlow,tracePoints);g.DrawLines(trace,tracePoints);
  }
 }
 internal void VerifyBuffer(){
  ScopeNotice.Verify();
  Clear();
  try{
   var samples=new byte[W];Array.Fill(samples,(byte)135);Push(samples);
   var high=new byte[W];Array.Fill(high,(byte)175);Push(high);
   if(waterfallRows!=2||image.GetPixel(W/2,waterfallHead).ToArgb()!=palette[175]
      ||image.GetPixel(W/2,(waterfallHead+1)%H).ToArgb()!=palette[135])
    throw new InvalidOperationException("Waterfall does not retain ordered rows.");
   for(int i=0;i<H;i++)Push(high);
   if(waterfallRows!=H||image.GetPixel(W/2,(waterfallHead+H-1)%H).ToArgb()!=palette[175])
    throw new InvalidOperationException("Waterfall wraparound does not replace old rows.");
  }finally{Clear();}
 }
 void DrawWaterfallSegment(Graphics g,int start,int rowOffset,int sourceRow,int rowCount){
  if(rowCount==0)return;
  int h=Height-start;
  int top=start+rowOffset*h/H,bottom=start+(rowOffset+rowCount)*h/H;
  if(bottom>top)g.DrawImage(image,new Rectangle(0,top,Width,bottom-top),new Rectangle(0,sourceRow,W,rowCount),GraphicsUnit.Pixel);
 }
 protected override void Dispose(bool disposing){if(disposing){beaconClock.Dispose();image.Dispose();}base.Dispose(disposing);}
}

