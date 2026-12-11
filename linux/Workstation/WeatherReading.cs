using System;
using System.Globalization;

internal sealed record WeatherReading(double TemperatureC, int Code, bool IsDay, double? ApparentC = null, double? WindKmh = null)
{
	public string Conditions
	{
		get
		{
			switch (Code)
			{
			case 0:
				return IsDay ? "Sunny" : "Clear";
			case 1:
				return "Mostly clear";
			case 2:
				return "Partly cloudy";
			case 3:
				return "Overcast";
			case 45:
			case 48:
				return "Fog";
			case 51:
			case 53:
			case 55:
				return "Drizzle";
			case 56:
			case 57:
				return "Freezing drizzle";
			case 61:
			case 63:
			case 65:
				return "Rain";
			case 66:
			case 67:
				return "Freezing rain";
			case 71:
			case 73:
			case 75:
			case 77:
				return "Snow";
			case 80:
			case 81:
			case 82:
				return "Rain showers";
			case 85:
			case 86:
				return "Snow showers";
			case 95:
				return "Thunderstorms";
			case 96:
			case 99:
				return "Thunderstorms with hail";
			default:
				return "Unknown conditions";
			}
		}
	}

	public string TemperatureText(bool fahrenheit)
	{
		return Degrees(TemperatureC, fahrenheit);
	}

	public string? FeelsLikeText(bool fahrenheit)
	{
		double? apparentC = ApparentC;
		if (apparentC.HasValue)
		{
			double valueOrDefault = apparentC.GetValueOrDefault();
			return "Feels " + Degrees(valueOrDefault, fahrenheit);
		}
		return null;
	}

	public string? WindText(bool fahrenheit)
	{
		double? windKmh = WindKmh;
		if (windKmh.HasValue)
		{
			double valueOrDefault = windKmh.GetValueOrDefault();
			return "Wind " + Math.Round(fahrenheit ? (valueOrDefault / 1.609344) : valueOrDefault, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture) + (fahrenheit ? " mph" : " km/h");
		}
		return null;
	}

	private static string Degrees(double value, bool fahrenheit)
	{
		return Math.Round(fahrenheit ? (value * 1.8 + 32.0) : value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture) + (fahrenheit ? "°F" : "°C");
	}
}
