using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class LocalWeather
{
	public const string ForecastCredit = "Weather data by Open-Meteo.com";

	public const string ForecastCreditUrl = "https://open-meteo.com/";

	public const string ZipCredit = "US ZIP lookup by Zippopotam.us";

	public const string ZipCreditUrl = "https://docs.zippopotam.us/";

	private const int MaxResponseBytes = 131072;

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false,
		UseCookies = false
	})
	{
		Timeout = Timeout.InfiniteTimeSpan
	};

	private static readonly IReadOnlyDictionary<string, string> States = "AL:Alabama|AK:Alaska|AZ:Arizona|AR:Arkansas|CA:California|CO:Colorado|CT:Connecticut|DE:Delaware|DC:District of Columbia|FL:Florida|GA:Georgia|HI:Hawaii|ID:Idaho|IL:Illinois|IN:Indiana|IA:Iowa|KS:Kansas|KY:Kentucky|LA:Louisiana|ME:Maine|MD:Maryland|MA:Massachusetts|MI:Michigan|MN:Minnesota|MS:Mississippi|MO:Missouri|MT:Montana|NE:Nebraska|NV:Nevada|NH:New Hampshire|NJ:New Jersey|NM:New Mexico|NY:New York|NC:North Carolina|ND:North Dakota|OH:Ohio|OK:Oklahoma|OR:Oregon|PA:Pennsylvania|RI:Rhode Island|SC:South Carolina|SD:South Dakota|TN:Tennessee|TX:Texas|UT:Utah|VT:Vermont|VA:Virginia|WA:Washington|WV:West Virginia|WI:Wisconsin|WY:Wyoming".Split('|').ToDictionary<string, string, string>((string x) => x.Substring(0, 2), (string x) => x.Substring(3), StringComparer.OrdinalIgnoreCase);

	public static async Task<IReadOnlyList<WeatherPlace>> ResolveAsync(string query, CancellationToken cancellationToken = default(CancellationToken))
	{
		query = query?.Trim() ?? "";
		if (query.Length < 2 || query.Length > 100 || query.Any(char.IsControl))
		{
			throw new ArgumentException("Enter a five-digit US ZIP code or a city, optionally followed by state or country.");
		}
		if (query.Length >= 5 && query.Substring(0, 5).All(char.IsAsciiDigit) && (query.Length == 5 || (query.Length == 10 && query[5] == '-' && query.Substring(6).All(char.IsAsciiDigit))))
		{
			using (JsonDocument jsonDocument = await GetAsync("https://api.zippopotam.us/us/" + query.Substring(0, 5), missingIsEmpty: true, cancellationToken))
			{
				IReadOnlyList<WeatherPlace> result;
				if (jsonDocument != null)
				{
					result = ParsePlaces(jsonDocument.RootElement, true);
				}
				else
				{
					IReadOnlyList<WeatherPlace> readOnlyList = Array.Empty<WeatherPlace>();
					result = readOnlyList;
				}
				return result;
			}
		}
		string[] parts = query.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length == 0 || parts[0].Length < 2)
		{
			throw new ArgumentException("Enter at least two characters for a city.");
		}
		using JsonDocument jsonDocument2 = await GetAsync("https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(parts[0]) + "&count=30&language=en&format=json", missingIsEmpty: false, cancellationToken);
		return ParsePlaces(jsonDocument2.RootElement, zip: false, parts.Skip(1).ToArray());
	}

	public static async Task<WeatherReading> ReadAsync(WeatherPlace place, CancellationToken cancellationToken = default(CancellationToken))
	{
		ArgumentNullException.ThrowIfNull(place, "place");
		if (!ValidCoordinates(place.Latitude, place.Longitude))
		{
			throw new ArgumentException("The saved weather location is not valid.");
		}
		using JsonDocument jsonDocument = await GetAsync(FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude:0.00}&longitude={place.Longitude:0.00}&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m&temperature_unit=celsius&wind_speed_unit=kmh&forecast_days=1"), missingIsEmpty: false, cancellationToken);
		return ParseReading(jsonDocument.RootElement);
	}

	private static async Task<JsonDocument?> GetAsync(string url, bool missingIsEmpty, CancellationToken cancellationToken)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(8L));
		try
		{
			using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
			if (missingIsEmpty && response.StatusCode == HttpStatusCode.NotFound)
			{
				return null;
			}
			response.EnsureSuccessStatusCode();
			if (response.Content.Headers.ContentLength > 131072)
			{
				throw new InvalidDataException("The weather response was too large.");
			}
			JsonDocument result;
			await using (Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token))
			{
				using MemoryStream body = new MemoryStream();
				byte[] buffer = new byte[8192];
				while (true)
				{
					int num = await stream.ReadAsync(buffer.AsMemory(), timeout.Token);
					if (num == 0)
					{
						break;
					}
					if (body.Length + num > 131072)
					{
						throw new InvalidDataException("The weather response was too large.");
					}
					body.Write(buffer, 0, num);
				}
				result = JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length), new JsonDocumentOptions
				{
					MaxDepth = 16
				});
			}
			return result;
		}
		catch (OperationCanceledException innerException) when (!cancellationToken.IsCancellationRequested)
		{
			throw new TimeoutException("The weather service took too long to respond.", innerException);
		}
	}

	internal static IReadOnlyList<WeatherPlace> ParsePlaces(JsonElement root, bool zip, params string[] qualifiers)
	{
		string propertyName = (zip ? "places" : "results");
		if (root.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException("The location service returned an unexpected response.");
		}
		if (!root.TryGetProperty(propertyName, out var value))
		{
			return Array.Empty<WeatherPlace>();
		}
		if (value.ValueKind != JsonValueKind.Array)
		{
			throw new InvalidDataException("The location list could not be read.");
		}
		List<WeatherPlace> list = new List<WeatherPlace>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (JsonElement item in value.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.Object || !Number(item, "latitude", out var value2) || !Number(item, "longitude", out var value3) || !ValidCoordinates(value2, value3))
			{
				continue;
			}
			string text = String(item, zip ? "place name" : "name");
			if (text.Length == 0)
			{
				continue;
			}
			string region = String(item, zip ? "state" : "admin1");
			string code = (zip ? "US" : String(item, "country_code"));
			string text2 = (zip ? "United States" : String(item, "country"));
			string[] zones = new string[6]
			{
				region,
				String(item, "admin2"),
				String(item, "admin3"),
				String(item, "admin4"),
				text2,
				code
			};
			if (qualifiers.Any((string q) => !zones.Contains<string>(q, StringComparer.OrdinalIgnoreCase) && (!(code == "US") || !States.TryGetValue(q, out string value4) || !region.Equals(value4, StringComparison.OrdinalIgnoreCase)) && (!(code == "US") || !q.Equals("USA", StringComparison.OrdinalIgnoreCase)) && (!(code == "GB") || !q.Equals("UK", StringComparison.OrdinalIgnoreCase))))
			{
				continue;
			}
			string text3 = string.Join(", ", new string[3] { text, region, text2 }.Where((string x) => x.Length > 0).Distinct<string>(StringComparer.OrdinalIgnoreCase));
			if (!hashSet.Add(text3))
			{
				string text4 = String(item, "admin2");
				if (text4.Length == 0)
				{
					continue;
				}
				text3 = string.Join(", ", new string[4] { text, text4, region, text2 }.Where((string x) => x.Length > 0).Distinct<string>(StringComparer.OrdinalIgnoreCase));
				if (!hashSet.Add(text3))
				{
					continue;
				}
			}
			list.Add(new WeatherPlace(text3, value2, value3));
			if (list.Count == 12)
			{
				break;
			}
		}
		return list;
	}

	internal static WeatherReading ParseReading(JsonElement root)
	{
		JsonElement value = default(JsonElement);
		double value2 = default(double);
		bool flag = root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("current", out value) || value.ValueKind != JsonValueKind.Object || !Number(value, "temperature_2m", out value2);
		if (!flag)
		{
			bool flag2 = ((value2 < -100.0 || value2 > 100.0) ? true : false);
			flag = flag2;
		}
		double value3 = default(double);
		bool flag3 = flag || !Number(value, "weather_code", out value3) || value3 != (double)(int)value3;
		if (!flag3)
		{
			bool flag2 = ((value3 < 0.0 || value3 > 99.0) ? true : false);
			flag3 = flag2;
		}
		double value4 = default(double);
		bool flag4 = flag3 || !Number(value, "is_day", out value4);
		if (!flag4)
		{
			bool flag2 = ((value4 == 0.0 || value4 == 1.0) ? true : false);
			flag4 = !flag2;
		}
		if (flag4)
		{
			throw new InvalidDataException("Current conditions were not available for this location.");
		}
		double value5;
		double? apparentC = ((Number(value, "apparent_temperature", out value5) && value5 >= -130.0 && value5 <= 130.0) ? new double?(value5) : ((double?)null));
		double value6;
		double? windKmh = ((Number(value, "wind_speed_10m", out value6) && value6 >= 0.0 && value6 <= 600.0) ? new double?(value6) : ((double?)null));
		return new WeatherReading(value2, (int)value3, value4 == 1.0, apparentC, windKmh);
	}

	private static bool ValidCoordinates(double lat, double lon)
	{
		if (lat >= -90.0 && lat <= 90.0)
		{
			if (lon >= -180.0)
			{
				return lon <= 180.0;
			}
			return false;
		}
		return false;
	}

	private static string String(JsonElement source, string key)
	{
		if (!source.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return "";
		}
		return new string((value.GetString() ?? "").Where((char c) => !char.IsControl(c)).Take(100).ToArray()).Trim();
	}

	private static bool Number(JsonElement source, string key, out double value)
	{
		value = 0.0;
		if (!source.TryGetProperty(key, out var value2))
		{
			return false;
		}
		bool num;
		if (value2.ValueKind != JsonValueKind.Number)
		{
			if (value2.ValueKind != JsonValueKind.String)
			{
				goto IL_005b;
			}
			num = double.TryParse(value2.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
		}
		else
		{
			num = value2.TryGetDouble(out value);
		}
		if (num)
		{
			return double.IsFinite(value);
		}
		goto IL_005b;
		IL_005b:
		return false;
	}
}
