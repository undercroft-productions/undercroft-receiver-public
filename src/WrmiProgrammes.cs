using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

sealed class WrmiProgrammes {
 const string Download="https://docs.google.com/spreadsheets/d/1pcIEX8kisrOPqlXHDAq6gympKUgDj0SIb96qce2kGGQ/export?format=xlsx";
 const int Limit=4_000_000;
 static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(18)};
 static readonly XNamespace Ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
 static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
 static readonly string[] Formats={"h:mm tt","h:mmtt","hh:mm tt","hh:mmtt"};
 readonly Dictionary<(int Khz,int Hour),char> master=new();
 readonly Dictionary<char,(bool ET,List<Slot> Slots)> programmes=new();
 record Slot(int Start,int? End,string[] Titles,int[] Frequencies);
 public record Listing(string? Title,char System);
 public int Count=>programmes.Count;
 public static async Task<byte[]> Fetch(){
  using var res=await Http.GetAsync(Download,HttpCompletionOption.ResponseHeadersRead);res.EnsureSuccessStatusCode();
  using var src=await res.Content.ReadAsStreamAsync();using var dst=new MemoryStream();
  using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(18));byte[] buffer=new byte[16384];int n;
  while((n=await src.ReadAsync(buffer,stop.Token))>0){
   if(dst.Length+n>Limit)throw new InvalidDataException("WRMI workbook is larger than expected.");
   dst.Write(buffer,0,n);
  }
  return dst.ToArray();
 }
 static XDocument Xml(ZipArchive z,string path){
  var part=z.GetEntry(path)??throw new InvalidDataException("WRMI workbook missing a schedule table.");
  if(part.Length>Limit)throw new InvalidDataException("WRMI worksheet is larger than expected.");
  using var stream=part.Open();using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=Limit});
  return XDocument.Load(reader);
 }
 static (int R,int C) Locator(string s){
  int col=0,i=0;
  while(i<s.Length&&s[i] is >='A' and <='Z'){col=26*col+s[i]-'A'+1;i++;}
  return int.TryParse(s.AsSpan(i),out int row)?(row,col):(0,0);
 }
 public static WrmiProgrammes Parse(byte[] bytes){
  if(bytes.Length>Limit)throw new InvalidDataException("WRMI workbook is larger than expected.");
  using var stream=new MemoryStream(bytes,false);using var z=new ZipArchive(stream,ZipArchiveMode.Read);
  var shared=z.GetEntry("xl/sharedStrings.xml") is null?Array.Empty<string>():
   Xml(z,"xl/sharedStrings.xml").Descendants(Ns+"si").Select(x=>string.Concat(x.Descendants(Ns+"t").Select(t=>t.Value))).ToArray();
  var sheet=Xml(z,"xl/worksheets/sheet1.xml");var cells=new Dictionary<(int R,int C),string>();
  foreach(var c in sheet.Descendants(Ns+"c")){
   var at=Locator((string?)c.Attribute("r")??"");if(at.R is <1 or >2000||at.C is <1 or >26)continue;
   string type=(string?)c.Attribute("t")??"",v=c.Element(Ns+"v")?.Value??"";
   if(type=="s"&&int.TryParse(v,out int ix)&&ix>=0&&ix<shared.Length)v=shared[ix];
   if(type=="inlineStr")v=string.Concat(c.Descendants(Ns+"t").Select(t=>t.Value));
   v=v.Trim();if(v.Length is >0 and <=300)cells[at]=v;
  }
  foreach(var merge in sheet.Descendants(Ns+"mergeCell")){
   var refs=((string?)merge.Attribute("ref")??"").Split(':');if(refs.Length!=2)continue;
   var a=Locator(refs[0]);var b=Locator(refs[1]);
   if(a.C<2||b.C>8||a.R!=b.R||!cells.TryGetValue(a,out var text))continue;
   for(int c=a.C+1;c<=b.C;c++)cells.TryAdd((a.R,c),text);
  }
  var output=new WrmiProgrammes();
  string At(int r,int c)=>cells.TryGetValue((r,c),out var v)?v:"";
  int last=cells.Keys.Select(x=>x.R).DefaultIfEmpty(0).Max();
  var headers=Enumerable.Range(1,Math.Min(50,last)).Select(r=>(r,cols:Enumerable.Range(2,22).Select(c=>
   (c,m:Regex.Match(At(r,c),@"^([0-9]{4,5})\s*kHz$",RegexOptions.IgnoreCase))).Where(x=>x.m.Success).ToArray()))
   .FirstOrDefault(x=>x.cols.Length>=4);
  if(headers.cols is null)return output;
  for(int r=headers.r+2;r<Math.Min(last,headers.r+105);r++){
   if(!Clock(At(r,1),false,out int minute)||minute>=1440||minute%60!=0)continue;
   foreach(var (c,m) in headers.cols){
    string key=At(r,c).ToUpperInvariant();if(key.Length==1&&key[0] is >='A' and <='Z')
     output.master[(int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture),minute/60)]=key[0];
   }
  }
  char system='\0';bool ready=false,et=false;var slots=new List<Slot>();
  void Save(){if(ready&&system!='\0'&&slots.Count>0)output.programmes[system]=(et,slots);}
  for(int r=headers.r+100;r<=last;r++){
   string time=At(r,1);var h=Regex.Match(time,@"^WRMI System ([A-Z]) Schedule",RegexOptions.IgnoreCase);
   if(h.Success){Save();system=char.ToUpperInvariant(h.Groups[1].Value[0]);ready=false;slots=new();continue;}
   if(At(r,2)=="Monday"&&At(r,8)=="Sunday"&&time is "UTC" or "ET"){et=time=="ET";ready=system!='\0';continue;}
   if(!ready)continue;
   var range=time.Split(new[]{'-','–','—'},2,StringSplitOptions.TrimEntries);
   if(!Clock(range[0],et,out int start)||start>=1440)continue;
   int? end=range.Length>1&&Clock(range[1],et,out int finish)?finish:null;
   int[] freqs=Regex.Matches(At(r,9),@"\b[0-9]{4,5}\b").Cast<Match>().Select(m=>int.Parse(m.Value,CultureInfo.InvariantCulture)).ToArray();
   slots.Add(new(start,end,Enumerable.Range(2,7).Select(c=>At(r,c)).ToArray(),freqs));
  }
  Save();return output;
 }
 static bool Clock(string s,bool et,out int minute){
  minute=0;
  if(et){if(!DateTime.TryParseExact(s,Formats,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out var t))return false;minute=t.Hour*60+t.Minute;return true;}
  if(s.Length!=4||!int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out int hhmm)||hhmm>2400||hhmm%100>=60)return false;
  minute=hhmm/100*60+hhmm%100;return true;
 }
 public Listing? Find(int khz,DateTimeOffset instant){
  if(!master.TryGetValue((khz,instant.UtcDateTime.Hour),out char code))return null;
  if(!programmes.TryGetValue(code,out var system))return new(null,code);
  DateTime time=system.ET?TimeZoneInfo.ConvertTime(instant,Eastern).DateTime:instant.UtcDateTime;
  var queue=system.Slots;int now=time.Hour*60+time.Minute;
  for(int i=0;i<queue.Count;i++){
   var row=queue[i];int end=row.End??(i+1<queue.Count?queue[i+1].Start:1440);
   int length=(end-row.Start+1440)%1440;if(length==0||length>180)continue;
   if(end>row.Start?now<row.Start||now>=end:now<row.Start&&now>=end)continue;
   if(row.Frequencies.Length>0&&!row.Frequencies.Contains(khz))continue;
   var day=end<row.Start&&now<end?time.AddDays(-1).DayOfWeek:time.DayOfWeek;
   string title=row.Titles[((int)day+6)%7];
   if(title.Length>0&&title is not ("-" or "Off Air" or "OFF AIR"))return new(title,code);
  }
  return new(null,code);
 }
}
