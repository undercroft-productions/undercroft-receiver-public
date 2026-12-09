record FeedStamp(string Key,DateTimeOffset CheckedAt);
static class FeedState {
 public static bool NorthAmerica(string target)=>target.Contains("NAm",StringComparison.OrdinalIgnoreCase)||
  target.Trim().ToUpperInvariant() is "ENA" or "WNA" or "CNA" or "USA" or "CAN" or "CAM";
 public static bool Fresh(FeedStamp? stamp,string key,TimeSpan ttl,DateTimeOffset now)=>
  stamp is not null&&stamp.Key==key&&now>=stamp.CheckedAt&&now-stamp.CheckedAt<ttl;
 public static string Age(FeedStamp? stamp,DateTimeOffset now){
  if(stamp is null)return "cached";
  var age=now-stamp.CheckedAt;
  if(age<TimeSpan.Zero)return "cached";
  if(age.TotalMinutes<2)return "just updated";
  if(age.TotalHours<1)return $"{(int)age.TotalMinutes}m ago";
  if(age.TotalDays<1)return $"{(int)age.TotalHours}h ago";
  return $"{(int)age.TotalDays}d ago";
 }
}
