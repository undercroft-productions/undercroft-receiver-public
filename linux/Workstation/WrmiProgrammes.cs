using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

internal sealed class WrmiProgrammes
{
	private record Slot(int Start, int? End, string[] Titles, int[] Frequencies);

	public record Listing(string? Title, char System);

	private const string Download = "https://docs.google.com/spreadsheets/d/1pcIEX8kisrOPqlXHDAq6gympKUgDj0SIb96qce2kGGQ/export?format=xlsx";

	private const int Limit = 4000000;

	private static readonly HttpClient Http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(18L)
	};

	private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

	private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");

	private static readonly string[] Formats = new string[4] { "h:mm tt", "h:mmtt", "hh:mm tt", "hh:mmtt" };

	private readonly Dictionary<(int Khz, int Hour), char> master = new Dictionary<(int, int), char>();

	private readonly Dictionary<char, (bool ET, List<Slot> Slots)> programmes = new Dictionary<char, (bool, List<Slot>)>();

	public int Count => programmes.Count;

	public static async Task<byte[]> Fetch()
	{
		using HttpResponseMessage res = await Http.GetAsync("https://docs.google.com/spreadsheets/d/1pcIEX8kisrOPqlXHDAq6gympKUgDj0SIb96qce2kGGQ/export?format=xlsx", HttpCompletionOption.ResponseHeadersRead);
		res.EnsureSuccessStatusCode();
		using Stream src = await res.Content.ReadAsStreamAsync();
		using MemoryStream dst = new MemoryStream();
		using CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(18L));
		byte[] buffer = new byte[16384];
		int num;
		while ((num = await src.ReadAsync(buffer, stop.Token)) > 0)
		{
			if (dst.Length + num > 4000000)
			{
				throw new InvalidDataException("WRMI workbook is larger than expected.");
			}
			dst.Write(buffer, 0, num);
		}
		return dst.ToArray();
	}

	private static XDocument Xml(ZipArchive z, string path)
	{
		ZipArchiveEntry? obj = z.GetEntry(path) ?? throw new InvalidDataException("WRMI workbook missing a schedule table.");
		if (obj.Length > 4000000)
		{
			throw new InvalidDataException("WRMI worksheet is larger than expected.");
		}
		using Stream input = obj.Open();
		using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
		{
			DtdProcessing = DtdProcessing.Prohibit,
			XmlResolver = null,
			MaxCharactersInDocument = 4000000L
		});
		return XDocument.Load(reader);
	}

	private static (int R, int C) Locator(string s)
	{
		int num = 0;
		int i;
		for (i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c < 'A' || c > 'Z')
			{
				break;
			}
			num = 26 * num + s[i] - 65 + 1;
		}
		if (!int.TryParse(s.AsSpan(i), out var result))
		{
			return (R: 0, C: 0);
		}
		return (R: result, C: num);
	}

	public static WrmiProgrammes Parse(byte[] bytes)
	{
		if (bytes.Length > 4000000)
		{
			throw new InvalidDataException("WRMI workbook is larger than expected.");
		}
		Dictionary<(int R, int C), string> cells;
		WrmiProgrammes output;
		char system;
		bool ready;
		bool et;
		List<Slot> slots;
		using (MemoryStream stream = new MemoryStream(bytes, writable: false))
		{
			using ZipArchive zipArchive = new ZipArchive(stream, ZipArchiveMode.Read);
			string[] array = ((zipArchive.GetEntry("xl/sharedStrings.xml") == null) ? Array.Empty<string>() : (from x in Xml(zipArchive, "xl/sharedStrings.xml").Descendants(Ns + "si")
				select string.Concat(from t in x.Descendants(Ns + "t")
					select t.Value)).ToArray());
			XDocument xDocument = Xml(zipArchive, "xl/worksheets/sheet1.xml");
			cells = new Dictionary<(int, int), string>();
			foreach (XElement item6 in xDocument.Descendants(Ns + "c"))
			{
				(int, int) key = Locator(((string?)item6.Attribute("r")) ?? "");
				int item = key.Item1;
				bool flag = ((item < 1 || item > 2000) ? true : false);
				bool flag2 = flag;
				if (!flag2)
				{
					int item2 = key.Item2;
					bool flag3 = ((item2 < 1 || item2 > 26) ? true : false);
					flag2 = flag3;
				}
				if (flag2)
				{
					continue;
				}
				string text = ((string?)item6.Attribute("t")) ?? "";
				string text2 = item6.Element(Ns + "v")?.Value ?? "";
				if (text == "s" && int.TryParse(text2, out var result) && result >= 0 && result < array.Length)
				{
					text2 = array[result];
				}
				if (text == "inlineStr")
				{
					text2 = string.Concat(from t in item6.Descendants(Ns + "t")
						select t.Value);
				}
				text2 = text2.Trim();
				item = text2.Length;
				if (item > 0 && item <= 300)
				{
					cells[key] = text2;
				}
			}
			foreach (XElement item7 in xDocument.Descendants(Ns + "mergeCell"))
			{
				string[] array2 = (((string?)item7.Attribute("ref")) ?? "").Split(':');
				if (array2.Length != 2)
				{
					continue;
				}
				(int, int) key2 = Locator(array2[0]);
				(int, int) tuple = Locator(array2[1]);
				if (key2.Item2 >= 2 && tuple.Item2 <= 8 && key2.Item1 == tuple.Item1 && cells.TryGetValue(key2, out string value))
				{
					for (int num = key2.Item2 + 1; num <= tuple.Item2; num++)
					{
						cells.TryAdd((key2.Item1, num), value);
					}
				}
			}
			output = new WrmiProgrammes();
			int num2 = cells.Keys.Select(((int R, int C) x) => x.R).DefaultIfEmpty(0).Max();
			(int, (int, Match)[]) tuple2 = (from num4 in Enumerable.Range(1, Math.Min(50, num2))
				select ((int r, (int c, Match m)[] cols))(r: num4, cols: (from num5 in Enumerable.Range(2, 22)
					select (c: num5, m: Regex.Match(At(num4, num5), "^([0-9]{4,5})\\s*kHz$", RegexOptions.IgnoreCase)) into x
					where x.m.Success
					select x).ToArray())).FirstOrDefault(((int r, (int c, Match m)[] cols) x) => x.cols.Length >= 4);
			if (tuple2.Item2 == null)
			{
				return output;
			}
			for (int num3 = tuple2.Item1 + 2; num3 < Math.Min(num2, tuple2.Item1 + 105); num3++)
			{
				if (!Clock(At(num3, 1), et: false, out var minute) || minute >= 1440 || minute % 60 != 0)
				{
					continue;
				}
				(int, Match)[] item3 = tuple2.Item2;
				for (int item = 0; item < item3.Length; item++)
				{
					(int, Match) tuple3 = item3[item];
					int item4 = tuple3.Item1;
					Match item5 = tuple3.Item2;
					string text3 = At(num3, item4).ToUpperInvariant();
					if (text3.Length == 1)
					{
						char c = text3[0];
						if (c >= 'A' && c <= 'Z')
						{
							output.master[(int.Parse(item5.Groups[1].Value, CultureInfo.InvariantCulture), minute / 60)] = text3[0];
						}
					}
				}
			}
			system = '\0';
			ready = false;
			et = false;
			slots = new List<Slot>();
			int r;
			for (r = tuple2.Item1 + 100; r <= num2; r++)
			{
				string text4 = At(r, 1);
				Match match = Regex.Match(text4, "^WRMI System ([A-Z]) Schedule", RegexOptions.IgnoreCase);
				if (match.Success)
				{
					Save();
					system = char.ToUpperInvariant(match.Groups[1].Value[0]);
					ready = false;
					slots = new List<Slot>();
					continue;
				}
				bool flag2 = At(r, 2) == "Monday" && At(r, 8) == "Sunday";
				if (flag2)
				{
					bool flag = ((text4 == "UTC" || text4 == "ET") ? true : false);
					flag2 = flag;
				}
				if (flag2)
				{
					et = text4 == "ET";
					ready = system != '\0';
				}
				else
				{
					if (!ready)
					{
						continue;
					}
					string[] array3 = text4.Split(new char[3] { '-', '–', '—' }, 2, StringSplitOptions.TrimEntries);
					if (Clock(array3[0], et, out var minute2) && minute2 < 1440)
					{
						int minute3;
						int? end = ((array3.Length > 1 && Clock(array3[1], et, out minute3)) ? new int?(minute3) : ((int?)null));
						int[] frequencies = (from Match m in Regex.Matches(At(r, 9), "\\b[0-9]{4,5}\\b")
							select int.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
						slots.Add(new Slot(minute2, end, (from c2 in Enumerable.Range(2, 7)
							select At(r, c2)).ToArray(), frequencies));
					}
				}
			}
			Save();
			return output;
		}
		string At(int item6, int item7)
		{
			if (!cells.TryGetValue((item6, item7), out string value2))
			{
				return "";
			}
			return value2;
		}
		void Save()
		{
			if (ready && system != 0 && slots.Count > 0)
			{
				output.programmes[system] = (et, slots);
			}
		}
	}

	private static bool Clock(string s, bool et, out int minute)
	{
		minute = 0;
		if (et)
		{
			if (!DateTime.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var result))
			{
				return false;
			}
			minute = result.Hour * 60 + result.Minute;
			return true;
		}
		if (s.Length != 4 || !int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var result2) || result2 > 2400 || result2 % 100 >= 60)
		{
			return false;
		}
		minute = result2 / 100 * 60 + result2 % 100;
		return true;
	}

	public Listing? Find(int khz, DateTimeOffset instant)
	{
		if (!master.TryGetValue((khz, instant.UtcDateTime.Hour), out var value))
		{
			return null;
		}
		if (!programmes.TryGetValue(value, out (bool, List<Slot>) value2))
		{
			return new Listing(null, value);
		}
		DateTime dateTime = (value2.Item1 ? TimeZoneInfo.ConvertTime(instant, Eastern).DateTime : instant.UtcDateTime);
		List<Slot> item = value2.Item2;
		int num = dateTime.Hour * 60 + dateTime.Minute;
		for (int i = 0; i < item.Count; i++)
		{
			Slot slot = item[i];
			int num2 = slot.End ?? ((i + 1 < item.Count) ? item[i + 1].Start : 1440);
			int num3 = (num2 - slot.Start + 1440) % 1440;
			if (num3 == 0 || num3 > 180)
			{
				continue;
			}
			bool num4;
			if (num2 <= slot.Start)
			{
				if (num >= slot.Start)
				{
					goto IL_013c;
				}
				num4 = num >= num2;
			}
			else
			{
				if (num < slot.Start)
				{
					continue;
				}
				num4 = num >= num2;
			}
			if (num4)
			{
				continue;
			}
			goto IL_013c;
			IL_013c:
			if (slot.Frequencies.Length != 0 && !slot.Frequencies.Contains(khz))
			{
				continue;
			}
			DayOfWeek dayOfWeek = ((num2 < slot.Start && num < num2) ? dateTime.AddDays(-1.0).DayOfWeek : dateTime.DayOfWeek);
			string text = slot.Titles[(int)(dayOfWeek + 6) % 7];
			bool flag = text.Length > 0;
			if (flag)
			{
				bool flag2;
				switch (text)
				{
				case "-":
				case "Off Air":
				case "OFF AIR":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = !flag2;
			}
			if (flag)
			{
				return new Listing(text, value);
			}
		}
		return new Listing(null, value);
	}
}
