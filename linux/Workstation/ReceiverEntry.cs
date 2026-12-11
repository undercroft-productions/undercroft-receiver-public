using System.Text.Json.Serialization;

internal record ReceiverEntry(string Name, string Address, string Protocol, string Place, double? Lat = null, double? Lon = null)
{
	[JsonIgnore]
	public double Distance
	{
		get
		{
			double? lat = Lat;
			if (lat.HasValue)
			{
				double valueOrDefault = lat.GetValueOrDefault();
				lat = Lon;
				if (lat.HasValue)
				{
					double valueOrDefault2 = lat.GetValueOrDefault();
					return Discovery.Distance(39.29, -76.61, valueOrDefault, valueOrDefault2);
				}
			}
			return double.PositiveInfinity;
		}
	}

	public override string ToString()
	{
		return Name;
	}
}
