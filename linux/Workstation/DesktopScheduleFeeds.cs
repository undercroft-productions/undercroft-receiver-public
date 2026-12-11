using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;

internal sealed class DesktopScheduleFeeds(string folder)
{
	private sealed record Cached(string Key, DateTimeOffset At, string Raw);

	private const int MaxCacheBytes = 8000000;

	private const string WbcqKey = "wbcq-guide-v1";

	private static readonly TimeSpan FreshFor = TimeSpan.FromHours(36);

	private WrmiProgrammes? wrmi;

	private WbcqGuide? wbcq;

	private FeedStamp? wrmiStamp;

	private FeedStamp? wbcqStamp;

	private Hfcc? sites;

	private string? siteSeason;

	public Hfcc? Sites
	{
		get
		{
			if (!(siteSeason == Discovery.Season(DateTime.UtcNow)))
			{
				return null;
			}
			return sites;
		}
	}

	public FeedStamp? ScheduleStamp { get; private set; }

	public IReadOnlyList<Broadcast> Rows { get; private set; } = Array.Empty<Broadcast>();

	public bool Offline { get; private set; }

	private string PathFor(string key)
	{
		return Path.Combine(folder, "schedule-" + key + ".json");
	}

	private static bool Expected(Exception e)
	{
		if (e is IOException || e is InvalidDataException || e is HttpRequestException || e is UnauthorizedAccessException || e is FormatException || e is OperationCanceledException || e is JsonException || e is XmlException || e is RegexMatchTimeoutException)
		{
			return true;
		}
		return false;
	}

	private void Save(string name, FeedStamp stamp, string raw)
	{
		string text = null;
		try
		{
			byte[] array = JsonSerializer.SerializeToUtf8Bytes(new Cached(stamp.Key, stamp.CheckedAt, raw));
			if (array.Length <= 8000000)
			{
				Directory.CreateDirectory(folder);
				string text2 = PathFor(name);
				text = text2 + "." + Guid.NewGuid().ToString("N") + ".tmp";
				File.WriteAllBytes(text, array);
				File.Move(text, text2, overwrite: true);
				text = null;
			}
		}
		catch (Exception e) when (Expected(e))
		{
		}
		finally
		{
			if (text != null)
			{
				try
				{
					File.Delete(text);
				}
				catch (Exception e2) when (Expected(e2))
				{
				}
			}
		}
	}

	private Cached? Read(string name)
	{
		try
		{
			string text = PathFor(name);
			return (File.Exists(text) && new FileInfo(text).Length <= 8000000) ? JsonSerializer.Deserialize<Cached>(File.ReadAllBytes(text)) : null;
		}
		catch (Exception e) when (Expected(e))
		{
			return null;
		}
	}

	public void LoadCached()
	{
		string text = Discovery.Season(DateTime.UtcNow);
		Cached cached = Read("eibi");
		if ((object)cached != null && cached.Raw != null && cached.Key != null)
		{
			try
			{
				List<Broadcast> list = Discovery.ParseSchedule(cached.Raw);
				if (list.Count > 0)
				{
					Rows = list;
					ScheduleStamp = new FeedStamp(cached.Key, cached.At);
				}
			}
			catch (Exception e) when (Expected(e))
			{
			}
		}
		Cached cached2 = Read("hfcc");
		if ((object)cached2 != null && cached2.Raw != null && cached2.Key == text)
		{
			try
			{
				sites = Hfcc.Read(Convert.FromBase64String(cached2.Raw), text);
				siteSeason = text;
			}
			catch (Exception e2) when (Expected(e2))
			{
			}
		}
		Cached cached3 = Read("wrmi");
		if ((object)cached3 != null && cached3.Raw != null && cached3.Key == text)
		{
			try
			{
				wrmi = WrmiProgrammes.Parse(Convert.FromBase64String(cached3.Raw));
				wrmiStamp = new FeedStamp(cached3.Key, cached3.At);
			}
			catch (Exception e3) when (Expected(e3))
			{
			}
		}
		Cached cached4 = Read("wbcq");
		if ((object)cached4 != null && cached4.Raw != null && cached4.Key == "wbcq-guide-v1")
		{
			try
			{
				wbcq = WbcqGuide.Parse(cached4.Raw);
				wbcqStamp = new FeedStamp(cached4.Key, cached4.At);
			}
			catch (Exception e4) when (Expected(e4))
			{
			}
		}
	}

