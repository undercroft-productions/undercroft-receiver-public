using System.Text.Json;

internal sealed record ListeningSetup(string Name,ReceiverEntry Receiver,double Khz,string Mode,int Width,string? ProfileId=null){
 public bool IsValid(){
  if(string.IsNullOrWhiteSpace(Name)||Name.Length>60||Receiver is null||
     (Receiver.Protocol is not ("KiwiSDR" or "OpenWebRX")&&!ReceiverCapabilities.IsPreview(Receiver.Protocol))||Receiver.Address is null||
     !ReceiverCapabilities.TryAddress(Receiver.Protocol,Receiver.Address,out _)||!ReceiverCapabilities.Accepts(Receiver.Protocol,Khz)||
     Mode is not ("AM" or "USB" or "LSB" or "CW" or "NFM" or "WFM")||ReceiverCapabilities.Mode(Receiver.Protocol,Mode)!=Mode||Width is <0 or >2)return false;
  return ProfileId is null||Receiver.Protocol=="OpenWebRX"&&(ProfileId.Length<=260&&!ProfileId.Any(char.IsControl));
 }
 public override string ToString()=>Name;
}

partial class ConsoleWindow {
 internal async Task VerifyListeningSetups(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_RX") is not {Length:>0} fixture)return;
  var rx=new ReceiverEntry("Loopback test",fixture,"KiwiSDR","Test");
  var sample=new ListeningSetup("Night desk",rx,10100,"USB",1);
  var parsed=JsonSerializer.Deserialize<ListeningSetup>(JsonSerializer.Serialize(sample));
  if(parsed!=sample||!sample.IsValid()||(sample with{Width=4}).IsValid()||(sample with{ProfileId="remote|invalid"}).IsValid())
   throw new InvalidOperationException("Listening setup validation or persistence round-trip failed.");
  await RestoreListeningSetup(sample).WaitAsync(TimeSpan.FromSeconds(16));
  if(radio?.IsConnected!=true||tuned!=sample.Khz||activeMode!=sample.Mode||bandwidth.SelectedIndex!=sample.Width||!status.Text.StartsWith("Restored listening setup:"))
   throw new InvalidOperationException("Listening setup did not restore the loopback receiver and dial: "+status.Text);
  using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(4)};
  bool sent=false;
  for(int j=0;j<12;j++){
   var commands=await http.GetStringAsync(fixture+"/fixture-commands");
   sent=commands.Split('\n').Any(l=>l.Contains("mod=usb")&&l.Contains("freq=10100.000"));
   if(sent)break;
   await Task.Delay(75);
  }
  if(!sent)throw new InvalidOperationException("Listening setup did not send the expected receiver command.");
  await Disconnect();
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_LOG") is {Length:>0} log)
   File.AppendAllText(log,Environment.NewLine+"PASS: saved listening setup restored the loopback receiver, 10100 USB and narrow bandwidth.");
 }
 const string ListeningSetupFile="listening-setups.json";
 bool restoringListeningSetup;
 void ShowListeningSetups(){
  if(restoringListeningSetup||busy||closing)return;
  var presets=ReadList<ListeningSetup>(Paths(ListeningSetupFile))
   .Where(x=>x is not null&&x.IsValid()).Take(80).ToList();
  using var panel=new Form{Text="Undercroft Receiver · Listening setups",Font=Font,BackColor=PanelInk,ForeColor=Paper,
   ClientSize=new Size(600,310),StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,
   AutoScaleDimensions=new System.Drawing.SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,MinimumSize=new Size(440,335)};
  var surface=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new Padding(15)};
  foreach(var style in new[]{new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.Percent,100),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize)})surface.RowStyles.Add(style);
  surface.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  var title=new Label{Text="SAVED LISTENING SETUPS",Font=HeaderCaps,ForeColor=Active,AutoSize=true,Margin=new Padding(0,0,0,8)};
  var list=new ListBox{Dock=DockStyle.Fill,BackColor=Surface,ForeColor=Paper,AccessibleName="Saved listening setups",IntegralHeight=false};
  var hint=new Label{AutoSize=true,ForeColor=Dim,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,7,0,7),UseMnemonic=false};
  var name=new TextBox{BorderStyle=BorderStyle.FixedSingle,BackColor=ControlInk,ForeColor=Paper,Width=172,PlaceholderText="Name this setup",MaxLength=60,AccessibleName="Listening setup name",Margin=new Padding(0,6,6,0)};
  var restore=ButtonFor("Restore");var save=ButtonFor("Save current");var delete=ButtonFor("Remove");
  var done=ButtonFor("Close");done.DialogResult=DialogResult.Cancel;
  var actions=SideRow(name,save,restore,delete,done);
  actions.Dock=DockStyle.Top;actions.AutoSize=true;actions.AutoSizeMode=AutoSizeMode.GrowAndShrink;actions.WrapContents=true;
  panel.Controls.Add(surface);
  surface.Controls.Add(title,0,0);surface.Controls.Add(list,0,1);surface.Controls.Add(hint,0,2);surface.Controls.Add(actions,0,3);
  panel.CancelButton=done;
  ListeningSetup? chosen=null;
  ListeningSetup? Selected()=>list.SelectedIndex>=0&&list.SelectedIndex<presets.Count?presets[list.SelectedIndex]:null;
  void Describe(){
   var x=Selected();restore.Enabled=delete.Enabled=x is not null;
   hint.Text=x is null?"Save the current receiver and tuning under a name.":
    $"{ShortReceiverName(x.Receiver)}  ·  {Format(x.Khz)} kHz {x.Mode}  ·  {new[]{"Auto","Narrow","Wide"}[x.Width]} BW";
  }
  void Refresh(int index){
   list.BeginUpdate();list.Items.Clear();list.Items.AddRange(presets.Select(x=>(object)x.Name).ToArray());list.EndUpdate();
   list.SelectedIndex=presets.Count==0?-1:Math.Clamp(index,0,presets.Count-1);
   Describe();
  }
  bool Commit(List<ListeningSetup> updated){
   try{SaveList(Paths(ListeningSetupFile),updated);presets=updated;return true;}
   catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){hint.Text="The setup list could not be saved.";return false;}
  }
  void Open(){
   chosen=Selected();if(chosen is null)return;panel.DialogResult=DialogResult.OK;
  }
  list.SelectedIndexChanged+=(_,_)=>Describe();
  list.DoubleClick+=(_,_)=>Open();
  list.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Open();}};
  restore.Click+=(_,_)=>Open();
  save.Click+=(_,_)=>{
   string label=name.Text.Trim();
   if(label.Length==0){hint.Text="Enter a name before saving.";name.Focus();return;}
   var route=CurrentReceiver();
   string? profileId=radio?.IsWeb==true?radio.ActiveProfileId:null;
   var current=new ListeningSetup(label,route,tuned,activeMode,bandwidth.SelectedIndex,
    IsKnownProfileId(profileId)?profileId:null);
   if(!current.IsValid()){hint.Text="Choose a native receiver and a compatible frequency before saving.";return;}
   var copy=presets.ToList();int index=copy.FindIndex(x=>x.Name.Equals(label,StringComparison.OrdinalIgnoreCase));
   if(index<0&&copy.Count>=80){hint.Text="You can save up to 80 listening setups.";return;}
   if(index>=0){
    if(MessageBox.Show(panel,"Replace the existing setup named “"+label+"”?","Replace setup",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
    copy[index]=current;
   }else{index=copy.Count;copy.Add(current);}
   if(Commit(copy)){Refresh(index);name.Clear();}
  };
  delete.Click+=(_,_)=>{
   if(Selected() is null)return;
   int index=list.SelectedIndex;var copy=presets.ToList();copy.RemoveAt(index);
   if(Commit(copy))Refresh(index);
  };
  Refresh(0);
  if(panel.ShowDialog(this)==DialogResult.OK&&chosen is { } setup)_=RestoreListeningSetup(setup);
 }
 static bool IsKnownProfileId(string? id)=>!string.IsNullOrWhiteSpace(id)&&id!="|";
 async Task RestoreListeningSetup(ListeningSetup setup){
  if(!setup.IsValid()||closing||busy||restoringListeningSetup)return;
  if(capture is not null||radio?.IsRecording==true){PaintState("Stop recording before restoring a listening setup.");return;}
  restoringListeningSetup=true;
  try{
   StopScan();
   var current=CurrentReceiver();
   var receiverChanged=!RxKey(current).Equals(RxKey(setup.Receiver),StringComparison.OrdinalIgnoreCase)||
     current.Protocol!=setup.Receiver.Protocol;
   var dialState=new QuickDial(setup.Khz,setup.Mode);
   if(receiverChanged&&radio is not null)await Disconnect();
   if(closing||IsDisposed)return;
   if(radio?.IsConnected!=true){
    if(radio is not null)await Disconnect();
    if(closing||IsDisposed)return;
    bandwidth.SelectedIndex=setup.Width;
    await ListenAt(setup.Receiver,dialState);
   }
   if(closing||IsDisposed||radio is not { IsConnected:true } receiver)return;
   if(receiver.IsWeb&&IsKnownProfileId(setup.ProfileId)&&receiver.ActiveProfileId!=setup.ProfileId){
    // OpenWebRX lists server-specific profile tokens. Do not switch to a guessed profile.
    var limit=Environment.TickCount64+3500;
    int index=Array.FindIndex(rxProfiles,x=>x.Id==setup.ProfileId);
    while(index<0&&receiver==radio&&!closing&&!IsDisposed&&Environment.TickCount64<limit){
     await Task.Delay(80);
     index=Array.FindIndex(rxProfiles,x=>x.Id==setup.ProfileId);
    }
    if(receiver!=radio||closing||IsDisposed)return;
    if(index<0){PaintState("Saved profile is unavailable. Choose a profile manually to finish restoring.");return;}
    receiver.SelectProfile(rxProfiles[index].Id);
    limit=Environment.TickCount64+4500;
    while(receiver.ActiveProfileId!=setup.ProfileId&&receiver==radio&&!closing&&!IsDisposed&&Environment.TickCount64<limit)
     await Task.Delay(80);
    if(receiver!=radio||closing||IsDisposed)return;
    if(receiver.ActiveProfileId!=setup.ProfileId){PaintState("Receiver did not switch to the saved profile.");return;}
   }
   if(receiver.IsWeb&&(receiver.ProfileSpan<=0||Math.Abs(setup.Khz*1000-receiver.ProfileCenter)>receiver.ProfileSpan/2)){
    PaintState("Saved frequency is outside this receiver's active profile.");return;
   }
   if(receiver.IsWeb&&IsKnownProfileId(setup.ProfileId)){
    int i=Array.FindIndex(rxProfiles,x=>x.Id==setup.ProfileId);if(i>=0&&i<profile.Items.Count)profile.SelectedIndex=i;
   }
   if(!receiver.IsConnected||capture is not null||busy)return;
   bandwidth.SelectedIndex=setup.Width;ApplyDial(dialState);PaintState("Restored listening setup: "+setup.Name);
  }catch(Exception ex) when(ex is IOException or InvalidOperationException or ArgumentException or TimeoutException){
   if(!closing&&!IsDisposed)PaintState("Could not restore setup: "+ex.Message);
  }finally{restoringListeningSetup=false;}
 }
}
