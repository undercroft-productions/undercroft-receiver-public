using System;

internal record Broadcast(double Khz, string Hours, string Days, string Country, string Name, string Language, string Target, string From = "", string Until = "", string SiteCode = "")
{
	public bool IsOn(DateTimeOffset now)
	{
		return Discovery.IsOn(this, now.UtcDateTime);
	}
}
