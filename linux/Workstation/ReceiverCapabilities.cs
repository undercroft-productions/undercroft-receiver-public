using System;

internal static class ReceiverCapabilities
{
	public static bool IsPreview(string protocol)
	{
		switch (protocol)
		{
		case "UberSDR":
		case "SDRconnect":
		case "FM-DX":
			return true;
		default:
			return false;
		}
	}

	public static (double Min, double Max) Range(string protocol)
	{
		(int, int) tuple = protocol switch
		{
			"FM-DX" => (87500, 108000),
			"SDRconnect" => (1, 2000000),
			"OpenWebRX" => (10, 6000000),
			_ => (10, 30000),
		};
		return (Min: tuple.Item1, Max: tuple.Item2);
	}

	public static bool Accepts(string protocol, double khz)
	{
		var (num, num2) = Range(protocol);
		if (double.IsFinite(khz) && khz >= num)
		{
			return khz <= num2;
		}
		return false;
	}

	public static string Mode(string protocol, string mode)
	{
		if (!(protocol == "FM-DX"))
		{
			if (!(mode == "WFM") || !(protocol != "SDRconnect"))
			{
				return mode;
			}
			return "AM";
		}
		return "WFM";
	}

	public static bool TryAddress(string protocol, string input, out Uri uri)
	{
		Uri result = default(Uri);
		bool flag = protocol == "SDRconnect" && Uri.TryCreate(input, UriKind.Absolute, out result);
		if (flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "ws" || scheme == "wss") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			uri = result;
			if (result.Host.Length > 0 && result.UserInfo.Length == 0)
			{
				return result.Fragment.Length == 0;
			}
			return false;
		}
		return Discovery.Validate(input, out uri);
	}
}
