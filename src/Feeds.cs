using System.Text.Json;

partial class ConsoleWindow {
 static readonly string RxKeyVersion="receiverbook-v1";
 FeedStamp? rxStamp, scheduleStamp;
 bool hasDirectory, dataStarting, autoLists;
 string? directoryIssue,scheduleIssue;
 int lastScheduleMinute=-1;
 readonly ComboBox onAirFilter=new PanelCombo();

 void LoadFeedCache(){
  ReadHfccCache();ReadWrmiCache();ReadWbcqCache();
  autoLists=ReadList<bool>(Paths("auto-feeds.json")).FirstOrDefault();
  if(ReadFeedCache("directory",9_000_000,Discovery.ParseDirectory) is { } receivers){
   directory=receivers.Data;hasDirectory=true;rxStamp=receivers.Stamp;
  }
  if(ReadFeedCache("schedule",9_000_000,Discovery.ParseSchedule) is { } schedule && schedule.Data.Count>0){
   schedules=schedule.Data;scheduleStamp=schedule.Stamp;
  }
 }
 // Cache content is optional and may have been interrupted, replaced or left by an older build.
 (T Data,FeedStamp? Stamp)? ReadFeedCache<T>(string name,int maxBytes,Func<string,T> parse,string? expectedKey=null) where T:class {
  try{
   var stamp=ReadStamp(name);
   if(expectedKey is not null && stamp?.Key!=expectedKey)return null;
   var file=new FileInfo(Paths(name+".cache"));
   if(!file.Exists||file.Length>maxBytes)return null;
   return (parse(File.ReadAllText(file.FullName)),stamp);
  }catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException
    or JsonException or System.Xml.XmlException or System.Text.RegularExpressions.RegexMatchTimeoutException){return null;}
 }
 FeedStamp? ReadStamp(string key)=>ReadList<FeedStamp>(Paths(key+".stamp")).FirstOrDefault();
 void SaveFeed(string name,string raw,FeedStamp stamp){
  Directory.CreateDirectory(Data);
  string path=Paths(name+".cache");
  File.WriteAllText(path+".tmp",raw);
  File.Move(path+".tmp",path,true);
  SaveList(Paths(name+".stamp"),new List<FeedStamp>{stamp});
 }
 async Task StartFeeds(){
  if(!autoLists||dataStarting||IsDisposed||closing)return;
  dataStarting=true;
  try{
   var now=DateTimeOffset.UtcNow;
   var tasks=new List<Task>();
   if(!hasDirectory||!FeedState.Fresh(rxStamp,RxKeyVersion,TimeSpan.FromHours(12),now))tasks.Add(LoadDirectory(focusScope:false));
   var season=Discovery.Season(now.UtcDateTime);
   if(schedules.Count==0||(!FeedState.Fresh(scheduleStamp,season,TimeSpan.FromHours(24),now)&&scheduleStamp?.Key!="Imported"))
    tasks.Add(LoadSchedule());
   if(hfcc is null||!FeedState.Fresh(hfccStamp,season,TimeSpan.FromHours(24),now))tasks.Add(LoadHfcc());
   if(wrmiGuide is null||!FeedState.Fresh(wrmiStamp,season,TimeSpan.FromHours(6),now))tasks.Add(LoadWrmiPrograms());
   if(wbcqGuide is null||!FeedState.Fresh(wbcqStamp,WbcqFeedKey,TimeSpan.FromHours(6),now))tasks.Add(LoadWbcqPrograms());
   await Task.WhenAll(tasks);
  }finally{dataStarting=false;}
 }
 string DirectoryMeta(int count){
  if(loadingDirectory)return $"Refreshing · {count:N0} shown";
  if(directoryIssue is not null)return hasDirectory?$"{count:N0} shown · offline cache":"Directory unavailable · using starter receivers";
  return hasDirectory?$"{count:N0} shown · Receiverbook · {FeedState.Age(rxStamp,DateTimeOffset.UtcNow)}":$"{count:N0} shown · built-in receivers";
 }
 string ScheduleMeta(int count){
  if(loadingSchedules)return schedules.Count>0?$"{count:N0} shown · updating":"Downloading the current EiBi schedule…";
  if(schedules.Count==0)return scheduleIssue is null?"Load the schedule with Update or Import.":"Schedule unavailable · use Update or Import";
  var now=DateTimeOffset.UtcNow;
  return $"{count:N0} listings · {SchedulePresentation.Source(scheduleStamp,Discovery.Season(now.UtcDateTime),scheduleIssue is not null,now)}";
 }
 static bool RelevantTarget(Broadcast b)=>FeedState.NorthAmerica(b.Target);
 int StationRank(Broadcast b){
  if(findStation.Text.Trim().Length>0)return 0;
  if(RelevantTarget(b)&&ReceiverSuggestions.ListeningBroadcast(b)&&b.Country=="USA")return 0;
  if(RelevantTarget(b)&&ReceiverSuggestions.ListeningBroadcast(b))return 1;
  if(b.Language.Equals("E",StringComparison.OrdinalIgnoreCase)||b.Language.Equals("S",StringComparison.OrdinalIgnoreCase))return 2;
  return 3;
 }
 bool MatchStationFilter(Broadcast b)=>onAirFilter.SelectedIndex switch{
  1=>RelevantTarget(b)&&ReceiverSuggestions.ListeningBroadcast(b),2=>b.Language.Equals("E",StringComparison.OrdinalIgnoreCase),3=>b.Language.Equals("S",StringComparison.OrdinalIgnoreCase),4=>ReceiverSuggestions.Mode(b)=="USB",5=>ReceiverSuggestions.ListeningBroadcast(b),_=>true
 };
 void ScheduleTick(){
  if(side.SelectedIndex<0||loadingSchedules)return;
  var page=side.SelectedTab?.Text;
  if(page is not ("On Air" or "Presets"))return;
  var now=DateTime.UtcNow;int m=now.Hour*60+now.Minute;
  if(m==lastScheduleMinute)return;lastScheduleMinute=m;
  if(page=="On Air")RenderSchedule();else RefreshPresetSchedule(new DateTimeOffset(now));
 }
 void ShowFeedOptions(){
  using var f=new Form{Text="Undercroft · data settings",ClientSize=new Size(455,172),BackColor=Ink,ForeColor=Paper,Font=Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
  var toggle=new CheckBox{Text="Load receiver and schedule data automatically",Checked=autoLists,AutoSize=true,Location=new Point(19,24)};
  var note=new Label{Text="Uses Receiverbook, EiBi, HFCC, WRMI, and WBCQ. Off means manual\nrefresh, cached data, and local presets still work.",AutoSize=true,ForeColor=Dim,Location=new Point(20,57)};
  var ok=ButtonFor("Save");ok.DialogResult=DialogResult.OK;ok.Location=new Point(349,119);
  f.Controls.AddRange(new Control[]{toggle,note,ok});f.AcceptButton=ok;
  if(f.ShowDialog(this)!=DialogResult.OK)return;
  autoLists=toggle.Checked;
  try{SaveList(Paths("auto-feeds.json"),new List<bool>{autoLists});}
  catch(Exception ex){PaintState("Could not save data settings: "+ex.Message);}
  if(autoLists)_=StartFeeds();
 }
}
