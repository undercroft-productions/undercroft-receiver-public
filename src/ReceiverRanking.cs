static class ReceiverSuggestions {
 internal record Suggestion(ReceiverEntry Receiver,string Reason,ReceiverEntry? Alternate=null,string AlternateReason="");
 static string Key(ReceiverEntry r)=>r.Address.TrimEnd('/');
 public static List<ReceiverEntry> Favorites(IEnumerable<ReceiverEntry> receivers,IEnumerable<string> pins){
  var byAddress=receivers.Where(r=>Discovery.Validate(r.Address,out _))
   .GroupBy(Key,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
  return pins.Select(x=>x.TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).Where(byAddress.ContainsKey)
   .Select(x=>byAddress[x]).ToList();
 }
 static readonly string[] Aero={"New York Radio","Gander Radio","Iceland Radio","Bodo Radio","Bodø Radio","Santa Maria Radio","San Francisco Radio","Piarco Radio","Shanwick Radio"};
 public static string Mode(Broadcast b){
  var name=b.Name.Trim();
  return b.Khz>=2800&&Aero.Any(a=>name.Equals(a,StringComparison.OrdinalIgnoreCase)||name.StartsWith(a+" ",StringComparison.OrdinalIgnoreCase))?"USB":"AM";
 }
 internal static Transmitter? VerifiedSite(Broadcast b){
  string n=b.Name.Trim();
  if((n.Equals("WWVH",StringComparison.OrdinalIgnoreCase)||n.StartsWith("WWVH ",StringComparison.OrdinalIgnoreCase))&&b.Khz is 2500 or 5000 or 10000 or 15000)
   return new("WWVH · Kauaʻi",21.99056,-159.76667,"NIST");
  if(n.Equals("New York Radio",StringComparison.OrdinalIgnoreCase)){
   if(b.Khz==8933&&(b.Target.Equals("NAO",StringComparison.OrdinalIgnoreCase)||b.Target.Equals("NAm",StringComparison.OrdinalIgnoreCase)))
    return new("Riverhead, NY",40.881111,-72.647778,"ICAO");
  }
  if(n.StartsWith("New York Radio",StringComparison.OrdinalIgnoreCase)&&b.Khz is 3485 or 6604 or 10051 or 13270)
   return new("Barnegat, NJ",39.76,-74.23,"ICAO · approximate");
  if(n.StartsWith("Santa Maria Radio",StringComparison.OrdinalIgnoreCase)&&b.Khz==8906)
   return new("Cabrestantes, Azores",36.99556,-25.17056,"ICAO");
  if((n.Equals("WRMI",StringComparison.OrdinalIgnoreCase)||n.StartsWith("WRMI ",StringComparison.OrdinalIgnoreCase)||n.StartsWith("WRMI-",StringComparison.OrdinalIgnoreCase))&&b.Khz is 5950 or 9395 or 15770)
   return new("Okeechobee, FL",27.46667,-80.93333,"WRMI / HFCC");
  return null;
 }
 static double Miles(ReceiverEntry r,double lat,double lon)=>Discovery.Distance(lat,lon,r.Lat!.Value,r.Lon!.Value);
 internal static bool Hawaii(double lat,double lon)=>lat is >=18 and <=23&&lon is >=-161 and <=-154;
 static bool HawaiianListing(Broadcast b)=>b.Country.Trim().Equals("HWA",StringComparison.OrdinalIgnoreCase)||
  b.Name.Trim().Equals("Radio Hawaii",StringComparison.OrdinalIgnoreCase)||b.Name.StartsWith("WWVH",StringComparison.OrdinalIgnoreCase);
 internal static bool ListeningBroadcast(Broadcast b){
  if(Mode(b)!="AM")return false;
  var n=b.Name.ToUpperInvariant();
  if(new[]{"VOLMET","UNID","HFDL","NAVTEX","WEFAX","WEATHERFAX","RTTY","UTILITY","MILITARY"," NUMBERS","STANAG"," COAST GUARD"}.Any(x=>n.Contains(x,StringComparison.Ordinal)))return false;
  return b.Khz is (>=2300 and <=2610) or (>=3200 and <=3400) or (>=3900 and <=4000) or (>=4750 and <=5060) or
   (>=5800 and <=6300) or (>=7200 and <=7600) or (>=9300 and <=10000) or (>=11500 and <=12200) or
   (>=13500 and <=13900) or (>=15000 and <=15900) or (>=17400 and <=18000) or (>=18890 and <=19020) or
   (>=21450 and <=21900) or (>=25600 and <=26100);
 }
 static double? Direction(ReceiverEntry r){
  var n=r.Name.ToUpperInvariant();
  if(n.Contains("EUROPE V BEAM"))return 50;
  if(n.Contains("NORTHEAST BEVERAGE"))return 45;
  if(n.Contains("SOUTH BEVERAGE"))return 180;
  if(n.Contains("KFS")&&n.Contains("SOUTHWEST"))return 222;
  if(n.Contains("KFS")&&n.Contains("SOUTHEAST"))return 135;
  if(n.Contains("KFS")&&n.Contains("NORTHWEST"))return 278;
  return null;
 }
 static double Bearing(double lat,double lon,double y,double x){
  double rad=Math.PI/180,a=lat*rad,b=y*rad,dlon=(x-lon)*rad;
  return (Math.Atan2(Math.Sin(dlon)*Math.Cos(b),Math.Cos(a)*Math.Sin(b)-Math.Sin(a)*Math.Cos(b)*Math.Cos(dlon))/rad+360)%360;
 }
 static double Difference(double a,double b)=>Math.Abs(((a-b+540)%360)-180);
 static double AntennaCost(ReceiverEntry rx,Transmitter? tx){
  if(Direction(rx) is not {} dir)return 0;
  if(tx is null)return 180;
  var diff=Difference(dir,Bearing(rx.Lat!.Value,rx.Lon!.Value,tx.Lat,tx.Lon));
  return diff<=55?-45:diff<=85?70:450;
 }
 static bool KfsSouthwest(ReceiverEntry r)=>r.Name.Contains("KFS",StringComparison.OrdinalIgnoreCase)&&Direction(r)==222;
 public static Suggestion? For(Broadcast b,IEnumerable<ReceiverEntry> receivers,IEnumerable<string> pins,Hfcc? hfcc=null){
  if(!double.IsFinite(b.Khz)||b.Khz<10||b.Khz>30_000)return null;
  var starred=new HashSet<string>(pins.Select(s=>s.TrimEnd('/')),StringComparer.OrdinalIgnoreCase);
  var pool=receivers.Where(r=>r.Protocol=="KiwiSDR"&&r.Lat is >=-90 and <=90&&r.Lon is >=-180 and <=180&&Discovery.Validate(r.Address,out _))
   .DistinctBy(Key,StringComparer.OrdinalIgnoreCase).ToArray();
  if(pool.Length==0)return null;
  var (coordinated,ambiguous)=hfcc?.Match(b)??(null,false);
  var site=VerifiedSite(b)??coordinated;
  var targets=b.Target.Split(new[]{'/',' ',','},StringSplitOptions.RemoveEmptyEntries).Select(Region).Where(t=>t.HasValue).Select(t=>t!.Value).Distinct().ToArray();
  if(targets.Length==0&&b.Target.Equals("NAO",StringComparison.OrdinalIgnoreCase))targets=new[]{(43.5,-60.0,"North Atlantic target")};
  double Bonus(ReceiverEntry rx)=>starred.Contains(Key(rx))?12:0;
  double TargetCost(ReceiverEntry rx)=>targets.Length==0?double.PositiveInfinity:
   targets.Min(t=>Miles(rx,t.lat,t.lon))+AntennaCost(rx,site)-Bonus(rx);
  bool Different(ReceiverEntry a,ReceiverEntry z)=>Miles(a,z.Lat!.Value,z.Lon!.Value)>=100;
  if(site is not null&&Hawaii(site.Lat,site.Lon)||site is null&&HawaiianListing(b)){
   var origin=site??new("Hawaiʻi area",21.4,-157.9,"location estimate");
   var island=pool.Where(rx=>Hawaii(rx.Lat!.Value,rx.Lon!.Value)).OrderBy(rx=>Miles(rx,origin.Lat,origin.Lon)-Bonus(rx)).FirstOrDefault();
   var beams=pool.FirstOrDefault(KfsSouthwest);
   if(island is not null)return new(island,$"Island receiver · about {Miles(island,origin.Lat,origin.Lon):0} mi from {origin.Name}",beams,"California antenna aimed toward Hawaiʻi");
   if(beams is not null)return new(beams,"No island receiver listed · California antenna aimed toward Hawaiʻi");
   return null;
  }
  if(site is not null){
   var ranked=pool.Select(rx=>(Rx:rx,Distance:Miles(rx,site.Lat,site.Lon))).
    OrderBy(x=>Math.Floor(x.Distance/20)).ThenBy(x=>AntennaCost(x.Rx,site)+x.Distance-Bonus(x.Rx)).ThenBy(x=>x.Rx.Name).ToArray();
   var closest=ranked[0];
   var target=targets.Length==0?null:ranked.Where(x=>x.Distance>=140&&x.Distance<=5600&&AntennaCost(x.Rx,site)<300)
    .Select(x=>x.Rx).OrderBy(TargetCost).FirstOrDefault();
   // Shortwave broadcasts often skip over the nearest sites; start in the intended coverage when possible.
   if(Mode(b)=="AM"&&target is not null&&Different(target,closest.Rx)){
    string region=targets.OrderBy(t=>Miles(target,t.lat,t.lon)).First().name;
    return new(target,$"{region} · from {site.Name}",closest.Rx,$"{closest.Distance:0} mi from {site.Name} · {site.Source}");
   }
   var remote=ranked.Where(x=>Different(x.Rx,closest.Rx)&&AntennaCost(x.Rx,site)<300).ToArray();
   var second=(targets.Length>0?remote.OrderBy(x=>TargetCost(x.Rx)):remote.OrderBy(x=>Math.Abs(x.Distance-480))).FirstOrDefault();
   return new(closest.Rx,$"Near {site.Name} · {closest.Distance:0} mi · {site.Source}",second.Rx,"Different location · another path");
  }
  if(targets.Length==0||b.Target.Trim().ToUpperInvariant() is "NAM" or "USA" or "ENA" or "ENAM")return null;
  var best=pool.OrderBy(TargetCost).First();
  var targetName=targets.OrderBy(t=>Miles(best,t.lat,t.lon)).First().name;
  var alternate=pool.Where(rx=>Different(rx,best)&&Direction(rx) is null).OrderBy(TargetCost).FirstOrDefault();
  return new(best,(ambiguous?"Multiple transmitter sites":"Transmitter site unverified")+$" · {targetName}",alternate,"Different location within the target region estimate");
 }
 static (double lat,double lon,string name)? Region(string code)=>code.ToLowerInvariant() switch{
  "nam" or "ena" or "usa" or "enam" =>(39.29,-76.61,"North American target"),
  "cna" or "cnam" or "can" =>(45,-85,"Central North American target"),
  "wna" or "wnam" =>(39,-119,"Western North American target"),
  "cam" or "car" =>(19,-83,"Central America / Caribbean target"),
  "sam" or "esam" =>(-15,-51,"South American target"),
  "wsam" =>(-15,-74,"Western South American target"),
  "eu" or "weu" =>(49,8,"European target"),
  "neu" =>(58,16,"Northern European target"),
  "eeu" =>(50,21,"Eastern European target"),
  "seu" =>(42,15,"Southern European target"),
  "af" or "waf" =>(9,-2,"African target"),
  "naf" =>(30,18,"Northern African target"),
  "saf" =>(-26,26,"Southern African target"),
  "eaf" =>(1,36,"Eastern African target"),
  "me" =>(33,43,"Middle Eastern target"),
  "sas" =>(23,80,"South Asian target"),
  "eas" or "fe" =>(35,136,"East Asian target"),
  "seas" =>(13,105,"Southeast Asian target"),
  "oc" or "au" =>(-28,146,"Oceania target"),
  "nz" =>(-41,173,"New Zealand target"),
  _=>null
 };
}
