using System.Globalization;
using System.Text.Json;

internal static class LocalWeatherChecks{
 public static void Verify(){
  using var city=JsonDocument.Parse("""
  {"results":[
    {"name":"Baltimore","admin1":"Maryland","country":"United States","country_code":"US","latitude":39.29,"longitude":-76.61},
    {"name":"Baltimore","admin1":"Ohio","country":"United States","country_code":"US","latitude":39.85,"longitude":-82.60},
    {"name":"Baltimore","admin1":"County Cork","country":"Ireland","country_code":"IE","latitude":51.48,"longitude":-9.37},
    {"name":"Malformed","latitude":400,"longitude":"Infinity"},
    7
  ]}
  """);
  var candidates=LocalWeather.ParsePlaces(city.RootElement,false);
  if(candidates.Count!=3)throw new Exception("Expected three valid city choices.");
  var state=LocalWeather.ParsePlaces(city.RootElement,false,"MD","US");
  if(state.Count!=1||state[0].Label!="Baltimore, Maryland, United States")
   throw new Exception("US state abbreviation did not disambiguate city.");
  var nation=LocalWeather.ParsePlaces(city.RootElement,false,"Ireland");
  if(nation.Count!=1||!nation[0].Label.EndsWith("Ireland",StringComparison.Ordinal))
   throw new Exception("Country did not disambiguate city.");
  if(LocalWeather.ParsePlaces(city.RootElement,false,"missing").Count!=0)
   throw new Exception("A failed qualifier must not return an unrelated location.");

  using var zip=JsonDocument.Parse("""
  {"places":[{"place name":"Boston","state":"Massachusetts","latitude":"42.3551","longitude":"-71.0570"}]}
  """);
  var places=LocalWeather.ParsePlaces(zip.RootElement,true);
  if(places.Count!=1||places[0].Label!="Boston, Massachusetts, United States"||places[0].Longitude!=-71.057)
   throw new Exception("ZIP string coordinates were not parsed.");

  using var forecast=JsonDocument.Parse("""
  {"current":{"temperature_2m":5,"weather_code":0,"is_day":0,"apparent_temperature":2,"wind_speed_10m":16}}
  """);
  var weather=LocalWeather.ParseReading(forecast.RootElement);
  if(weather.Conditions!="Clear"||weather.TemperatureText(true)!="41°F"||weather.TemperatureText(false)!="5°C"||weather.FeelsLikeText(true)!="Feels 36°F"||weather.WindText(true)!="Wind 10 mph")
   throw new Exception("Weather display did not preserve metric or Fahrenheit units.");
  using var malformed=JsonDocument.Parse("""{"current":{"temperature_2m":5,"weather_code":0,"is_day":null}}""");
  try{
   LocalWeather.ParseReading(malformed.RootElement);
   throw new Exception("Incomplete weather data was accepted.");
  }catch(InvalidDataException){}
  Console.WriteLine("Weather location choices, ZIP payloads, and temperature conversions passed.");
 }
}
