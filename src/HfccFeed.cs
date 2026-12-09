partial class ConsoleWindow {
 Hfcc? hfcc;
 FeedStamp? hfccStamp;
 bool loadingHfcc;
 void ReadHfccCache(){
  var season=Discovery.Season(DateTime.UtcNow);
  if(ReadFeedCache("hfcc",5_400_000,raw=>Hfcc.Read(Convert.FromBase64String(raw),season),season) is { } cache){
   hfcc=cache.Data;hfccStamp=cache.Stamp;
  }
 }
 async Task LoadHfcc(){
  if(loadingHfcc)return;loadingHfcc=true;ShowRecommendation();
  string season=Discovery.Season(DateTime.UtcNow);
  try{
   var bytes=await Hfcc.Fetch(season);
   var parsed=await Task.Run(()=>Hfcc.Read(bytes,season));
   if(parsed.ScheduleCount<100||parsed.SiteCount<10)throw new InvalidDataException("HFCC data contained too few sites.");
   if(IsDisposed||closing)return;
   hfcc=parsed;hfccStamp=new(season,DateTimeOffset.UtcNow);
   try{SaveFeed("hfcc",Convert.ToBase64String(bytes),hfccStamp);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
  }catch(Exception e) when(e is IOException or InvalidDataException or HttpRequestException or OperationCanceledException or UnauthorizedAccessException){}
  finally{loadingHfcc=false;if(!IsDisposed&&!closing)ShowRecommendation();}
 }
}
