using System.Globalization;
using System.Net;
using System.Text.Json;

internal sealed record WeatherPlace(string Label,double Latitude,double Longitude) {
 public override string ToString()=>Label;
}
internal sealed record WeatherReading(double TemperatureC,int Code,bool IsDay,double? ApparentC=null,double? WindKmh=null) {
 public string Conditions=>Code switch{
  0=>IsDay?"Sunny":"Clear",
  1=>"Mostly clear",2=>"Partly cloudy",3=>"Overcast",
  45 or 48=>"Fog",51 or 53 or 55=>"Drizzle",56 or 57=>"Freezing drizzle",
  61 or 63 or 65=>"Rain",66 or 67=>"Freezing rain",71 or 73 or 75 or 77=>"Snow",
  80 or 81 or 82=>"Rain showers",85 or 86=>"Snow showers",
  95=>"Thunderstorms",96 or 99=>"Thunderstorms with hail",_=>"Unknown conditions"
 };
 public string TemperatureText(bool fahrenheit)=>Degrees(TemperatureC,fahrenheit);
 public string? FeelsLikeText(bool fahrenheit)=>ApparentC is { } value?"Feels "+Degrees(value,fahrenheit):null;
 public string? WindText(bool fahrenheit)=>WindKmh is { } value?"Wind "+Math.Round(fahrenheit?value/1.609344:value,MidpointRounding.AwayFromZero)
  .ToString("0",CultureInfo.CurrentCulture)+(fahrenheit?" mph":" km/h"):null;
 static string Degrees(double value,bool fahrenheit)=>Math.Round(fahrenheit?value*1.8+32:value,MidpointRounding.AwayFromZero)
  .ToString("0",CultureInfo.CurrentCulture)+(fahrenheit?"°F":"°C");
}

