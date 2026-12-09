using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

record Transmitter(string Name,double Lat,double Lon,string Source);

sealed class Hfcc {
 readonly record struct Assignment(int Start,int End,string Broadcaster,Transmitter Site);
 readonly Dictionary<int,List<Assignment>> byKhz=new();
 public int SiteCount{get;private set;}
 public int ScheduleCount{get;private set;}
 static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(18)};
 const int MaxArchive=4_000_000;
 public static async Task<byte[]> Fetch(string season){
  if(!Regex.IsMatch(season,@"^[ab][0-9]{2}$"))throw new ArgumentException("Unexpected HFCC season.");
  using var response=await Client.GetAsync($"https://new.hfcc.org/data/{season}/index.phtml",HttpCompletionOption.ResponseHeadersRead);
  response.EnsureSuccessStatusCode();
  var index=Encoding.UTF8.GetString(await ReadLimited(await response.Content.ReadAsStreamAsync()));
  var link=Regex.Match(index,$@"href=""({season}allx[0-9]*\.zip)""",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  if(!link.Success)throw new InvalidDataException("No seasonal HFCC package was listed.");
  using var archive=await Client.GetAsync($"https://new.hfcc.org/data/{season}/{link.Groups[1].Value}",HttpCompletionOption.ResponseHeadersRead);
  archive.EnsureSuccessStatusCode();
  return await ReadLimited(await archive.Content.ReadAsStreamAsync());
 }
 static async Task<byte[]> ReadLimited(Stream input){
  using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
  using var output=new MemoryStream();byte[] buffer=new byte[16384];int n;
  while((n=await input.ReadAsync(buffer,cancel.Token))>0){
   if(output.Length+n>MaxArchive)throw new InvalidDataException("HFCC file exceeds the expected size.");
   output.Write(buffer,0,n);
  }
  return output.ToArray();
 }
 public static Hfcc Read(byte[] data,string season){
  if(data.Length>MaxArchive)throw new InvalidDataException("HFCC package is too large.");
  using var bytes=new MemoryStream(data,false);
  using var zip=new ZipArchive(bytes,ZipArchiveMode.Read);
  var sites=zip.Entries.FirstOrDefault(e=>e.Name.Equals("site.txt",StringComparison.OrdinalIgnoreCase));
  var schedule=zip.Entries.FirstOrDefault(e=>Regex.IsMatch(e.Name,$@"^{Regex.Escape(season)}all[0-9]*\.txt$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
  if(sites is null||schedule is null)throw new InvalidDataException("The HFCC package was missing its schedule or site table.");
  return Parse(ReadText(sites),ReadText(schedule));
 }
 static string ReadText(ZipArchiveEntry e){
  if(e.Length>MaxArchive)throw new InvalidDataException("HFCC reference table exceeds the expected size.");
  using var stream=e.Open();using var reader=new StreamReader(stream,Encoding.Latin1);
  return reader.ReadToEnd();
 }
 public static Hfcc Parse(string sites,string schedule){
  var ret=new Hfcc();var points=new Dictionary<string,Transmitter>(StringComparer.OrdinalIgnoreCase);
  foreach(string l in sites.Split('\n')){
   if(l.Length<51||l[0]==';')continue;
   string key=l[..3].Trim(),name=l.Substring(4,30).Trim();
   if(key.Length>0&&name.Length>0&&Coordinate(l.Substring(39,5),true,out double lat)&&Coordinate(l.Substring(45,6),false,out double lon))
    points[key]=new(name,lat,lon,"HFCC");
  }
  ret.SiteCount=points.Count;
  foreach(string l in schedule.Split('\n')){
   if(l.Length<120||l[0]==';'||!int.TryParse(l.AsSpan(0,5),NumberStyles.Integer,CultureInfo.InvariantCulture,out int freq)||freq<2300||freq>30000)continue;
   if(!Minutes(l.Substring(6,4),out int begin)||!Minutes(l.Substring(11,4),out int end)||!points.TryGetValue(l.Substring(47,3).Trim(),out var loc))continue;
   string b=l.Substring(117,3).Trim().ToUpperInvariant();if(b.Length==0)continue;
   if(!ret.byKhz.TryGetValue(freq,out var rows))ret.byKhz[freq]=rows=new();
   rows.Add(new(begin,end,b,loc));ret.ScheduleCount++;
  }
  return ret;
 }
 static bool Coordinate(string s,bool latitude,out double result){
  result=0;int i=latitude?2:3;
  if(!int.TryParse(s[..i],out int d)||!int.TryParse(s[(i+1)..],out int m)||m<0||m>59)return false;
  char sign=s[i];if(latitude?sign is not ('N' or 'S'):sign is not ('E' or 'W'))return false;
  result=(d+m/60d)*(sign is 'S' or 'W'?-1:1);
  return Math.Abs(result)<=(latitude?90:180);
 }
 static bool Minutes(string s,out int minutes){
  minutes=0;
  if(s.Length!=4||!int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out int n)||n>2400||n%100>=60)return false;
  minutes=n/100*60+n%100;return true;
 }
 static (int Start,int End)[] Spans(int start,int end)=>end>start?new[]{(start,end)}:
  start==end?new[]{(0,1440)}:new[]{(start,1440),(0,end)};
 public (Transmitter? Site,bool Ambiguous) Match(Broadcast b){
  if(b.Khz!=Math.Truncate(b.Khz)||b.Khz is <2300 or >30000||!byKhz.TryGetValue((int)b.Khz,out var rows)||
     b.Hours.Length!=9||!Minutes(b.Hours[..4],out var from)||!Minutes(b.Hours[5..],out var until))return (null,false);
  string? brc=Alias(b.Name);if(brc is null)return (null,false);
  var requested=Spans(from,until);
  var ranked=rows.Where(x=>x.Broadcaster==brc&&Spans(x.Start,x.End).Any(a=>requested.Any(y=>a.Start<y.End&&y.Start<a.End)))
   .Select(x=>x.Site).Distinct().Take(2).ToArray();
  return ranked.Length==1?(ranked[0],false):(null,ranked.Length>1);
 }
 static string? Alias(string label){
  string n=label.Trim().ToUpperInvariant();
  bool Starts(string stem)=>n==stem||n.StartsWith(stem+" ",StringComparison.Ordinal)||n.StartsWith(stem+"-",StringComparison.Ordinal);
  if(Starts("BBC")||Starts("BBC WORLD SERVICE"))return "BBC";
  if(Starts("WRMI")||Starts("RADIO MIAMI INTERNATIONAL"))return "RMI";
  if(Starts("RADIO NEW ZEALAND")||Starts("RNZ"))return "RNZ";
  if(Starts("NHK")||Starts("RADIO JAPAN"))return "NHK";
  if(Starts("CHINA RADIO INTERNATIONAL")||Starts("CRI"))return "CRI";
  if(Starts("VOICE OF AMERICA")||Starts("VOA"))return "VOA";
  if(Starts("RADIO MARTI")||Starts("RADIO MARTÍ"))return "RMT";
  if(Starts("RADIO HABANA CUBA")||Starts("RADIO HAVANA CUBA"))return "RHC";
  if(Starts("RADIO ROMANIA")||Starts("RADIO ROMANIA INTERNATIONAL"))return "RRO";
  if(Starts("KBS WORLD")||Starts("KBS"))return "KBS";
  if(Starts("DEUTSCHE WELLE"))return "DWL";
  if(Starts("RADIO FRANCE INTERNATIONALE")||Starts("RFI"))return "RFI";
  if(Starts("RADIO VATICANA")||Starts("VATICAN RADIO"))return "VAT";
  if(Starts("VOICE OF VIETNAM"))return "VOV";
  if(Starts("VOICE OF TURKEY")||Starts("VOICE OF TÜRKİYE"))return "TRT";
  if(Starts("RADIO EXTERIOR DE ESPANA")||Starts("RADIO EXTERIOR DE ESPAÑA")||Starts("R. EXTERIOR DE ESPAÑA"))return "REE";
  if(Starts("WBCQ"))return "BCQ";
  return null;
 }
}
