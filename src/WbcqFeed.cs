partial class ConsoleWindow {
 WbcqGuide? wbcqGuide; FeedStamp? wbcqStamp; bool loadingWbcq;
 const string WbcqFeedKey="wbcq-public-guide-v1";
 void ReadWbcqCache(){
  if(ReadFeedCache("wbcq",6_000_000,WbcqGuide.Parse,WbcqFeedKey) is { } cache && cache.Data.Count>0){
   wbcqGuide=cache.Data;wbcqStamp=cache.Stamp;
  }
 }
 async Task LoadWbcqPrograms(){
  if(loadingWbcq)return;
  loadingWbcq=true;
  try{
   string html=await Discovery.Fetch(WbcqGuide.Url,latin1:true);
   var parsed=await Task.Run(()=>WbcqGuide.Parse(html));
   if(parsed.Count==0||IsDisposed||closing)return;
   wbcqGuide=parsed;wbcqStamp=new(WbcqFeedKey,DateTimeOffset.UtcNow);
   try{SaveFeed("wbcq",html,wbcqStamp);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
   RenderSchedule();
  }catch(Exception e) when(e is IOException or HttpRequestException or OperationCanceledException or System.Text.RegularExpressions.RegexMatchTimeoutException){}
  finally{loadingWbcq=false;}
 }
}
