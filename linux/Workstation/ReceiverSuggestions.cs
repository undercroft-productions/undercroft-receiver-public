using System;
using System.Collections.Generic;
using System.Linq;

internal static class ReceiverSuggestions
{
	internal record Suggestion(ReceiverEntry Receiver, string Reason, ReceiverEntry? Alternate = null, string AlternateReason = "");

	private static readonly string[] Aero = new string[9] { "New York Radio", "Gander Radio", "Iceland Radio", "Bodo Radio", "Bodø Radio", "Santa Maria Radio", "San Francisco Radio", "Piarco Radio", "Shanwick Radio" };

	private static string Key(ReceiverEntry r)
	{
		return r.Address.TrimEnd('/');
	}

	public static List<ReceiverEntry> Favorites(IEnumerable<ReceiverEntry> receivers, IEnumerable<string> pins)
	{
		Dictionary<string, ReceiverEntry> byAddress = receivers.Where((ReceiverEntry r) => Discovery.Validate(r.Address, out Uri _)).GroupBy<ReceiverEntry, string>(Key, StringComparer.OrdinalIgnoreCase).ToDictionary<IGrouping<string, ReceiverEntry>, string, ReceiverEntry>((IGrouping<string, ReceiverEntry> g) => g.Key, (IGrouping<string, ReceiverEntry> g) => g.First(), StringComparer.OrdinalIgnoreCase);
		return (from x in pins.Select((string x) => x.TrimEnd('/')).Distinct<string>(StringComparer.OrdinalIgnoreCase).Where(byAddress.ContainsKey)
			select byAddress[x]).ToList();
	}

	public static string Mode(Broadcast b)
	{
		string name = b.Name.Trim();
		if (!(b.Khz >= 2800.0) || !Aero.Any((string a) => name.Equals(a, StringComparison.OrdinalIgnoreCase) || name.StartsWith(a + " ", StringComparison.OrdinalIgnoreCase)))
		{
			return "AM";
		}
		return "USB";
	}

