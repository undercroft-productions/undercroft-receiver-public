using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static class Discovery
{
	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(15L)
	};

	public const string DirectoryUrl = "https://www.receiverbook.de/map";

	public static readonly ReceiverEntry[] Local = Catalog.Featured;

	private static readonly string[] Days = new string[7] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

	public static bool Validate(string input, out Uri uri)
	{
		uri = null;
		if (string.IsNullOrWhiteSpace(input))
		{
			return false;
		}
		Uri result;
		bool flag = !Uri.TryCreate(input.Contains("://") ? input : ("http://" + input), UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag || string.IsNullOrEmpty(result.Host) || result.UserInfo.Length > 0)
		{
			return false;
		}
		uri = result;
		return true;
	}

	public static async Task<string> Fetch(string url, bool latin1 = false)
	{
		using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
		response.EnsureSuccessStatusCode();
		using Stream source = await response.Content.ReadAsStreamAsync();
		using MemoryStream sink = new MemoryStream();
		byte[] b = new byte[16384];
		using CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(15L));
		int num;
		while ((num = await source.ReadAsync(b, stop.Token)) > 0)
		{
			if (sink.Length + num > 3000000)
			{
				throw new IOException("Directory or schedule is too large.");
			}
			sink.Write(b, 0, num);
		}
		return (latin1 ? Encoding.Latin1 : Encoding.UTF8).GetString(sink.ToArray());
	}

	private static string Clean(string v)
	{
		return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(v, "<[^>]*>", " ")), "\\s+", " ").Trim();
	}

	public static List<ReceiverEntry> ParseDirectory(string html)
	{
		Match match = Regex.Match(html, "var\\s+receivers\\s*=\\s*(\\[.*?\\]);", RegexOptions.Singleline, TimeSpan.FromSeconds(2L));
		if (!match.Success)
		{
			throw new InvalidDataException("Receiverbook did not return its receiver list.");
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(match.Groups[1].Value);
		List<ReceiverEntry> list = new List<ReceiverEntry>(Local);
		foreach (JsonElement item in jsonDocument.RootElement.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("receivers", out var value) || value.ValueKind != JsonValueKind.Array)
			{
				continue;
			}
			JsonElement value2;
			string place = (item.TryGetProperty("label", out value2) ? Clean(value2.ToString()) : "");
			double? lat = null;
			double? lon = null;
			if (item.TryGetProperty("location", out var value3) && value3.ValueKind == JsonValueKind.Object && value3.TryGetProperty("coordinates", out var value4) && value4.ValueKind == JsonValueKind.Array && value4.GetArrayLength() >= 2 && value4[0].ValueKind == JsonValueKind.Number && value4[1].ValueKind == JsonValueKind.Number && value4[0].TryGetDouble(out var value5) && value4[1].TryGetDouble(out var value6) && value5 >= -180.0 && value5 <= 180.0 && value6 >= -90.0 && value6 <= 90.0)
			{
				lon = value5;
				lat = value6;
			}
			foreach (JsonElement item2 in value.EnumerateArray())
			{
				if (item2.ValueKind == JsonValueKind.Object && item2.TryGetProperty("url", out var value7) && value7.ValueKind == JsonValueKind.String && Validate(value7.GetString(), out Uri uri))
				{
					JsonElement value8;
					string text = (item2.TryGetProperty("type", out value8) ? value8.ToString() : "");
					bool flag;
					switch (text)
					{
					case "KiwiSDR":
					case "OpenWebRX":
					case "WebSDR":
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					if (flag)
					{
						JsonElement value9;
						string name = (item2.TryGetProperty("label", out value9) ? Clean(value9.ToString()) : uri.Authority);
						list.Add(new ReceiverEntry(name, uri.ToString(), text, place, lat, lon));
					}
				}
			}
		}
		return (from v in list.GroupBy<ReceiverEntry, string>((ReceiverEntry v) => v.Address.TrimEnd('/'), StringComparer.OrdinalIgnoreCase)
			select v.First()).ToList();
	}

	public static double Distance(double lat, double lon, double y, double x)
	{
		double value = Math.Pow(Math.Sin((y - lat) * (Math.PI / 180.0) / 2.0), 2.0) + Math.Cos(lat * (Math.PI / 180.0)) * Math.Cos(y * (Math.PI / 180.0)) * Math.Pow(Math.Sin((x - lon) * (Math.PI / 180.0) / 2.0), 2.0);
		return 7918.0 * Math.Asin(Math.Sqrt(Math.Clamp(value, 0.0, 1.0)));
	}

	public static string Season(DateTime utc)
	{
		int num = LastSunday(utc.Year, 3);
		int num2 = LastSunday(utc.Year, 10);
		if (utc.Month >= 3 && (utc.Month != 3 || utc.Day >= num))
		{
			if (utc.Month >= 10 && (utc.Month != 10 || utc.Day >= num2))
			{
				return $"b{utc.Year % 100:00}";
			}
			return $"a{utc.Year % 100:00}";
		}
		return $"b{(utc.Year - 1) % 100:00}";
	}

	private static int LastSunday(int year, int month)
	{
		DateTime dateTime = new DateTime(year, month, DateTime.DaysInMonth(year, month));
		return (int)(dateTime.Day - dateTime.DayOfWeek);
	}

	public static List<Broadcast> ParseSchedule(string data)
	{
		List<Broadcast> list = new List<Broadcast>();
		string[] array = data.Split('\n');
		for (int i = 0; i < array.Length; i++)
		{
			string[] array2 = array[i].TrimEnd('\r').Split(';');
			if (array2.Length >= 7 && double.TryParse(array2[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) && !(result < 2300.0) && !(result > 30000.0) && Times(array2[1], out var _, out var _))
			{
				list.Add(new Broadcast(result, array2[1], array2[2], array2[3], array2[4], array2[5], array2[6], (array2.Length > 9) ? array2[9] : "", (array2.Length > 10) ? array2[10] : "", (array2.Length > 7) ? array2[7].Trim() : ""));
			}
		}
		return list;
	}

	private static bool Times(string text, out int start, out int end)
	{
		start = (end = 0);
		if (text.Length == 9 && text[4] == '-' && TimePart(text.Substring(0, 4), out start))
		{
			return TimePart(text.Substring(5), out end);
		}
		return false;
	}

	private static bool TimePart(string s, out int result)
	{
		result = 0;
		if (!int.TryParse(s, out var result2) || result2 < 0 || result2 > 2400 || result2 % 100 >= 60)
		{
			return false;
		}
		result = result2 / 100 * 60 + result2 % 100;
		return true;
	}

	public static bool IsOn(Broadcast b, DateTime utc)
	{
		if (!Times(b.Hours, out var start, out var end))
		{
			return false;
		}
		int num = utc.Hour * 60 + utc.Minute;
		DateTime date = utc.Date;
		if (end <= start)
		{
			if (num >= end && num < start)
			{
				return false;
			}
			if (num < end)
			{
				date = date.AddDays(-1.0);
			}
		}
		else if (num < start || num >= end)
		{
			return false;
		}
		if (!InDate(b.From, b.Until, date))
		{
			return false;
		}
		if (string.IsNullOrWhiteSpace(b.Days) || b.Days == "daily")
		{
			return true;
		}
		int num2 = 0;
		MatchCollection matchCollection = Regex.Matches(b.Days, "(Su|Mo|Tu|We|Th|Fr|Sa)(?:-(Su|Mo|Tu|We|Th|Fr|Sa))?");
		if (matchCollection.Count == 0)
		{
			return false;
		}
		foreach (Match item in matchCollection)
		{
			int num3 = Array.IndexOf(Days, item.Groups[1].Value);
			int num4 = (item.Groups[2].Success ? Array.IndexOf(Days, item.Groups[2].Value) : num3);
			int num5 = num3;
			while (true)
			{
				num2 |= 1 << num5;
				if (num5 == num4)
				{
					break;
				}
				num5 = (num5 + 1) % 7;
			}
		}
		return (num2 & (1 << (int)date.DayOfWeek)) != 0;
	}

	private static bool InDate(string from, string until, DateTime date)
	{
		int num = Pick(from, 101);
		int num2 = Pick(until, 1231);
		int num3 = date.Month * 100 + date.Day;
		if (num > num2)
		{
			if (num3 < num)
			{
				return num3 <= num2;
			}
			return true;
		}
		if (num3 >= num)
		{
			return num3 <= num2;
		}
		return false;
		static int Pick(string s, int fallback)
		{
			Match match = Regex.Match(s.Trim(), "^\\[?(\\d\\d)(\\d\\d)\\]?$");
			if (!match.Success)
			{
				return fallback;
			}
			int num4 = int.Parse(match.Groups[1].Value);
			int num5 = int.Parse(match.Groups[2].Value);
			if (num5 < 1 || num5 > 12 || num4 < 1 || num4 > 31)
			{
				return fallback;
			}
			return num5 * 100 + num4;
		}
	}
}