	private async Task Try<T>(Func<Task<T>> fetch, Action<T> put, Action? failure = null)
	{
		try
		{
			put(await fetch());
		}
		catch (Exception e) when (Expected(e))
		{
			failure?.Invoke();
		}
	}

	public async Task RefreshAsync()
	{
		string season = Discovery.Season(DateTime.UtcNow);
		InlineArray4<Task> buffer = default(InlineArray4<Task>);
		buffer[0] = Try(async () => await Discovery.Fetch("http://www.eibispace.de/dx/sked-" + season + ".csv", latin1: true), delegate(string raw)
		{
			SetSchedule(raw, season);
			Offline = false;
		}, delegate
		{
			Offline = true;
		});
		buffer[1] = Try(async () => await Hfcc.Fetch(season), delegate(byte[] bytes)
		{
			Hfcc hfcc = Hfcc.Read(bytes, season);
			if (hfcc.ScheduleCount >= 100 && hfcc.SiteCount >= 10)
			{
				sites = hfcc;
				siteSeason = season;
				Save("hfcc", new FeedStamp(season, DateTimeOffset.UtcNow), Convert.ToBase64String(bytes));
			}
		});
		buffer[2] = Try(WrmiProgrammes.Fetch, delegate(byte[] bytes)
		{
			WrmiProgrammes wrmiProgrammes = WrmiProgrammes.Parse(bytes);
			if (wrmiProgrammes.Count != 0)
			{
				wrmi = wrmiProgrammes;
				wrmiStamp = new FeedStamp(season, DateTimeOffset.UtcNow);
				Save("wrmi", wrmiStamp, Convert.ToBase64String(bytes));
			}
		});
		buffer[3] = Try(async () => await Discovery.Fetch("https://www.wbcq.com/schedule/", latin1: true), delegate(string raw)
		{
			WbcqGuide wbcqGuide = WbcqGuide.Parse(raw);
			if (wbcqGuide.Count != 0)
			{
				wbcq = wbcqGuide;
				wbcqStamp = new FeedStamp("wbcq-guide-v1", DateTimeOffset.UtcNow);
				Save("wbcq", wbcqStamp, raw);
			}
		});
		await Task.WhenAll(buffer);
	}

	private void SetSchedule(string raw, string key)
	{
		List<Broadcast> list = Discovery.ParseSchedule(raw);
		if (list.Count == 0)
		{
			throw new InvalidDataException("No usable EiBi listings.");
		}
		Rows = list;
		ScheduleStamp = new FeedStamp(key, DateTimeOffset.UtcNow);
		Save("eibi", ScheduleStamp, raw);
	}

	public void Import(byte[] data)
	{
		if (data.Length > 3000000)
		{
			throw new InvalidDataException("The schedule file is too large.");
		}
		string text = Encoding.UTF8.GetString(data).TrimStart('\ufeff');
		if (text.Contains('\ufffd'))
		{
			text = Encoding.Latin1.GetString(data);
		}
		SetSchedule(text, "Imported");
		Offline = false;
	}

	public string Source(DateTimeOffset now)
	{
		return SchedulePresentation.Source(ScheduleStamp, Discovery.Season(now.UtcDateTime), Offline, now);
	}

	public (string? Title, string Detail)? Programme(Broadcast b, DateTimeOffset now)
	{
		if (b.Khz != Math.Truncate(b.Khz) || !b.IsOn(now))
		{
			return null;
		}
		string text = b.Name.Trim();
		if (text.StartsWith("WBCQ", StringComparison.OrdinalIgnoreCase) && FeedState.Fresh(wbcqStamp, "wbcq-guide-v1", FreshFor, now))
		{
			WbcqGuide.MatchResult matchResult = wbcq?.At((int)b.Khz, now);
			if ((object)matchResult != null)
			{
				return (matchResult.Title, matchResult.Ambiguous ? "WBCQ guide · overlapping listings" : "WBCQ official schedule");
			}
		}
		string key = Discovery.Season(now.UtcDateTime);
		if (text.StartsWith("WRMI", StringComparison.OrdinalIgnoreCase) && FeedState.Fresh(wrmiStamp, key, FreshFor, now))
		{
			WrmiProgrammes.Listing listing = wrmi?.Find((int)b.Khz, now);
			if ((object)listing != null)
			{
				return (listing.Title, (listing.Title == null) ? $"WRMI SYSTEM {listing.System} · title not listed" : $"WRMI SYSTEM {listing.System} schedule");
			}
		}
		return null;
	}
}
