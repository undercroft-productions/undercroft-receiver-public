using System.Globalization;

enum ListingState { ScheduledNow, Upcoming, NotScheduled }
readonly record struct ListingTime(ListingState State,DateTimeOffset? Begins=null) {
 public string Label => State switch {
  ListingState.ScheduledNow=>"Scheduled now",
  ListingState.Upcoming when Begins is { } next=>$"Upcoming {next:ddd HH:mm} UTC",
  _=>"Not scheduled now"
 };
}

static class SchedulePresentation {
 // An upcoming listing means a scheduled start in the next 24 hours.
 public static ListingTime At(Broadcast row,DateTimeOffset now){
  now=now.ToUniversalTime();
  if(row.IsOn(now))return new(ListingState.ScheduledNow);
  if(row.Hours.Length!=9||!int.TryParse(row.Hours[..4],NumberStyles.None,CultureInfo.InvariantCulture,out int s)
     ||s is <0 or >2359||s%100>=60)return new(ListingState.NotScheduled);
  var start=new DateTimeOffset(now.UtcDateTime.Date,TimeSpan.Zero).AddHours(s/100).AddMinutes(s%100);
  if(start<=now)start=start.AddDays(1);
  return row.IsOn(start)?new(ListingState.Upcoming,start):new(ListingState.NotScheduled);
 }
 public static bool TryFrequency(string query,out double khz){
  khz=0;query=query.Trim();
  bool mhz=query.EndsWith("MHz",StringComparison.OrdinalIgnoreCase);
  if(mhz||query.EndsWith("kHz",StringComparison.OrdinalIgnoreCase))query=query[..^3].TrimEnd();
  if(!double.TryParse(query,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out khz)||!double.IsFinite(khz)||khz<=0)return false;
  if(mhz)khz*=1000;
  return double.IsFinite(khz)&&khz<=6_000_000;
 }
 public static string Source(FeedStamp? stamp,string season,bool offline,DateTimeOffset now){
  if(stamp is null)return "Cached listings · age unknown";
  var age=FeedState.Age(stamp,now);
  if(stamp.Key=="Imported")return $"Imported · {age}";
  var warning=stamp.Key!=season?" · previous season":
   !FeedState.Fresh(stamp,season,TimeSpan.FromHours(36),now)?" · stale":"";
  return $"EiBi {stamp.Key.ToUpperInvariant()} · {age}{warning}"+(offline?" · offline cache":"");
 }
}
