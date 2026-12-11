using System;
using System.Globalization;

internal static class SchedulePresentation
{
	public static ListingTime At(Broadcast row, DateTimeOffset now)
	{
		now = now.ToUniversalTime();
		if (row.IsOn(now))
		{
			return new ListingTime(ListingState.ScheduledNow);
		}
		int result = default(int);
		bool flag = row.Hours.Length != 9 || !int.TryParse(row.Hours.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out result);
		if (!flag)
		{
			bool flag2 = ((result < 0 || result > 2359) ? true : false);
			flag = flag2;
		}
		if (flag || result % 100 >= 60)
		{
			return new ListingTime(ListingState.NotScheduled);
		}
		DateTimeOffset dateTimeOffset = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddHours(result / 100).AddMinutes(result % 100);
		if (dateTimeOffset <= now)
		{
			dateTimeOffset = dateTimeOffset.AddDays(1.0);
		}
		if (!row.IsOn(dateTimeOffset))
		{
			return new ListingTime(ListingState.NotScheduled);
		}
		return new ListingTime(ListingState.Upcoming, dateTimeOffset);
	}

	public static bool TryFrequency(string query, out double khz)
	{
		khz = 0.0;
		query = query.Trim();
		bool flag = query.EndsWith("MHz", StringComparison.OrdinalIgnoreCase);
		if (flag || query.EndsWith("kHz", StringComparison.OrdinalIgnoreCase))
		{
			string text = query;
			query = text.Substring(0, text.Length - 3).TrimEnd();
		}
		if (!double.TryParse(query, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out khz) || !double.IsFinite(khz) || khz <= 0.0)
		{
			return false;
		}
		if (flag)
		{
			khz *= 1000.0;
		}
		if (double.IsFinite(khz))
		{
			return khz <= 6000000.0;
		}
		return false;
	}

	public static string Source(FeedStamp? stamp, string season, bool offline, DateTimeOffset now)
	{
		if ((object)stamp == null)
		{
			return "Cached listings · age unknown";
		}
		string text = FeedState.Age(stamp, now);
		if (stamp.Key == "Imported")
		{
			return "Imported · " + text;
		}
		string value = ((stamp.Key != season) ? " · previous season" : ((!FeedState.Fresh(stamp, season, TimeSpan.FromHours(36), now)) ? " · stale" : ""));
		return $"EiBi {stamp.Key.ToUpperInvariant()} · {text}{value}" + (offline ? " · offline cache" : "");
	}
}
