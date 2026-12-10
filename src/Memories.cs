using System.Globalization;

partial class ConsoleWindow {
 readonly ListBox memoryList=new();
 readonly TextBox memoryFind=new();
 readonly ComboBox memoryBank=new PanelCombo();
 readonly Label memoryHint=new();
 readonly Button memoryGuide=ButtonFor("On Air");
 readonly ComboBox rxScope=new PanelCombo();
 readonly List<QuickDial> recentDials=new();
 List<Memory> visibleMemories=new();
 List<QuickDial> recentPersisted=new();
 List<string> pinned=new();
 readonly List<ReceiverEntry> recentReceivers=new();
 ReceiverEntry? previousReceiver;
 QuickDial? lastDial;
 bool useRecent;
 double scanThreshold=-90;

 Panel InitMemories(){
  pinned=ReadList<string>(Paths("pinned-receivers.json"));
  recentPersisted=ReadList<QuickDial>(Paths("recent-dials.json"));
  recentDials.AddRange(recentPersisted.Take(40));
  if(ReadList<double>(Paths("scan.json")).FirstOrDefault() is double n && n is >=-120 and <=-45)scanThreshold=n;
  Style(memoryFind,100,"Search memory banks");
  memoryFind.PlaceholderText="Search this bank: station, kHz, mode…";memoryFind.Dock=DockStyle.Fill;
  Style(memoryBank,190,"Preset bank");
  memoryBank.Items.Add(Catalog.All);
  memoryBank.Items.Add(Catalog.FavoriteBank);
  memoryBank.Items.Add(Catalog.RecentBank);
  foreach(var bank in Catalog.Memories.Select(x=>x.Bank).Distinct())memoryBank.Items.Add(bank);
  memoryBank.SelectedIndex=0;
  memoryBank.SelectedIndexChanged+=(_,_)=>RenderMemories();
  memoryFind.TextChanged+=(_,_)=>RenderMemories();
  memoryList.Dock=DockStyle.Fill;memoryList.BackColor=PanelInk;memoryList.ForeColor=Paper;memoryList.Font=new Font("Segoe UI",9);
  memoryList.IntegralHeight=false;memoryList.HorizontalScrollbar=true;memoryList.BorderStyle=BorderStyle.FixedSingle;
  memoryList.SelectedIndexChanged+=(_,_)=>ShowMemory();
  memoryList.DoubleClick+=(_,_)=>TuneMemory();
  memoryList.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;TuneMemory();}};
  CaptionControl(memoryHint);
  memoryGuide.Click+=(_,_)=>FindPresetListings();
  memoryGuide.AccessibleName="Look up preset frequency in On Air";
  details.SetToolTip(memoryGuide,"Find scheduled listings at this frequency without retuning.");
  var buttons=SideRow(ButtonFor("Tune",TuneMemory),ButtonFor("★ Save",PinMemory),ButtonFor("Scan bank",ScanBank),memoryGuide);
  var p=Page("Presets",new[]{42,43,-1,52,46},memoryFind,SideRow(memoryBank),memoryList,memoryHint,buttons);
  RenderMemories();return p;
 }
 void RenderMemories(){
  string group=memoryBank.SelectedItem?.ToString()??Catalog.All;
  useRecent=group==Catalog.RecentBank;
  IEnumerable<Memory> source=group switch{
   Catalog.FavoriteBank=>presets.Select(x=>new Memory(Catalog.FavoriteBank,x.Name,x.Khz,x.Mode,"Saved frequency. Choose Scan bank to scan the displayed favorites.")),
   Catalog.RecentBank=>recentDials.Select(x=>new Memory(Catalog.RecentBank,"Previously tuned",x.Khz,x.Mode,"Recent manual tune.")),
   _=>Catalog.Memories};
  var prior=memoryList.SelectedIndex>=0&&memoryList.SelectedIndex<visibleMemories.Count?visibleMemories[memoryList.SelectedIndex]:null;
  visibleMemories=source.Where(x=>(group==Catalog.All||group==x.Bank)&&Matches(memoryFind.Text,x.Bank,x.Name,Format(x.Khz),x.Mode,x.Note)).ToList();
  memoryList.BeginUpdate();memoryList.Items.Clear();
  memoryList.Items.AddRange(visibleMemories.Select(x=>$"{Format(x.Khz),8}  {x.Mode,-3}   {x.Name}").Cast<object>().ToArray());
  if(prior is not null)memoryList.SelectedIndex=visibleMemories.FindIndex(x=>x.Khz==prior.Khz&&x.Mode==prior.Mode&&x.Name==prior.Name);
  memoryList.EndUpdate();ShowMemory();
 }
 void ShowMemory(){
  if(memoryList.SelectedIndex<0||memoryList.SelectedIndex>=visibleMemories.Count){
   memoryGuide.Enabled=false;
   memoryHint.Text=visibleMemories.Count==0?"No presets match this bank and search.":$"{visibleMemories.Count} presets · Enter or double-click to tune.";
   details.SetToolTip(memoryHint,memoryHint.Text);return;
  }
  memoryGuide.Enabled=true;
  var preset=visibleMemories[memoryList.SelectedIndex];
  var note=PresetSchedule(preset);
  var hits=ListingsAt(preset);
  var names=hits is null?"":string.Join(", ",hits.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
  var schedule=string.IsNullOrEmpty(names)?"":$"\nListed on this frequency: {names}. Station identity unverified.";
  memoryHint.Text=note+" · "+preset.Note;
  details.SetToolTip(memoryHint,preset.Name+" · "+Format(preset.Khz)+" kHz "+preset.Mode+"\n"+memoryHint.Text+schedule);
 }
 void FindPresetListings(){
  if(memoryList.SelectedIndex<0||memoryList.SelectedIndex>=visibleMemories.Count)return;
  var preset=visibleMemories[memoryList.SelectedIndex];
  side.SelectedIndex=2;
  scheduleTimeFilter.SelectedIndex=2; // Show upcoming or older slots when none is scheduled now.
  findStation.Text=Format(preset.Khz)+" kHz";
  RenderSchedule();
  scheduleList.Focus();
 }
 void TuneMemory(){
  if(memoryList.SelectedIndex<0||capture is not null||busy)return;
  var p=visibleMemories[memoryList.SelectedIndex];if(ApplyDial(new(p.Khz,p.Mode)))logNote.Text=useRecent?"":p.Name;
 }
 bool ApplyDial(QuickDial target){
  if(capture is not null||busy)return false;
  if(radio?.IsWeb==true&&radio.ProfileSpan>0&&Math.Abs(target.Khz*1000-radio.ProfileCenter)>radio.ProfileSpan/2){
   PaintState("That frequency is outside this OpenWebRX profile.");return false;
  }
  if(!ReceiverCapabilities.Accepts(Protocol,target.Khz)){PaintState(ReceiverRangeHelp());return false;}
  var was=new QuickDial(tuned,activeMode);
  mode.SelectedItem=ReceiverCapabilities.Mode(Protocol,target.Mode);
  Tune(target.Khz,true);
  lastDial=was;
  return true;
 }
 void SwapDial(){
  if(lastDial is null){PaintState("Tune another frequency first, then use A/B to swap back.");return;}
  ApplyDial(lastDial);
 }
 void Remember(QuickDial item){
  recentDials.RemoveAll(x=>x==item);recentDials.Insert(0,item);
  if(recentDials.Count>40)recentDials.RemoveRange(40,recentDials.Count-40);
  if(!ready||UiSmoke)return;
  try{SaveList(Paths("recent-dials.json"),recentDials);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
 }
 void PinMemory(){
  if(memoryList.SelectedIndex<0)return;
  var p=visibleMemories[memoryList.SelectedIndex];
  if(presets.Any(x=>x.Khz==p.Khz&&x.Mode==p.Mode)){PaintState("Already in Favorites.");return;}
  presets.Add(new(p.Name,p.Khz,p.Mode));FavoritesRefresh();Persist();PaintState("Saved to Favorites: "+p.Name);
 }
 Preset[] scanList=Array.Empty<Preset>();
 void ScanBank(){
  if(scanning){StopScan();PaintState("Preset scan stopped.");return;}
  if(memoryBank.SelectedItem?.ToString() is Catalog.All or Catalog.RecentBank){
   PaintState("Choose a specific preset bank to scan.");return;
  }
  StartScan(visibleMemories.Select(x=>new Preset(x.Name,x.Khz,x.Mode)));
 }
 void StartScan(IEnumerable<Preset> list){
  if(radio is not {IsConnected:true} client||capture is not null||busy){PaintState("Connect a receiver and stop any recording before scanning.");return;}
  if(client.IsPreview){PaintState("Preset scanning is not yet available on UberSDR, SDRconnect, or FM-DX.");return;}
  if(client.IsWeb&&client.ProfileSpan<=0){PaintState("Wait for the OpenWebRX profile to load before scanning.");return;}
  var eligible=Catalog.ScanEntries(list,client.IsWeb,client.ProfileCenter,client.ProfileSpan);
  if(eligible.Length<2){PaintState(client.IsWeb?"Scan needs two frequencies within the active OpenWebRX profile.":"Scan needs two frequencies in the KiwiSDR 10–30000 kHz range.");return;}
  scanList=eligible;scanning=true;scanIndex=0;scanButton.Text="Stop scan";ScanNext();scanClock.Start();
 }
 void ScannerSetup(){
  using var dialog=new Form{Text="Scanner · dwell threshold",ClientSize=new Size(410,148),BackColor=Ink,ForeColor=Paper,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
  var caption=new Label{Text="Dwell longer when Kiwi signal strength reaches:",AutoSize=true,Location=new Point(16,16)};
  var knob=new NumericUpDown{Minimum=-120,Maximum=-45,Value=(decimal)scanThreshold,Location=new Point(16,50),Width=92,BackColor=PanelInk,ForeColor=Paper};
  var unit=new Label{Text="dBm  ·  Default: −90",AutoSize=true,Location=new Point(116,51)};
  var save=ButtonFor("Save");save.DialogResult=DialogResult.OK;save.Location=new Point(320,100);dialog.AcceptButton=save;
  dialog.Controls.AddRange(new Control[]{caption,knob,unit,save});
  if(dialog.ShowDialog(this)!=DialogResult.OK)return;
  scanThreshold=(double)knob.Value;
  try{SaveList(Paths("scan.json"),new List<double>{scanThreshold});NotifyScan();}
  catch(Exception ex){PaintState("Could not save scanner setup: "+ex.Message);}
 }
 void NotifyScan()=>PaintState($"Scanner dwell threshold: {scanThreshold:0} dBm.");
 static string RxKey(ReceiverEntry x)=>x.Address.TrimEnd('/');
 bool IsPinned(ReceiverEntry x)=>pinned.Contains(RxKey(x),StringComparer.OrdinalIgnoreCase);
 void PinReceiver(){
  if(receiverList.SelectedIndex<0)return;var x=visibleReceivers[receiverList.SelectedIndex];
  if(IsPinned(x))pinned.RemoveAll(y=>y.Equals(RxKey(x),StringComparison.OrdinalIgnoreCase));else pinned.Add(RxKey(x));
  try{
   SaveList(Paths("pinned-receivers.json"),pinned);
   if(IsPinned(x)&&!Catalog.Featured.Any(v=>RxKey(v).Equals(RxKey(x),StringComparison.OrdinalIgnoreCase))&&!localReceivers.Any(v=>RxKey(v).Equals(RxKey(x),StringComparison.OrdinalIgnoreCase))){localReceivers.Insert(0,x);SaveList(Paths("receivers.json"),localReceivers);}
   RenderReceivers();
   receiverList.SelectedIndex=visibleReceivers.FindIndex(v=>RxKey(v).Equals(RxKey(x),StringComparison.OrdinalIgnoreCase));
   lookupStatus.Text=IsPinned(x)?"Added to receiver favorites: "+x.Name:"Removed from receiver favorites: "+x.Name;
  }catch(Exception ex){lookupStatus.Text="Could not save pin: "+ex.Message;}
 }
 ReceiverEntry? ValidatedTarget(){
  if(!ReceiverCapabilities.TryAddress(Protocol,Address,out var uri))return null;
  if(selectedRoute is { } named)return named with{Address=uri.AbsoluteUri};
  return Discovery.Local.FirstOrDefault(x=>RxKey(x).Equals(uri.AbsoluteUri.TrimEnd('/'),StringComparison.OrdinalIgnoreCase))??
   new ReceiverEntry("Manual receiver",uri.AbsoluteUri,Protocol,"Custom receiver");
 }
 ReceiverEntry CurrentReceiver()=>ValidatedTarget()??new ReceiverEntry("No valid receiver","",Protocol,"Custom receiver");
 void TrackReceiver(ReceiverEntry x){
  recentReceivers.RemoveAll(v=>RxKey(v).Equals(RxKey(x),StringComparison.OrdinalIgnoreCase));recentReceivers.Insert(0,x);
  if(recentReceivers.Count>20)recentReceivers.RemoveRange(20,recentReceivers.Count-20);
  if(UiSmoke)return;
  try{SaveList(Paths("recent-receivers.json"),recentReceivers);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
 }
 async Task SwapReceiver(){
  if(previousReceiver is null){PaintState("Switch receivers once, then Previous RX will swap back.");return;}
  await ListenAt(previousReceiver);
 }
}
