partial class ConsoleWindow {
 WrmiProgrammes? wrmiGuide; FeedStamp? wrmiStamp; bool loadingWrmi;
 void ReadWrmiCache(){
  var season=Discovery.Season(DateTime.UtcNow);
  if(ReadFeedCache("wrmi",5_400_000,raw=>WrmiProgrammes.Parse(Convert.FromBase64String(raw)),season) is { } cache && cache.Data.Count>0){
   wrmiGuide=cache.Data;wrmiStamp=cache.Stamp;
  }
 }
 async Task LoadWrmiPrograms(){
  if(loadingWrmi)return;loadingWrmi=true;
  try{
   var bytes=await WrmiProgrammes.Fetch();
   var guide=await Task.Run(()=>WrmiProgrammes.Parse(bytes));
   if(guide.Count==0||IsDisposed||closing)return;
   wrmiGuide=guide;wrmiStamp=new(Discovery.Season(DateTime.UtcNow),DateTimeOffset.UtcNow);
   try{SaveFeed("wrmi",Convert.ToBase64String(bytes),wrmiStamp);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
   RenderSchedule();
  }catch(Exception ex) when(ex is IOException or InvalidDataException or HttpRequestException or OperationCanceledException or System.Xml.XmlException){}
  finally{loadingWrmi=false;}
 }
 record ProgrammeInfo(string? Title,string Detail);
 ProgrammeInfo? Programme(Broadcast b){
  if(b.Khz!=Math.Truncate(b.Khz))return null;
  var now=DateTimeOffset.UtcNow;
  if(!b.IsOn(now))return null;
  string name=b.Name.Trim();
  if((name.Equals("WBCQ",StringComparison.OrdinalIgnoreCase)||name.StartsWith("WBCQ ",StringComparison.OrdinalIgnoreCase))&&
     wbcqGuide is not null&&FeedState.Fresh(wbcqStamp,WbcqFeedKey,TimeSpan.FromHours(36),now)){
   var hit=wbcqGuide.At((int)b.Khz,now);
   if(hit is not null)return new(hit.Title,hit.Ambiguous?"WBCQ guide · overlapping listings":"WBCQ official schedule");
  }
  if(wrmiGuide is null||wrmiStamp?.Key!=Discovery.Season(now.UtcDateTime)||!name.StartsWith("WRMI",StringComparison.OrdinalIgnoreCase))return null;
  var w=wrmiGuide.Find((int)b.Khz,now);
  return w is null?null:new(w.Title,w.Title is null?$"WRMI SYSTEM {w.System} · title not listed":$"WRMI SYSTEM {w.System} schedule");
 }
}