	internal static Transmitter? VerifiedSite(Broadcast b)
	{
		string text = b.Name.Trim();
		bool flag = text.Equals("WWVH", StringComparison.OrdinalIgnoreCase) || text.StartsWith("WWVH ", StringComparison.OrdinalIgnoreCase);
		if (flag)
		{
			double khz = b.Khz;
			bool flag2 = ((khz == 2500.0 || khz == 5000.0 || khz == 10000.0 || khz == 15000.0) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			return new Transmitter("WWVH · Kauaʻi", 21.99056, -159.76667, "NIST");
		}
		if (text.Equals("New York Radio", StringComparison.OrdinalIgnoreCase) && b.Khz == 8933.0 && (b.Target.Equals("NAO", StringComparison.OrdinalIgnoreCase) || b.Target.Equals("NAm", StringComparison.OrdinalIgnoreCase)))
		{
			return new Transmitter("Riverhead, NY", 40.881111, -72.647778, "ICAO");
		}
		flag = text.StartsWith("New York Radio", StringComparison.OrdinalIgnoreCase);
		if (flag)
		{
			double khz = b.Khz;
			bool flag2 = ((khz == 3485.0 || khz == 6604.0 || khz == 10051.0 || khz == 13270.0) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			return new Transmitter("Barnegat, NJ", 39.76, -74.23, "ICAO · approximate");
		}
		if (text.StartsWith("Santa Maria Radio", StringComparison.OrdinalIgnoreCase) && b.Khz == 8906.0)
		{
			return new Transmitter("Cabrestantes, Azores", 36.99556, -25.17056, "ICAO");
		}
		flag = text.Equals("WRMI", StringComparison.OrdinalIgnoreCase) || text.StartsWith("WRMI ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("WRMI-", StringComparison.OrdinalIgnoreCase);
		if (flag)
		{
			double khz = b.Khz;
			bool flag2 = ((khz == 5950.0 || khz == 9395.0 || khz == 15770.0) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			return new Transmitter("Okeechobee, FL", 27.46667, -80.93333, "WRMI / HFCC");
		}
		return null;
	}

	private static double Miles(ReceiverEntry r, double lat, double lon)
	{
		return Discovery.Distance(lat, lon, r.Lat.Value, r.Lon.Value);
	}

	internal static bool Hawaii(double lat, double lon)
	{
		if (lat >= 18.0 && lat <= 23.0)
		{
			if (lon >= -161.0)
			{
				return lon <= -154.0;
			}
			return false;
		}
		return false;
	}

	private static bool HawaiianListing(Broadcast b)
	{
		if (!b.Country.Trim().Equals("HWA", StringComparison.OrdinalIgnoreCase) && !b.Name.Trim().Equals("Radio Hawaii", StringComparison.OrdinalIgnoreCase))
		{
			return b.Name.StartsWith("WWVH", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	internal static bool ListeningBroadcast(Broadcast b)
	{
		if (Mode(b) != "AM")
		{
			return false;
		}
		string n = b.Name.ToUpperInvariant();
		if (new string[12]
		{
			"VOLMET", "UNID", "HFDL", "NAVTEX", "WEFAX", "WEATHERFAX", "RTTY", "UTILITY", "MILITARY", " NUMBERS",
			"STANAG", " COAST GUARD"
		}.Any((string x) => n.Contains(x, StringComparison.Ordinal)))
		{
			return false;
		}
		double khz = b.Khz;
		if (khz >= 2300.0 && (khz <= 2610.0 || (khz >= 3200.0 && (khz <= 3400.0 || (khz >= 3900.0 && (khz <= 4000.0 || (khz >= 4750.0 && (khz <= 5060.0 || (khz >= 5800.0 && (khz <= 6300.0 || (khz >= 7200.0 && (khz <= 7600.0 || (khz >= 9300.0 && (khz <= 10000.0 || (khz >= 11500.0 && (khz <= 12200.0 || (khz >= 13500.0 && (khz <= 13900.0 || (khz >= 15000.0 && (khz <= 15900.0 || (khz >= 17400.0 && (khz <= 18000.0 || (khz >= 18890.0 && (khz <= 19020.0 || (khz >= 21450.0 && (khz <= 21900.0 || (khz >= 25600.0 && khz <= 26100.0)))))))))))))))))))))))))))
		{
			return true;
		}
		return false;
	}

	private static double? Direction(ReceiverEntry r)
	{
		string text = r.Name.ToUpperInvariant();
		if (text.Contains("EUROPE V BEAM"))
		{
			return 50.0;
		}
		if (text.Contains("NORTHEAST BEVERAGE"))
		{
			return 45.0;
		}
		if (text.Contains("SOUTH BEVERAGE"))
		{
			return 180.0;
		}
		if (text.Contains("KFS") && text.Contains("SOUTHWEST"))
		{
			return 222.0;
		}
		if (text.Contains("KFS") && text.Contains("SOUTHEAST"))
		{
			return 135.0;
		}
		if (text.Contains("KFS") && text.Contains("NORTHWEST"))
		{
			return 278.0;
		}
		return null;
	}

	private static double Bearing(double lat, double lon, double y, double x)
	{
		double num = Math.PI / 180.0;
		double num2 = lat * num;
		double num3 = y * num;
		double num4 = (x - lon) * num;
		return (Math.Atan2(Math.Sin(num4) * Math.Cos(num3), Math.Cos(num2) * Math.Sin(num3) - Math.Sin(num2) * Math.Cos(num3) * Math.Cos(num4)) / num + 360.0) % 360.0;
	}

	private static double Difference(double a, double b)
	{
		return Math.Abs((a - b + 540.0) % 360.0 - 180.0);
	}

	private static double AntennaCost(ReceiverEntry rx, Transmitter? tx)
	{
		double? num = Direction(rx);
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			if ((object)tx == null)
			{
				return 180.0;
			}
			double num2 = Difference(valueOrDefault, Bearing(rx.Lat.Value, rx.Lon.Value, tx.Lat, tx.Lon));
			return (num2 <= 55.0) ? (-45) : ((num2 <= 85.0) ? 70 : 450);
		}
		return 0.0;
	}

	private static bool KfsSouthwest(ReceiverEntry r)
	{
		if (r.Name.Contains("KFS", StringComparison.OrdinalIgnoreCase))
		{
			return Direction(r) == 222.0;
		}
		return false;
	}

	public static Suggestion? For(Broadcast b, IEnumerable<ReceiverEntry> receivers, IEnumerable<string> pins, Hfcc? hfcc = null)
	{
		if (!double.IsFinite(b.Khz) || b.Khz < 10.0 || b.Khz > 30000.0)
		{
			return null;
		}
		HashSet<string> starred = new HashSet<string>(pins.Select((string s) => s.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
		ReceiverEntry[] array = receivers.Where(delegate(ReceiverEntry r)
		{
			if (r.Protocol == "KiwiSDR")
			{
				double? lat = r.Lat;
				if (lat.HasValue)
				{
					double valueOrDefault = lat.GetValueOrDefault();
					if (valueOrDefault >= -90.0 && valueOrDefault <= 90.0)
					{
						lat = r.Lon;
						if (lat.HasValue)
						{
							valueOrDefault = lat.GetValueOrDefault();
							Uri uri;
							if (valueOrDefault >= -180.0 && valueOrDefault <= 180.0)
							{
								return Discovery.Validate(r.Address, out uri);
							}
						}
					}
				}
			}
			return false;
		}).DistinctBy<ReceiverEntry, string>(Key, StringComparer.OrdinalIgnoreCase).ToArray();
		if (array.Length == 0)
		{
			return null;
		}
		(Transmitter? Site, bool Ambiguous) obj = hfcc?.Match(b) ?? (null, false);
		Transmitter item = obj.Site;
		bool item2 = obj.Ambiguous;
		Transmitter site = VerifiedSite(b) ?? item;
		(double lat, double lon, string name)[] targets = (from t in b.Target.Split(new char[3] { '/', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(Region)
			where t.HasValue
			select t.Value).Distinct().ToArray();
		if (targets.Length == 0 && b.Target.Equals("NAO", StringComparison.OrdinalIgnoreCase))
		{
			targets = new(double, double, string)[1] { (43.5, -60.0, "North Atlantic target") };
		}
		if (((object)site != null && Hawaii(site.Lat, site.Lon)) || ((object)site == null && HawaiianListing(b)))
		{
			Transmitter origin = site ?? new Transmitter("Hawaiʻi area", 21.4, -157.9, "location estimate");
			ReceiverEntry receiverEntry = (from rx in array
				where Hawaii(rx.Lat.Value, rx.Lon.Value)
				orderby Miles(rx, origin.Lat, origin.Lon) - Bonus(rx)
				select rx).FirstOrDefault();
			ReceiverEntry receiverEntry2 = array.FirstOrDefault(KfsSouthwest);
			if ((object)receiverEntry != null)
			{
				return new Suggestion(receiverEntry, $"Island receiver · about {Miles(receiverEntry, origin.Lat, origin.Lon):0} mi from {origin.Name}", receiverEntry2, "California antenna aimed toward Hawaiʻi");
			}
			if ((object)receiverEntry2 != null)
			{
				return new Suggestion(receiverEntry2, "No island receiver listed · California antenna aimed toward Hawaiʻi");
			}
			return null;
		}
		if ((object)site != null)
		{
			(ReceiverEntry Rx, double Distance)[] array2 = (from rx in array
				select (Rx: rx, Distance: Miles(rx, site.Lat, site.Lon)) into x
				orderby Math.Floor(x.Distance / 20.0), AntennaCost(x.Rx, site) + x.Distance - Bonus(x.Rx), x.Rx.Name
				select x).ToArray();
			(ReceiverEntry Rx, double Distance) closest = array2[0];
			ReceiverEntry target = ((targets.Length == 0) ? null : (from x in array2
				where x.Distance >= 140.0 && x.Distance <= 5600.0 && AntennaCost(x.Rx, site) < 300.0
				select x.Rx).OrderBy(TargetCost).FirstOrDefault());
			if (Mode(b) == "AM" && (object)target != null && Different(target, closest.Rx))
			{
				string item3 = targets.OrderBy(((double lat, double lon, string name) t) => Miles(target, t.lat, t.lon)).First().name;
				return new Suggestion(target, item3 + " · from " + site.Name, closest.Rx, $"{closest.Distance:0} mi from {site.Name} · {site.Source}");
			}
			(ReceiverEntry, double)[] source = array2.Where(((ReceiverEntry Rx, double Distance) x) => Different(x.Rx, closest.Rx) && AntennaCost(x.Rx, site) < 300.0).ToArray();
			(ReceiverEntry, double) tuple = ((targets.Length != 0) ? source.OrderBy(((ReceiverEntry Rx, double Distance) x) => TargetCost(x.Rx)) : source.OrderBy(((ReceiverEntry Rx, double Distance) x) => Math.Abs(x.Distance - 480.0))).FirstOrDefault();
			return new Suggestion(closest.Rx, $"Near {site.Name} · {closest.Distance:0} mi · {site.Source}", tuple.Item1, "Different location · another path");
		}
		bool flag = targets.Length == 0;
		if (!flag)
		{
			bool flag2;
			switch (b.Target.Trim().ToUpperInvariant())
			{
			case "NAM":
			case "USA":
			case "ENA":
			case "ENAM":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag)
		{
			return null;
		}
		ReceiverEntry best = array.OrderBy(TargetCost).First();
		string item4 = targets.OrderBy(((double lat, double lon, string name) t) => Miles(best, t.lat, t.lon)).First().name;
		ReceiverEntry alternate = array.Where((ReceiverEntry rx) => Different(rx, best) && !Direction(rx).HasValue).OrderBy(TargetCost).FirstOrDefault();
		return new Suggestion(best, (item2 ? "Multiple transmitter sites" : "Transmitter site unverified") + " · " + item4, alternate, "Different location within the target region estimate");
		double Bonus(ReceiverEntry rx)
		{
			return starred.Contains(Key(rx)) ? 12 : 0;
		}
		static bool Different(ReceiverEntry a, ReceiverEntry z)
		{
			return Miles(a, z.Lat.Value, z.Lon.Value) >= 100.0;
		}
		double TargetCost(ReceiverEntry rx)
		{
			if (targets.Length != 0)
			{
				return targets.Min(((double lat, double lon, string name) t) => Miles(rx, t.lat, t.lon)) + AntennaCost(rx, site) - Bonus(rx);
			}
			return double.PositiveInfinity;
		}
	}

	private static (double lat, double lon, string name)? Region(string code)
	{
		switch (code.ToLowerInvariant())
		{
		case "nam":
		case "ena":
		case "usa":
		case "enam":
			return (39.29, -76.61, "North American target");
		case "cna":
		case "can":
		case "cnam":
			return (45.0, -85.0, "Central North American target");
		case "wna":
		case "wnam":
			return (39.0, -119.0, "Western North American target");
		case "cam":
		case "car":
			return (19.0, -83.0, "Central America / Caribbean target");
		case "sam":
		case "esam":
			return (-15.0, -51.0, "South American target");
		case "wsam":
			return (-15.0, -74.0, "Western South American target");
		case "weu":
		case "eu":
			return (49.0, 8.0, "European target");
		case "neu":
			return (58.0, 16.0, "Northern European target");
		case "eeu":
			return (50.0, 21.0, "Eastern European target");
		case "seu":
			return (42.0, 15.0, "Southern European target");
		case "waf":
		case "af":
			return (9.0, -2.0, "African target");
		case "naf":
			return (30.0, 18.0, "Northern African target");
		case "saf":
			return (-26.0, 26.0, "Southern African target");
		case "eaf":
			return (1.0, 36.0, "Eastern African target");
		case "me":
			return (33.0, 43.0, "Middle Eastern target");
		case "sas":
			return (23.0, 80.0, "South Asian target");
		case "eas":
		case "fe":
			return (35.0, 136.0, "East Asian target");
		case "seas":
			return (13.0, 105.0, "Southeast Asian target");
		case "au":
		case "oc":
			return (-28.0, 146.0, "Oceania target");
		case "nz":
			return (-41.0, 173.0, "New Zealand target");
		default:
			return null;
		}
	}
}
