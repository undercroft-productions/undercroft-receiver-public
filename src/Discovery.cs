using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

record ReceiverEntry(string Name,string Address,string Protocol,string Place,double? Lat=null,double? Lon=null){
 [System.Text.Json.Serialization.JsonIgnore]
 public double Distance=>Lat is double lat&&Lon is double lon?Discovery.Distance(39.29,-76.61,lat,lon):double.PositiveInfinity;
 public override string ToString()=>Name;
}
record LogEntry(DateTimeOffset Utc,double Khz,string Mode,string Receiver,string Note,string? Wav=null);
record Broadcast(double Khz,string Hours,string Days,string Country,string Name,string Language,string Target,string From="",string Until="",string SiteCode=""){
 public bool IsOn(DateTimeOffset now)=>Discovery.IsOn(this,now.UtcDateTime);
}
static class Discovery {
 static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(15)};
 public const string DirectoryUrl="https://www.receiverbook.de/map";
 public static readonly ReceiverEntry[] Local=Catalog.Featured;
 public static bool Validate(string input,out Uri uri){
  uri=null!;
  if(string.IsNullOrWhiteSpace(input))return false;
  if(!Uri.TryCreate(input.Contains("://")?input:"http://"+input,UriKind.Absolute,out var u)||u.Scheme is not ("http" or "https")||string.IsNullOrEmpty(u.Host)||u.UserInfo.Length>0)return false;
  uri=u;return true;
 }
 public static async Task<string> Fetch(string url,bool latin1=false){
  using var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead);
  response.EnsureSuccessStatusCode();
  using var source=await response.Content.ReadAsStreamAsync();
  using var sink=new MemoryStream();
  byte[] b=new byte[16384]; using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
  int n;
  while((n=await source.ReadAsync(b,stop.Token))>0){
   if(sink.Length+n>3_000_000)throw new IOException("Directory or schedule is too large.");
   sink.Write(b,0,n);
  }
  return (latin1?System.Text.Encoding.Latin1:System.Text.Encoding.UTF8).GetString(sink.ToArray());
 }
 static string Clean(string v)=>Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(v,@"<[^>]*>"," ")) ,@"\s+"," ").Trim();
 public static List<ReceiverEntry> ParseDirectory(string html){
  var marker=Regex.Match(html,@"var\s+receivers\s*=\s*(\[.*?\]);",RegexOptions.Singleline,TimeSpan.FromSeconds(2));
  if(!marker.Success)throw new InvalidDataException("Receiverbook did not return its receiver list.");
  using var json=JsonDocument.Parse(marker.Groups[1].Value);
  var rows=new List<ReceiverEntry>(Local);
  foreach(var site in json.RootElement.EnumerateArray()){
   if(site.ValueKind!=JsonValueKind.Object||!site.TryGetProperty("receivers",out var receivers)||receivers.ValueKind!=JsonValueKind.Array)continue;
   string place=site.TryGetProperty("label",out var label)?Clean(label.ToString()):"";
   double? lat=null,lon=null;
   if(site.TryGetProperty("location",out var loc)&&loc.ValueKind==JsonValueKind.Object&&loc.TryGetProperty("coordinates",out var coords)&&coords.ValueKind==JsonValueKind.Array&&coords.GetArrayLength()>=2){
    if(coords[0].ValueKind==JsonValueKind.Number&&coords[1].ValueKind==JsonValueKind.Number
      &&coords[0].TryGetDouble(out var x)&&coords[1].TryGetDouble(out var y)&&x is >=-180 and <=180&&y is >=-90 and <=90){lon=x;lat=y;}
   }
   foreach(var rx in receivers.EnumerateArray()){
    if(rx.ValueKind!=JsonValueKind.Object||!rx.TryGetProperty("url",out var url)||url.ValueKind!=JsonValueKind.String||!Validate(url.GetString()!,out var u))continue;
    string type=rx.TryGetProperty("type",out var t)?t.ToString():"";
    if(type is not ("KiwiSDR" or "OpenWebRX" or "WebSDR"))continue;
    string name=rx.TryGetProperty("label",out var n)?Clean(n.ToString()):u.Authority;
    rows.Add(new(name,u.ToString(),type,place,lat,lon));
   }
  }
  return rows.GroupBy(v=>v.Address.TrimEnd('/'),StringComparer.OrdinalIgnoreCase).Select(v=>v.First()).ToList();
 }
 public static double Distance(double lat,double lon,double y,double x){
  const double r=Math.PI/180;
  double a=Math.Pow(Math.Sin((y-lat)*r/2),2)+Math.Cos(lat*r)*Math.Cos(y*r)*Math.Pow(Math.Sin((x-lon)*r/2),2);
  return 3959*2*Math.Asin(Math.Sqrt(Math.Clamp(a,0,1)));
 }
 public static string Season(DateTime utc){
  int march=LastSunday(utc.Year,3),oct=LastSunday(utc.Year,10);
  return utc.Month<3||(utc.Month==3&&utc.Day<march)?$"b{(utc.Year-1)%100:00}":
   utc.Month<10||(utc.Month==10&&utc.Day<oct)?$"a{utc.Year%100:00}":$"b{utc.Year%100:00}";
 }
 static int LastSunday(int year,int month){var date=new DateTime(year,month,DateTime.DaysInMonth(year,month));return date.Day-(int)date.DayOfWeek;}
 public static List<Broadcast> ParseSchedule(string data){
  var rows=new List<Broadcast>();
  foreach(var line in data.Split('\n')){
   var p=line.TrimEnd('\r').Split(';');
   if(p.Length<7||!double.TryParse(p[0],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var freq)||!double.IsFinite(freq)||freq<2300||freq>30000||!Times(p[1],out _,out _))continue;
   rows.Add(new(freq,p[1],p[2],p[3],p[4],p[5],p[6],p.Length>9?p[9]:"",p.Length>10?p[10]:"",p.Length>7?p[7].Trim():""));
  }
  return rows;
 }
 static bool Times(string text,out int start,out int end){
  start=end=0;
  return text.Length==9&&text[4]=='-'&&TimePart(text[..4],out start)&&TimePart(text[5..],out end);
 }
 static bool TimePart(string s,out int result){
  result=0;if(!int.TryParse(s,out int n)||n<0||n>2400||n%100>=60)return false;
  result=n/100*60+n%100;return true;
 }
 static readonly string[] Days={"Su","Mo","Tu","We","Th","Fr","Sa"};
 public static bool IsOn(Broadcast b,DateTime utc){
  if(!Times(b.Hours,out var start,out var end))return false;
  var minute=utc.Hour*60+utc.Minute;
  var date=utc.Date;
  if(end<=start){if(minute>=end&&minute<start)return false;if(minute<end)date=date.AddDays(-1);}
  else if(minute<start||minute>=end)return false;
  if(!InDate(b.From,b.Until,date))return false;
  if(string.IsNullOrWhiteSpace(b.Days)||b.Days=="daily")return true;
  var mask=0;var matches=Regex.Matches(b.Days,@"(Su|Mo|Tu|We|Th|Fr|Sa)(?:-(Su|Mo|Tu|We|Th|Fr|Sa))?");
  if(matches.Count==0)return false;
  foreach(Match m in matches){
   int a=Array.IndexOf(Days,m.Groups[1].Value),z=m.Groups[2].Success?Array.IndexOf(Days,m.Groups[2].Value):a;
   for(int j=a;;j=(j+1)%7){mask|=1<<j;if(j==z)break;}
  }
  return (mask&(1<<(int)date.DayOfWeek))!=0;
 }
 static bool InDate(string from,string until,DateTime date){
  static int Pick(string s,int fallback){
   var m=Regex.Match(s.Trim(),@"^\[?(\d\d)(\d\d)\]?$");
   if(!m.Success)return fallback;int d=int.Parse(m.Groups[1].Value),mo=int.Parse(m.Groups[2].Value);
   return mo is >=1 and <=12&&d is >=1 and <=31?mo*100+d:fallback;
  }
  int f=Pick(from,101),u=Pick(until,1231),v=date.Month*100+date.Day;
  return f<=u?v>=f&&v<=u:v>=f||v<=u;
 }
}
