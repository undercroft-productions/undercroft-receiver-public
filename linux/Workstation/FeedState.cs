using System;

internal static class FeedState
{
	public static bool NorthAmerica(string target)
	{
		bool flag = target.Contains("NAm", StringComparison.OrdinalIgnoreCase);
		if (!flag)
		{
			bool flag2;
			switch (target.Trim().ToUpperInvariant())
			{
			case "ENA":
			case "WNA":
			case "CNA":
			case "USA":
			case "CAN":
			case "CAM":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		return flag;
	}

	public static bool Fresh(FeedStamp? stamp, string key, TimeSpan ttl, DateTimeOffset now)
	{
		if ((object)stamp != null && stamp.Key == key && now >= stamp.CheckedAt)
		{
			return now - stamp.CheckedAt < ttl;
		}
		return false;
	}

	public static string Age(FeedStamp? stamp, DateTimeOffset now)
	{
		if ((object)stamp == null)
		{
			return "cached";
		}
		TimeSpan timeSpan = now - stamp.CheckedAt;
		if (timeSpan < TimeSpan.Zero)
		{
			return "cached";
		}
		if (timeSpan.TotalMinutes < 2.0)
		{
			return "just updated";
		}
		if (!(timeSpan.TotalHours < 1.0))
		{
			if (!(timeSpan.TotalDays < 1.0))
			{
				return $"{(int)timeSpan.TotalDays}d ago";
			}
			return $"{(int)timeSpan.TotalHours}h ago";
		}
		return $"{(int)timeSpan.TotalMinutes}m ago";
	}
}
