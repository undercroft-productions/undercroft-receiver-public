internal sealed record WeatherPlace(string Label, double Latitude, double Longitude)
{
	public override string ToString()
	{
		return Label;
	}
}
