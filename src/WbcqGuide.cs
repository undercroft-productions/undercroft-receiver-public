using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

sealed class WbcqGuide {
 public const string Url="https://www.wbcq.com/schedule/";
 static readonly string[] Week={"Su","Mo","Tu","We","Th","Fr","Sa"};
 static readonly Regex Rows=new(@"<tr\b[^>]*>(.*?)</tr\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromSeconds(2));
 static readonly Regex Cells=new(@"<td\b[^>]*>(.*?)</td\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromSeconds(2));
 static readonly Regex Tags=new(@"<[^>]+>",RegexOptions.Singleline,TimeSpan.FromSeconds(1));
 readonly record struct Slot(int Frequency,int Day,int Start,int End,string Title);
 readonly List<Slot> slots=new();
 public int Count=>slots.Count;
 public record MatchResult(string? Title,bool Ambiguous);
 public static WbcqGuide Parse(string html){
  var report=new WbcqGuide();
  foreach(Match row in Rows.Matches(html)){
   var cells=Cells.Matches(row.Groups[1].Value);if(cells.Count!=10)continue;
   string Read(int i)=>WebUtility.HtmlDecode(Tags.Replace(cells[i].Groups[1].Value,"")).Replace('\u0092','’').Trim();
   if(!Read(4).Equals("UTC",StringComparison.OrdinalIgnoreCase))continue;
   if(!int.TryParse(Read(0),NumberStyles.None,CultureInfo.InvariantCulture,out var freq)||freq is <2300 or >30000)continue;
   int day=Array.FindIndex(Week,x=>x.Equals(Read(1),StringComparison.OrdinalIgnoreCase));
   if(day<0||!Minute(Read(2),out int start)||!Minute(Read(3),out int end)||start>=1440||start==end)continue;
   string title=Read(9);
   if(title.Length is >0 and <=180)report.slots.Add(new(freq,day,start,end,title));
  }
  return report;
 }
 static bool Minute(string raw,out int time){
  time=0;
  if(raw.Length!=4||!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int n)||n>2400||n%100>=60)return false;
  time=n/100*60+n%100;return true;
 }
 public MatchResult? At(int freq,DateTimeOffset instant){
  var utc=instant.UtcDateTime;
  int day=(int)utc.DayOfWeek,minute=utc.Hour*60+utc.Minute,previous=(day+6)%7;
  var hits=slots.Where(x=>x.Frequency==freq&&(x.End>x.Start?
    x.Day==day&&minute>=x.Start&&minute<x.End:
    (x.Day==day&&minute>=x.Start)||(x.Day==previous&&minute<x.End)))
    .Select(x=>x.Title).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
  return hits.Length switch{1=>new(hits[0],false),2=>new(null,true),_=>null};
 }
}