internal static class LocalWeather {
 public const string ForecastCredit="Weather data by Open-Meteo.com";
 public const string ForecastCreditUrl="https://open-meteo.com/";
 public const string ZipCredit="US ZIP lookup by Zippopotam.us";
 public const string ZipCreditUrl="https://docs.zippopotam.us/";
 const int MaxResponseBytes=128*1024;
 static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
  Timeout=Timeout.InfiniteTimeSpan
 };
 static readonly IReadOnlyDictionary<string,string> States=(
  "AL:Alabama|AK:Alaska|AZ:Arizona|AR:Arkansas|CA:California|CO:Colorado|CT:Connecticut|DE:Delaware|DC:District of Columbia|FL:Florida|GA:Georgia|HI:Hawaii|ID:Idaho|IL:Illinois|IN:Indiana|IA:Iowa|KS:Kansas|KY:Kentucky|LA:Louisiana|ME:Maine|MD:Maryland|MA:Massachusetts|MI:Michigan|MN:Minnesota|MS:Mississippi|MO:Missouri|MT:Montana|NE:Nebraska|NV:Nevada|NH:New Hampshire|NJ:New Jersey|NM:New Mexico|NY:New York|NC:North Carolina|ND:North Dakota|OH:Ohio|OK:Oklahoma|OR:Oregon|PA:Pennsylvania|RI:Rhode Island|SC:South Carolina|SD:South Dakota|TN:Tennessee|TX:Texas|UT:Utah|VT:Vermont|VA:Virginia|WA:Washington|WV:West Virginia|WI:Wisconsin|WY:Wyoming")
  .Split('|').ToDictionary(x=>x[..2],x=>x[3..],StringComparer.OrdinalIgnoreCase);

 // City followed by optional administrative area and/or country, separated by commas.
 // Echoes no address and does no automatic location detection.
 public static async Task<IReadOnlyList<WeatherPlace>> ResolveAsync(string query,CancellationToken cancellationToken=default) {
  query=query?.Trim()??"";
  if(query.Length<2||query.Length>100||query.Any(char.IsControl))
   throw new ArgumentException("Enter a five-digit US ZIP code or a city, optionally followed by state or country.");
  bool zip=query.Length>=5&&query[..5].All(char.IsAsciiDigit)&&
    (query.Length==5||(query.Length==10&&query[5]=='-'&&query[6..].All(char.IsAsciiDigit)));
  if(zip){
   using var document=await GetAsync("https://api.zippopotam.us/us/"+query[..5],true,cancellationToken);
   return document is null?Array.Empty<WeatherPlace>():ParsePlaces(document.RootElement,true);
  }
  var parts=query.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
  if(parts.Length==0||parts[0].Length<2)throw new ArgumentException("Enter at least two characters for a city.");
  string url="https://geocoding-api.open-meteo.com/v1/search?name="+Uri.EscapeDataString(parts[0])+"&count=30&language=en&format=json";
  using var cities=await GetAsync(url,false,cancellationToken);
  return ParsePlaces(cities!.RootElement,false,parts.Skip(1).ToArray());
 }

 public static async Task<WeatherReading> ReadAsync(WeatherPlace place,CancellationToken cancellationToken=default) {
  ArgumentNullException.ThrowIfNull(place);
  if(!ValidCoordinates(place.Latitude,place.Longitude))
   throw new ArgumentException("The saved weather location is not valid.");
  // City-level precision is enough and avoids sending more detail than needed.
  string url=FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude:0.00}&longitude={place.Longitude:0.00}&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m&temperature_unit=celsius&wind_speed_unit=kmh&forecast_days=1");
  using var doc=await GetAsync(url,false,cancellationToken);
  return ParseReading(doc!.RootElement);
 }

 static async Task<JsonDocument?> GetAsync(string url,bool missingIsEmpty,CancellationToken cancellationToken) {
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
  timeout.CancelAfter(TimeSpan.FromSeconds(8));
  try{
   using var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
   if(missingIsEmpty&&response.StatusCode==HttpStatusCode.NotFound)return null;
   response.EnsureSuccessStatusCode();
   if(response.Content.Headers.ContentLength>MaxResponseBytes)
    throw new InvalidDataException("The weather response was too large.");
   await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);
   using var body=new MemoryStream();
   var buffer=new byte[8192];
   while(true){
    int n=await stream.ReadAsync(buffer.AsMemory(),timeout.Token);
    if(n==0)break;
    if(body.Length+n>MaxResponseBytes)throw new InvalidDataException("The weather response was too large.");
    body.Write(buffer,0,n);
   }
   return JsonDocument.Parse(body.GetBuffer().AsMemory(0,(int)body.Length),new JsonDocumentOptions{MaxDepth=16});
  }catch(OperationCanceledException ex) when(!cancellationToken.IsCancellationRequested){
   throw new TimeoutException("The weather service took too long to respond.",ex);
  }
 }

 internal static IReadOnlyList<WeatherPlace> ParsePlaces(JsonElement root,bool zip,params string[] qualifiers) {
  string listName=zip?"places":"results";
  if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("The location service returned an unexpected response.");
  if(!root.TryGetProperty(listName,out var list))return Array.Empty<WeatherPlace>();
  if(list.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("The location list could not be read.");
  var places=new List<WeatherPlace>();
  var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var row in list.EnumerateArray()){
   if(row.ValueKind!=JsonValueKind.Object||!Number(row,"latitude",out double latitude)
     ||!Number(row,"longitude",out double longitude)||!ValidCoordinates(latitude,longitude))continue;
   string name=String(row,zip?"place name":"name");
   if(name.Length==0)continue;
   string region=String(row,zip?"state":"admin1"), code=zip?"US":String(row,"country_code");
   string nation=zip?"United States":String(row,"country");
   string[] zones={region,String(row,"admin2"),String(row,"admin3"),String(row,"admin4"),nation,code};
   if(qualifiers.Any(q=>!zones.Contains(q,StringComparer.OrdinalIgnoreCase)&&
     !(code=="US"&&States.TryGetValue(q,out var state)&&region.Equals(state,StringComparison.OrdinalIgnoreCase))&&
     !(code=="US"&&q.Equals("USA",StringComparison.OrdinalIgnoreCase))&&
     !(code=="GB"&&q.Equals("UK",StringComparison.OrdinalIgnoreCase))))continue;
   string label=string.Join(", ",new[]{name,region,nation}.Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase));
   // Same named places in the same first-level region need a finer label.
   if(!seen.Add(label)){
    string locality=String(row,"admin2");
    if(locality.Length==0)continue;
    label=string.Join(", ",new[]{name,locality,region,nation}.Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase));
    if(!seen.Add(label))continue;
   }
   places.Add(new WeatherPlace(label,latitude,longitude));
   if(places.Count==12)break;
  }
  return places;
 }

 internal static WeatherReading ParseReading(JsonElement root) {
  if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("current",out var weather)||
    weather.ValueKind!=JsonValueKind.Object||!Number(weather,"temperature_2m",out double temp)||
    temp is < -100 or > 100||!Number(weather,"weather_code",out double code)||code!=(int)code||code is < 0 or > 99||
    !Number(weather,"is_day",out double day)||day is not (0 or 1))
   throw new InvalidDataException("Current conditions were not available for this location.");
  double? feels=Number(weather,"apparent_temperature",out double apparent)&&apparent is >= -130 and <= 130?apparent:null;
  double? wind=Number(weather,"wind_speed_10m",out double speed)&&speed is >= 0 and <= 600?speed:null;
  return new WeatherReading(temp,(int)code,day==1,feels,wind);
 }

 static bool ValidCoordinates(double lat,double lon)=>lat is >= -90 and <= 90&&lon is >= -180 and <= 180;
 static string String(JsonElement source,string key)=>source.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String
   ?new string((v.GetString()??"").Where(c=>!char.IsControl(c)).Take(100).ToArray()).Trim():"";
 static bool Number(JsonElement source,string key,out double value) {
  value=0;
  if(!source.TryGetProperty(key,out var v))return false;
  return (v.ValueKind==JsonValueKind.Number?v.TryGetDouble(out value):v.ValueKind==JsonValueKind.String&&
    double.TryParse(v.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&double.IsFinite(value);
 }
}
