using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal sealed class Hfcc
{
	private readonly record struct Assignment(int Start, int End, string Broadcaster, Transmitter Site);

	private readonly Dictionary<int, List<Assignment>> byKhz = new Dictionary<int, List<Assignment>>();

	private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(18L)
	};

	private const int MaxArchive = 4000000;

	public int SiteCount { get; private set; }

	public int ScheduleCount { get; private set; }

	public static async Task<byte[]> Fetch(string season)
	{
		if (!Regex.IsMatch(season, "^[ab][0-9]{2}$"))
		{
			throw new ArgumentException("Unexpected HFCC season.");
		}
		using HttpResponseMessage response = await Client.GetAsync("https://new.hfcc.org/data/" + season + "/index.phtml", HttpCompletionOption.ResponseHeadersRead);
		response.EnsureSuccessStatusCode();
		Encoding uTF = Encoding.UTF8;
		Match match = Regex.Match(uTF.GetString(await ReadLimited(await response.Content.ReadAsStreamAsync())), "href=\"(" + season + "allx[0-9]*\\.zip)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		if (!match.Success)
		{
			throw new InvalidDataException("No seasonal HFCC package was listed.");
		}
		using HttpResponseMessage archive = await Client.GetAsync("https://new.hfcc.org/data/" + season + "/" + match.Groups[1].Value, HttpCompletionOption.ResponseHeadersRead);
		archive.EnsureSuccessStatusCode();
		return await ReadLimited(await archive.Content.ReadAsStreamAsync());
	}

	private static async Task<byte[]> ReadLimited(Stream input)
	{
		using CancellationTokenSource cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15L));
		using MemoryStream output = new MemoryStream();
		byte[] buffer = new byte[16384];
		int num;
		while ((num = await input.ReadAsync(buffer, cancel.Token)) > 0)
		{
			if (output.Length + num > 4000000)
			{
				throw new InvalidDataException("HFCC file exceeds the expected size.");
			}
			output.Write(buffer, 0, num);
		}
		return output.ToArray();
	}

	public static Hfcc Read(byte[] data, string season)
	{
		if (data.Length > 4000000)
		{
			throw new InvalidDataException("HFCC package is too large.");
		}
		using MemoryStream stream = new MemoryStream(data, writable: false);
		using ZipArchive zipArchive = new ZipArchive(stream, ZipArchiveMode.Read);
		ZipArchiveEntry? zipArchiveEntry = zipArchive.Entries.FirstOrDefault((ZipArchiveEntry e) => e.Name.Equals("site.txt", StringComparison.OrdinalIgnoreCase));
		ZipArchiveEntry zipArchiveEntry2 = zipArchive.Entries.FirstOrDefault((ZipArchiveEntry e) => Regex.IsMatch(e.Name, "^" + Regex.Escape(season) + "all[0-9]*\\.txt$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
		if (zipArchiveEntry == null || zipArchiveEntry2 == null)
		{
			throw new InvalidDataException("The HFCC package was missing its schedule or site table.");
		}
		return Parse(ReadText(zipArchiveEntry), ReadText(zipArchiveEntry2));
	}

	private static string ReadText(ZipArchiveEntry e)
	{
		if (e.Length > 4000000)
		{
			throw new InvalidDataException("HFCC reference table exceeds the expected size.");
		}
		using Stream stream = e.Open();
		using StreamReader streamReader = new StreamReader(stream, Encoding.Latin1);
		return streamReader.ReadToEnd();
	}

	public static Hfcc Parse(string sites, string schedule)
	{
		Hfcc hfcc = new Hfcc();
		Dictionary<string, Transmitter> dictionary = new Dictionary<string, Transmitter>(StringComparer.OrdinalIgnoreCase);
		string[] array = sites.Split('\n');
		foreach (string text in array)
		{
			if (text.Length >= 51 && text[0] != ';')
			{
				string text2 = text.Substring(0, 3).Trim();
				string text3 = text.Substring(4, 30).Trim();
				if (text2.Length > 0 && text3.Length > 0 && Coordinate(text.Substring(39, 5), latitude: true, out var result) && Coordinate(text.Substring(45, 6), latitude: false, out var result2))
				{
					dictionary[text2] = new Transmitter(text3, result, result2, "HFCC");
				}
			}
		}
		hfcc.SiteCount = dictionary.Count;
		array = schedule.Split('\n');
		foreach (string text4 in array)
		{
			if (text4.Length < 120 || text4[0] == ';' || !int.TryParse(text4.AsSpan(0, 5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result3) || result3 < 2300 || result3 > 30000 || !Minutes(text4.Substring(6, 4), out var minutes) || !Minutes(text4.Substring(11, 4), out var minutes2) || !dictionary.TryGetValue(text4.Substring(47, 3).Trim(), out var value))
			{
				continue;
			}
			string text5 = text4.Substring(117, 3).Trim().ToUpperInvariant();
			if (text5.Length != 0)
			{
				if (!hfcc.byKhz.TryGetValue(result3, out List<Assignment> value2))
				{
					value2 = (hfcc.byKhz[result3] = new List<Assignment>());
				}
				value2.Add(new Assignment(minutes, minutes2, text5, value));
				hfcc.ScheduleCount++;
			}
		}
		return hfcc;
	}

	private static bool Coordinate(string s, bool latitude, out double result)
	{
		result = 0.0;
		int num = (latitude ? 2 : 3);
		if (!int.TryParse(s.Substring(0, num), out var result2) || !int.TryParse(s.Substring(num + 1), out var result3) || result3 < 0 || result3 > 59)
		{
			return false;
		}
		char c = s[num];
		bool flag2;
		if (latitude)
		{
			bool flag = ((c == 'N' || c == 'S') ? true : false);
			flag2 = !flag;
		}
		else
		{
			bool flag = ((c == 'E' || c == 'W') ? true : false);
			flag2 = !flag;
		}
		if (flag2)
		{
			return false;
		}
		double num2 = (double)result2 + (double)result3 / 60.0;
		flag2 = ((c == 'S' || c == 'W') ? true : false);
		result = num2 * (double)((!flag2) ? 1 : (-1));
		return Math.Abs(result) <= (double)(latitude ? 90 : 180);
	}

	private static bool Minutes(string s, out int minutes)
	{
		minutes = 0;
		if (s.Length != 4 || !int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result > 2400 || result % 100 >= 60)
		{
			return false;
		}
		minutes = result / 100 * 60 + result % 100;
		return true;
	}

	private static (int Start, int End)[] Spans(int start, int end)
	{
		if (end <= start)
		{
			if (start == end)
			{
				return new(int, int)[1] { (0, 1440) };
			}
			return new(int, int)[2]
			{
				(start, 1440),
				(0, end)
			};
		}
		return new(int, int)[1] { (start, end) };
	}

	public (Transmitter? Site, bool Ambiguous) Match(Broadcast b)
	{
		bool flag = b.Khz != Math.Truncate(b.Khz);
		if (!flag)
		{
			double khz = b.Khz;
			bool flag2 = ((khz < 2300.0 || khz > 30000.0) ? true : false);
			flag = flag2;
		}
		if (flag || !byKhz.TryGetValue((int)b.Khz, out List<Assignment> value) || b.Hours.Length != 9 || !Minutes(b.Hours.Substring(0, 4), out var minutes) || !Minutes(b.Hours.Substring(5), out var minutes2))
		{
			return (Site: null, Ambiguous: false);
		}
		string brc = Alias(b.Name);
		if (brc == null)
		{
			return (Site: null, Ambiguous: false);
		}
		(int Start, int End)[] requested = Spans(minutes, minutes2);
		Transmitter[] array = (from x in value
			where x.Broadcaster == brc && Spans(x.Start, x.End).Any(((int Start, int End) a) => requested.Any(((int Start, int End) y) => a.Start < y.End && y.Start < a.End))
			select x.Site).Distinct().Take(2).ToArray();
		if (array.Length != 1)
		{
			return (Site: null, Ambiguous: array.Length > 1);
		}
		return (Site: array[0], Ambiguous: false);
	}

	private static string? Alias(string label)
	{
		string n = label.Trim().ToUpperInvariant();
		if (Starts("BBC") || Starts("BBC WORLD SERVICE"))
		{
			return "BBC";
		}
		if (Starts("WRMI") || Starts("RADIO MIAMI INTERNATIONAL"))
		{
			return "RMI";
		}
		if (Starts("RADIO NEW ZEALAND") || Starts("RNZ"))
		{
			return "RNZ";
		}
		if (Starts("NHK") || Starts("RADIO JAPAN"))
		{
			return "NHK";
		}
		if (Starts("CHINA RADIO INTERNATIONAL") || Starts("CRI"))
		{
			return "CRI";
		}
		if (Starts("VOICE OF AMERICA") || Starts("VOA"))
		{
			return "VOA";
		}
		if (Starts("RADIO MARTI") || Starts("RADIO MARTÍ"))
		{
			return "RMT";
		}
		if (Starts("RADIO HABANA CUBA") || Starts("RADIO HAVANA CUBA"))
		{
			return "RHC";
		}
		if (Starts("RADIO ROMANIA") || Starts("RADIO ROMANIA INTERNATIONAL"))
		{
			return "RRO";
		}
		if (Starts("KBS WORLD") || Starts("KBS"))
		{
			return "KBS";
		}
		if (Starts("DEUTSCHE WELLE"))
		{
			return "DWL";
		}
		if (Starts("RADIO FRANCE INTERNATIONALE") || Starts("RFI"))
		{
			return "RFI";
		}
		if (Starts("RADIO VATICANA") || Starts("VATICAN RADIO"))
		{
			return "VAT";
		}
		if (Starts("VOICE OF VIETNAM"))
		{
			return "VOV";
		}
		if (Starts("VOICE OF TURKEY") || Starts("VOICE OF TÜRKİYE"))
		{
			return "TRT";
		}
		if (Starts("RADIO EXTERIOR DE ESPANA") || Starts("RADIO EXTERIOR DE ESPAÑA") || Starts("R. EXTERIOR DE ESPAÑA"))
		{
			return "REE";
		}
		if (Starts("WBCQ"))
		{
			return "BCQ";
		}
		return null;
		bool Starts(string stem)
		{
			if (!(n == stem) && !n.StartsWith(stem + " ", StringComparison.Ordinal))
			{
				return n.StartsWith(stem + "-", StringComparison.Ordinal);
			}
			return true;
		}
	}
}
