using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class UberSdrDirectory
{
	public const string Protocol = "UberSDR";

	public const string DirectoryUrl = "https://instances.ubersdr.org/api/instances";

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(12L)
	};

	public static async Task<ReceiverEntry[]> FetchAsync(CancellationToken ct)
	{
		using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(12L));
		using HttpResponseMessage r = await Http.GetAsync("https://instances.ubersdr.org/api/instances", HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
		r.EnsureSuccessStatusCode();
		using Stream src = await r.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
		using MemoryStream sink = new MemoryStream();
		byte[] bytes = new byte[16384];
		while (true)
		{
			int num = await src.ReadAsync(bytes.AsMemory(), deadline.Token).ConfigureAwait(continueOnCapturedContext: false);
			if (num == 0)
			{
				break;
			}
			if (sink.Length + num > 2097152)
			{
				throw new IOException("UberSDR directory exceeded the size limit.");
			}
			sink.Write(bytes, 0, num);
		}
		return Parse(sink.ToArray());
	}

	internal static ReceiverEntry[] Parse(ReadOnlyMemory<byte> data)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(data, new JsonDocumentOptions
		{
			MaxDepth = 16
		});
		if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object || !jsonDocument.RootElement.TryGetProperty("instances", out var value) || value.ValueKind != JsonValueKind.Array)
		{
			throw new IOException("UberSDR did not return a receiver list.");
		}
		List<ReceiverEntry> list = new List<ReceiverEntry>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int value4 = default(int);
		foreach (JsonElement item in value.EnumerateArray().Take(2000))
		{
			if (item.ValueKind != JsonValueKind.Object || (item.TryGetProperty("is_online", out var value2) && value2.ValueKind == JsonValueKind.False))
			{
				continue;
			}
			string text = Field(item, "host", 255);
			if (text.Length == 0 || Uri.CheckHostName(text) != UriHostNameType.Dns || !text.Contains('.') || text.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			JsonElement value3;
			bool flag = !item.TryGetProperty("port", out value3) || value3.ValueKind != JsonValueKind.Number || !value3.TryGetInt32(out value4);
			if (!flag)
			{
				bool flag2 = ((value4 < 1 || value4 > 65535) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				continue;
			}
			JsonElement value5;
			string text2 = new UriBuilder((item.TryGetProperty("tls", out value5) && value5.ValueKind == JsonValueKind.True) ? "https" : "http", text, value4).Uri.AbsoluteUri.TrimEnd('/');
			if (hashSet.Add(text2))
			{
				string text3 = Field(item, "name", 100);
				string text4 = Field(item, "callsign", 24);
				if (text3.Length == 0)
				{
					text3 = ((text4.Length == 0) ? text : text4);
				}
				else if (text4.Length > 0 && !text3.Contains(text4, StringComparison.OrdinalIgnoreCase))
				{
					text3 = text4 + " · " + text3;
				}
				string place = Field(item, "location", 120);
				double? lat = Coordinate(item, "latitude", "lat", 90);
				double? lon = Coordinate(item, "longitude", "lon", 180);
				list.Add(new ReceiverEntry(text3, text2, "UberSDR", place, lat, lon));
			}
		}
		return list.ToArray();
	}

	private static double? Coordinate(JsonElement el, string primary, string alternative, int cap)
	{
		if ((!el.TryGetProperty(primary, out var value) && !el.TryGetProperty(alternative, out value)) || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var value2) || !double.IsFinite(value2) || !(Math.Abs(value2) <= (double)cap))
		{
			return null;
		}
		return value2;
	}

	private static string Field(JsonElement el, string name, int max)
	{
		if (!el.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return "";
		}
		return new string((value.GetString() ?? "").Where((char c) => !char.IsControl(c)).Take(max).ToArray()).Trim();
	}

	public static async Task<UberSdrProbeResult[]> ProbeAsync(IEnumerable<ReceiverEntry> receivers, double hz, string mode, int bandwidth, CancellationToken ct)
	{
		if (!UberSdrClient.Supports(mode))
		{
			return Array.Empty<UberSdrProbeResult>();
		}
		UberSdrProbeResult[] source = await Task.WhenAll(from r in receivers.Where((ReceiverEntry r) => r.Protocol.Equals("UberSDR", StringComparison.OrdinalIgnoreCase) && IsServiceTunnel(r.Address)).DistinctBy<ReceiverEntry, string>((ReceiverEntry r) => new Uri(r.Address).Host, StringComparer.OrdinalIgnoreCase).Take(3)
				.ToArray()
			select ProbeOneAsync(r, hz, mode, bandwidth, ct)).ConfigureAwait(continueOnCapturedContext: false);
		ct.ThrowIfCancellationRequested();
		return (from r in source.OfType<UberSdrProbeResult>()
			orderby r.SnrDb descending
			select r).ToArray();
	}

	private static bool IsServiceTunnel(string address)
	{
		if (Uri.TryCreate(address, UriKind.Absolute, out Uri result) && result.Scheme == "https" && result.IsDefaultPort && result.UserInfo.Length == 0 && result.AbsolutePath == "/" && result.Query.Length == 0 && result.Fragment.Length == 0)
		{
			return result.IdnHost.EndsWith(".tunnel.ubersdr.org", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static async Task<UberSdrProbeResult?> ProbeOneAsync(ReceiverEntry receiver, double hz, string mode, int bandwidth, CancellationToken ct)
	{
		UberSdrProbeResult result;
		await using (UberSdrClient radio = new UberSdrClient(probe: true))
		{
			object sync = new object();
			List<double> readings = new List<double>(32);
			long settleAt = Environment.TickCount64 + 200;
			radio.Snr += delegate(double v)
			{
				if (Environment.TickCount64 >= Interlocked.Read(in settleAt))
				{
					lock (sync)
					{
						if (readings.Count < 32)
						{
							readings.Add(v);
						}
					}
				}
			};
			try
			{
				await radio.ConnectAsync(receiver.Address, hz, mode, bandwidth, ct).ConfigureAwait(continueOnCapturedContext: false);
				Interlocked.Exchange(ref settleAt, Environment.TickCount64 + 200);
				lock (sync)
				{
					readings.Clear();
				}
				await Task.Delay(1100, ct).ConfigureAwait(continueOnCapturedContext: false);
				lock (sync)
				{
					if (readings.Count < 3)
					{
						result = null;
					}
					else
					{
						readings.Sort();
						result = new UberSdrProbeResult(receiver, readings[readings.Count / 2]);
					}
				}
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex2) when (((ex2 is HttpRequestException || ex2 is WebSocketException || ex2 is IOException || ex2 is TimeoutException || ex2 is JsonException || ex2 is ArgumentException || ex2 is NotSupportedException) ? 1 : 0) != 0)
			{
				result = null;
			}
		}
		return result;
	}
}
