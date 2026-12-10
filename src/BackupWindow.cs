using System.Text.Json;

partial class ConsoleWindow {
 void ShowBackupRestore(){
  if(closing||busy||capture is not null){PaintState("Finish connecting or recording before using backups.");return;}
  using var panel=new Form{Text="Undercroft Receiver · Backup & restore",Font=Font,BackColor=PanelInk,ForeColor=Paper,
   AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,
   StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(546,254),MinimumSize=new Size(460,260),
   ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false};
  var container=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(17)};
  container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  for(int i=0;i<5;i++)container.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));
  panel.Controls.Add(container);
  var heading=new Label{Text="PORTABLE RECEIVER BACKUP",ForeColor=Active,Font=HeaderCaps,AutoSize=true,Margin=new Padding(0,0,0,6)};
  var intro=new Label{Text="Save your settings, favorites, listening setups, and logbook together.",ForeColor=Paper,AutoSize=true,Margin=new Padding(0,4,0,8)};
  var wavs=new CheckBox{Text="Include my Airchecks (WAV recordings)",ForeColor=Paper,AutoSize=true,Margin=new Padding(0,0,0,8)};
  var statusLine=new Label{Text="Backups are not encrypted. Keep them somewhere private.",ForeColor=Dim,Dock=DockStyle.Fill,AutoEllipsis=true};
  var save=ButtonFor("Export backup…");var restore=ButtonFor("Restore backup…");var close=ButtonFor("Close");
  close.DialogResult=DialogResult.Cancel;panel.CancelButton=close;
  var row=SideRow(save,restore,close);row.AutoSize=true;row.WrapContents=true;
  container.Controls.Add(heading,0,0);container.Controls.Add(intro,0,1);container.Controls.Add(wavs,0,2);container.Controls.Add(statusLine,0,3);container.Controls.Add(row,0,4);
  bool working=false,reopen=false;
  panel.FormClosing+=(_,e)=>{if(working)e.Cancel=true;};
  void Work(bool active){working=active;save.Enabled=restore.Enabled=close.Enabled=wavs.Enabled=!active;}
  save.Click+=async(_,_)=>{
   using var choose=new SaveFileDialog{Filter="Undercroft backup (*.ucrbackup)|*.ucrbackup",
    DefaultExt="ucrbackup",AddExtension=true,OverwritePrompt=true,FileName=$"Undercroft-{DateTime.Today:yyyy-MM-dd}.ucrbackup"};
   if(choose.ShowDialog(panel)!=DialogResult.OK)return;
   if(radio?.IsRecording==true||capture is not null){statusLine.Text="Stop recording before exporting a backup.";return;}
   Persist();
   bool include=wavs.Checked;
   Work(true);statusLine.Text="Creating backup…";
   try{
    var result=await Task.Run(()=>DeskBackup.Export(choose.FileName,Data,Tapes,include,
     (file,bytes,rewrites)=>NormalizeBackup(file,bytes,rewrites,export:true)));
    statusLine.Text=$"Backup created: {result.StateFiles} state files, {result.Recordings} airchecks.";
   }catch(Exception ex) when(BackupError(ex)){statusLine.Text="Backup could not be created: "+ex.Message;}
   finally{Work(false);}
  };
  restore.Click+=async(_,_)=>{
   using var choose=new OpenFileDialog{Filter="Undercroft backup (*.ucrbackup)|*.ucrbackup",CheckFileExists=true,Multiselect=false};
   if(choose.ShowDialog(panel)!=DialogResult.OK)return;
   if(radio is not null||busy||capture is not null){statusLine.Text="Disconnect from the receiver before restoring.";return;}
   Work(true);statusLine.Text="Inspecting backup…";
   try{
    var info=await Task.Run(()=>DeskBackup.Inspect(choose.FileName));
    var answer=MessageBox.Show(panel,
     $"Replace the included local settings and logbook with this backup? ({info.StateFiles} state files, {info.Recordings} airchecks.) Existing WAVs will not be overwritten. The app will close on success; reopen it to load restored settings.",
     "Confirm backup restore",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
    if(answer!=DialogResult.Yes){statusLine.Text="No files changed.";return;}
    // Keep the app modal while its settings are staged and replaced. Do not flush in-memory settings over the restored files.
    statusLine.Text="Restoring backup…";
    var restored=await Task.Run(()=>DeskBackup.Restore(choose.FileName,Data,Tapes,
     (file,bytes,rewrites)=>NormalizeBackup(file,bytes,rewrites,export:false)));
    MessageBox.Show(panel,$"Restored {restored.StateFiles} state files and {restored.Recordings} airchecks. Reopen Undercroft to use them.",
     "Backup restored",MessageBoxButtons.OK,MessageBoxIcon.Information);
    reopen=true;
   }catch(Exception ex) when(BackupError(ex)){statusLine.Text="Restore did not complete: "+ex.Message;}
   finally{Work(false);if(reopen)panel.Close();}
  };
  panel.ShowDialog(this);
  if(reopen){weatherRequest?.Cancel();allowClose=true;Close();}
 }
 static bool BackupError(Exception ex)=>ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException;
 static bool BackupString(string? s,int max=4096)=>s is not null&&s.Length<=max;
 static bool BackupMode(string? m)=>m is "AM" or "USB" or "LSB" or "CW" or "NFM" or "WFM";
 static bool BackupFrequency(double f)=>double.IsFinite(f)&&f is >=1 and <=6_000_000;
 static bool BackupReceiver(ReceiverEntry? r)=>r is not null&&BackupString(r.Name)&&BackupString(r.Place)&&BackupString(r.Address)&&
  (r.Protocol is ("KiwiSDR" or "OpenWebRX" or "WebSDR")||ReceiverCapabilities.IsPreview(r.Protocol))&&ReceiverCapabilities.TryAddress(r.Protocol,r.Address,out _)&&
  (r.Lat is null||r.Lat.Value is >=-90 and <=90)&&(r.Lon is null||r.Lon.Value is >=-180 and <=180);
 static byte[] NormalizeBackup(string file,byte[] bytes,IReadOnlyDictionary<string,string> waveMap,bool export){
  T Read<T>()=>JsonSerializer.Deserialize<T>(bytes) is { } item?item:throw new InvalidDataException("A receiver settings file is empty.");
  static bool All<T>(List<T> source,Func<T,bool> check,int count)=>source.Count<=count&&source.All(check);
  bool valid;
  switch(file){
   case "console.json":
    var pref=Read<Preferences>();
    valid=BackupString(pref.Receiver)&&ReceiverCapabilities.TryAddress(pref.Route?.Protocol??"KiwiSDR",pref.Receiver,out _)&&BackupMode(pref.Mode)&&BackupFrequency(pref.Khz)&&
      pref.Volume is >=0 and <=100&&(pref.Route is null||BackupReceiver(pref.Route))&&pref.Favorites is not null&&
      All(pref.Favorites,p=>p is not null&&BackupString(p.Name)&&BackupFrequency(p.Khz)&&BackupMode(p.Mode),5000);
    break;
   case "desk-settings.json":
    var desk=Read<DeskPreferences>();
    valid=desk.Place is null||UsableWeatherPlace(desk.Place);break;
   case "listening-setups.json":
    valid=All(Read<List<ListeningSetup>>(),x=>x is not null&&BackupReceiver(x.Receiver)&&x.IsValid(),80);break;
   case "logbook.json":
    var rows=Read<List<LogEntry>>();
    if(!All(rows,l=>l is not null&&BackupFrequency(l.Khz)&&BackupMode(l.Mode)&&BackupString(l.Receiver)&&BackupString(l.Note,65536),2000))
     throw new InvalidDataException("The logbook has unsupported entries.");
    string? Remap(string? path){
     if(string.IsNullOrEmpty(path))return null;
     string key=path;
     if(export){
      try{
       if(!Path.IsPathFullyQualified(path))return null;
       var full=Path.GetFullPath(path);
       if(!string.Equals(Path.GetDirectoryName(full),Path.GetFullPath(Tapes),StringComparison.OrdinalIgnoreCase))return null;
       key=Path.GetFileName(full);
      }catch(ArgumentException){return null;}catch(NotSupportedException){return null;}
     }
     return waveMap.TryGetValue(key,out var local)?local:null;
    }
    return JsonSerializer.SerializeToUtf8Bytes(rows.Select(l=>l with{Wav=Remap(l.Wav)}));
   case "pinned-receivers.json":
    valid=All(Read<List<string>>(),p=>BackupString(p)&&ReceiverCapabilities.TryAddress("SDRconnect",p,out _),5000);break;
   case "receivers.json":case "recent-receivers.json":
    valid=All(Read<List<ReceiverEntry>>(),BackupReceiver,5000);break;
   case "recent-dials.json":
    valid=All(Read<List<QuickDial>>(),x=>x is not null&&BackupFrequency(x.Khz)&&BackupMode(x.Mode),500);break;
   case "scan.json":
    valid=All(Read<List<double>>(),x=>x is >=-120 and <=-45,1);break;
   case "auto-feeds.json":
    valid=Read<List<bool>>().Count<=1;break;
   default:valid=false;break;
  }
  if(!valid)throw new InvalidDataException("Backup data for "+file+" is not valid for this version.");
  return bytes;
 }
}
