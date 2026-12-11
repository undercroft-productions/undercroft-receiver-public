using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

internal sealed class WbcqGuide
{
	private readonly record struct Slot(int Frequency, int Day, int Start, int End, string Title);

	public record MatchResult(string? Title, bool Ambiguous);

	public const string Url = "https://www.wbcq.com/schedule/";

	private static readonly string[] Week = new string[7] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

	private static readonly Regex Rows = new Regex("<tr\\b[^>]*>(.*?)</tr\\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2L));

	private static readonly Regex Cells = new Regex("<td\\b[^>]*>(.*?)</td\\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2L));

	private static readonly Regex Tags = new Regex("<[^>]+>", RegexOptions.Singleline, TimeSpan.FromSeconds(1L));

	private readonly List<Slot> slots = new List<Slot>();

	public int Count => slots.Count;

	public static WbcqGuide Parse(string html)
	{
		WbcqGuide wbcqGuide = new WbcqGuide();
		foreach (Match item in Rows.Matches(html))
		{
			MatchCollection cells = Cells.Matches(item.Groups[1].Value);
			if (cells.Count != 10 || !Read(4).Equals("UTC", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			int result;
			bool flag = !int.TryParse(Read(0), NumberStyles.None, CultureInfo.InvariantCulture, out result);
			if (!flag)
			{
				bool flag2 = ((result < 2300 || result > 30000) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				continue;
			}
			int num = Array.FindIndex(Week, (string x) => x.Equals(Read(1), StringComparison.OrdinalIgnoreCase));
			if (num >= 0 && Minute(Read(2), out var time) && Minute(Read(3), out var time2) && time < 1440 && time != time2)
			{
				string text = Read(9);
				int length = text.Length;
				if (length > 0 && length <= 180)
				{
					wbcqGuide.slots.Add(new Slot(result, num, time, time2, text));
				}
			}
			string Read(int i)
			{
				return WebUtility.HtmlDecode(Tags.Replace(cells[i].Groups[1].Value, "")).Replace('\u0092', '’').Trim();
			}
		}
		return wbcqGuide;
	}

	private static bool Minute(string raw, out int time)
	{
		time = 0;
		if (raw.Length != 4 || !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result > 2400 || result % 100 >= 60)
		{
			return false;
		}
		time = result / 100 * 60 + result % 100;
		return true;
	}

	public MatchResult? At(int freq, DateTimeOffset instant)
	{
		DateTime utcDateTime = instant.UtcDateTime;
		int day = (int)utcDateTime.DayOfWeek;
		int minute = utcDateTime.Hour * 60 + utcDateTime.Minute;
		int previous = (day + 6) % 7;
		string[] array = (from x in slots.Where(delegate(Slot x)
			{
				if (x.Frequency == freq)
				{
					if (x.End <= x.Start)
					{
						if (x.Day != day || minute < x.Start)
						{
							if (x.Day == previous)
							{
								return minute < x.End;
							}
							return false;
						}
						return true;
					}
					if (x.Day == day && minute >= x.Start)
					{
						return minute < x.End;
					}
					return false;
				}
				return false;
			})
			select x.Title).Distinct<string>(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
		return array.Length switch
		{
			1 => new MatchResult(array[0], Ambiguous: false),
			2 => new MatchResult(null, Ambiguous: true),
			_ => null,
		};
	}
}
