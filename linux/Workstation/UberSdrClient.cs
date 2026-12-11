using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ZstdSharp;

internal sealed class UberSdrClient : IPreviewReceiverClient, IAsyncDisposable
{
	internal readonly record struct Tuning(long Hz, string Mode, int Low, int High);

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(8L)
	};

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private readonly ClientWebSocket socket = new ClientWebSocket();

	private readonly Channel<Tuning> tunes = Channel.CreateBounded<Tuning>(new BoundedChannelOptions(1)
	{
		FullMode = BoundedChannelFullMode.DropOldest,
		SingleReader = true,
		SingleWriter = false
	});

	private readonly TaskCompletionSource ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly bool probe;

	private readonly TimeSpan playbackTimeout;

	private readonly byte[] pcm = new byte[131072];

	private readonly UberSdrPcm converter = new UberSdrPcm();

	private Task? receiving;

	private Task? sending;

	private int disposed;

	private int terminal;

	private int currentWidth = 5000;

	private const int ProtocolVersion = 2;

	public bool IsConnected
	{
		get
		{
			if (!stop.IsCancellationRequested && socket.State == WebSocketState.Open)
			{
				return ready.Task.IsCompletedSuccessfully;
			}
			return false;
		}
	}

	public int AudioSampleRate => 12000;

	public event Action<byte[]>? Audio;

	public event Action<byte[]>? Spectrum
	{
		add
		{
		}
		remove
		{
		}
	}

	public event Action<double>? Level
	{
		add
		{
		}
		remove
		{
		}
	}

	public event Action<string>? Disconnected;

	public event Action<string>? Status;

	internal event Action<double>? Snr;

	public UberSdrClient()
		: this(probe: false)
	{
	}

	internal UberSdrClient(bool probe, TimeSpan? playbackTimeout = null)
	{
		this.probe = probe;
		this.playbackTimeout = playbackTimeout ?? TimeSpan.FromSeconds(18L);
		if (this.playbackTimeout <= TimeSpan.Zero)
		{
			throw new ArgumentOutOfRangeException("playbackTimeout");
		}
	}

	internal static bool Supports(string mode)
	{
		return WireMode(mode) != null;
	}

	private static string? WireMode(string mode)
	{
		string text = mode.ToLowerInvariant();
		if (text != null)
		{
			int length = text.Length;
			if (length != 2)
			{
				if (length == 3)
				{
					char c = text[0];
					if ((uint)c <= 108u)
					{
						if (c != 'a')
						{
							if (c == 'c')
							{
								switch (text)
								{
								case "cwn":
								case "cwu":
									break;
								case "cwl":
									return "cwl";
								default:
									goto IL_018f;
								}
								goto IL_0177;
							}
							if (c == 'l' && (text == "lsb" || text == "lsn"))
							{
								return "lsb";
							}
						}
						else if (text == "amn")
						{
							goto IL_0157;
						}
					}
					else if (c != 'n')
					{
						switch (c)
						{
						case 's':
							if (!(text == "sam"))
							{
								break;
							}
							return "sam";
						case 'u':
							if (!(text == "usb") && !(text == "usn"))
							{
								break;
							}
							return "usb";
						}
					}
					else if (text == "nfm")
					{
						goto IL_0187;
					}
				}
			}
			else
			{
				char c = text[0];
				if (c != 'a')
				{
					if (c != 'c')
					{
						if (c == 'f' && text == "fm")
						{
							goto IL_0187;
						}
					}
					else if (text == "cw")
					{
						goto IL_0177;
					}
				}
				else if (text == "am")
				{
					goto IL_0157;
				}
			}
		}
		goto IL_018f;
		IL_018f:
		return null;
		IL_0177:
		return "cwu";
		IL_0157:
		return "am";
		IL_0187:
		return "nfm";
	}

	private static Tuning GetTuning(double hz, string mode, int width)
	{
		if (!double.IsFinite(hz) || hz < 1000.0 || hz > 1000000000.0)
		{
			throw new ArgumentOutOfRangeException("hz", "Enter a valid receiver frequency.");
		}
		string text = WireMode(mode) ?? throw new NotSupportedException("UberSDR supports AM, SAM, USB, LSB, CW, and narrow FM.");
		int value;
		if (width <= 0)
		{
			int num;
			switch (text)
			{
			case "am":
			case "sam":
				num = 6000;
				break;
			case "cwu":
			case "cwl":
				num = 500;
				break;
			case "nfm":
				num = 10000;
				break;
			default:
				num = 2700;
				break;
			}
			value = num;
		}
		else
		{
			value = width;
		}
		width = Math.Clamp(value, 100, 12000);
		(int, int) tuple;
		switch (text)
		{
		case "usb":
			tuple = (300, Math.Max(400, width));
			break;
		case "lsb":
			tuple = (-Math.Max(400, width), -300);
			break;
		case "cwu":
		case "cwl":
			tuple = (-width / 2, width / 2);
			break;
		default:
			tuple = (-width / 2, width / 2);
			break;
		}
		var (low, high) = tuple;
		return new Tuning((long)Math.Round(hz), text, low, high);
	}

	private static Uri Endpoint(Uri address, string path)
	{
		return new UriBuilder(address)
		{
			Path = address.AbsolutePath.TrimEnd('/') + "/" + path,
			Query = "",
			Fragment = ""
		}.Uri;
	}

	private static string SafeText(string? s, string fallback)
	{
		if (string.IsNullOrWhiteSpace(s))
		{
			return fallback;
		}
		return new string(s.Where((char c) => !char.IsControl(c)).Take(220).ToArray());
	}

	private static string? StringProperty(JsonElement e, string key)
	{
		if (!e.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return value.GetString();
	}

	private static async Task RegisterAsync(Uri root, string session, CancellationToken ct)
	{
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, Endpoint(root, "connection"));
		request.Headers.UserAgent.ParseAdd("UndercroftReceiver/1.1");
		request.Content = JsonContent.Create(new
		{
			user_session_id = session
		});
		using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		bool flag = !response.IsSuccessStatusCode;
		if (flag)
		{
			HttpStatusCode statusCode = response.StatusCode;
			bool flag2 = ((statusCode == HttpStatusCode.Forbidden || statusCode == HttpStatusCode.TooManyRequests || statusCode == HttpStatusCode.ServiceUnavailable) ? true : false);
			flag = !flag2;
		}
		if (flag)
		{
			throw new IOException($"UberSDR session request failed (HTTP {(int)response.StatusCode}).");
		}
		using MemoryStream storage = new MemoryStream();
		using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		byte[] b = new byte[4096];
		int num;
		while ((num = await stream.ReadAsync(b.AsMemory(), ct).ConfigureAwait(continueOnCapturedContext: false)) > 0)
		{
			if (storage.Length + num > 32768)
			{
				throw new IOException("UberSDR session response is too large.");
			}
			storage.Write(b, 0, num);
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(storage.ToArray(), new JsonDocumentOptions
		{
			MaxDepth = 16
		});
		JsonElement rootElement = jsonDocument.RootElement;
		if (!response.IsSuccessStatusCode || !rootElement.TryGetProperty("allowed", out var value) || value.ValueKind != JsonValueKind.True)
		{
			throw new IOException(SafeText(StringProperty(rootElement, "reason"), "UberSDR did not admit the session (it may be full or private)."));
		}
	}

	public Task ConnectAsync(string address, double hz, string mode, int bandwidth)
	{
		return ConnectAsync(address, hz, mode, bandwidth, CancellationToken.None);
	}

	internal async Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken ct)
	{
		if (!Discovery.Validate(address, out Uri root))
		{
			throw new ArgumentException("Enter an HTTP or HTTPS UberSDR address.", "address");
		}
		if (root.Query.Length > 0 || root.Fragment.Length > 0)
		{
			throw new ArgumentException("Use the receiver base address without query parameters.", "address");
		}
		Tuning tuning = GetTuning(hz, mode, bandwidth);
		currentWidth = tuning.High - tuning.Low;
		string session = Guid.NewGuid().ToString();
		using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(probe ? 6 : 13));
		CancellationToken token = deadline.Token;
		try
		{
			await RegisterAsync(root, session, token).ConfigureAwait(continueOnCapturedContext: false);
			string query = FormattableString.Invariant($"frequency={tuning.Hz}&mode={tuning.Mode}&bandwidthLow={tuning.Low}&bandwidthHigh={tuning.High}&format=pcm-zstd&version={2}&user_session_id={session}");
			UriBuilder uriBuilder = new UriBuilder(Endpoint(root, "ws"))
			{
				Scheme = ((root.Scheme == "https") ? "wss" : "ws"),
				Query = query
			};
			socket.Options.SetRequestHeader("Origin", root.GetLeftPart(UriPartial.Authority));
			socket.Options.SetRequestHeader("User-Agent", "UndercroftReceiver/1.1");
			socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20L);
			await socket.ConnectAsync(uriBuilder.Uri, token).ConfigureAwait(continueOnCapturedContext: false);
			receiving = Task.Run((Func<Task?>)ReceiveAsync);
			await ready.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: false);
			if (!probe)
			{
				sending = Task.Run((Func<Task?>)SendTuningAsync);
			}
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested && !stop.IsCancellationRequested)
		{
			Shutdown();
			throw new TimeoutException("The UberSDR receiver did not send audio in time.");
		}
		catch
		{
			Shutdown();
			throw;
		}
	}

	public void Tune(double hz, string mode, int bandwidth)
	{
		if (!IsConnected)
		{
			return;
		}
		try
		{
			tunes.Writer.TryWrite(GetTuning(hz, mode, bandwidth));
		}
		catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException) ? 1 : 0) != 0)
		{
			this.Status?.Invoke(ex.Message);
		}
	}

	public void SetView(double centerHz, double spanHz)
	{
	}

	private async Task SendTuningAsync()
	{
		_ = 2;
		try
		{
			while (await tunes.Reader.WaitToReadAsync(stop.Token).ConfigureAwait(continueOnCapturedContext: false))
			{
				await Task.Delay(120, stop.Token).ConfigureAwait(continueOnCapturedContext: false);
				if (tunes.Reader.TryRead(out var item))
				{
					Volatile.Write(ref currentWidth, item.High - item.Low);
					byte[] array = JsonSerializer.SerializeToUtf8Bytes(new
					{
						type = "tune",
						frequency = item.Hz,
						mode = item.Mode,
						bandwidthLow = item.Low,
						bandwidthHigh = item.High
					});
					await socket.SendAsync(array.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, stop.Token).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
		}
		catch (Exception ex)
		{
			Fail(ex);
		}
	}

	private async Task ReceiveAsync()
	{
		try
		{
			using Decompressor zstd = new Decompressor();
			byte[] frame = new byte[131072];
			long lastAudio = Environment.TickCount64;
			while (!stop.IsCancellationRequested)
			{
				TimeSpan timeSpan = (probe ? TimeSpan.FromSeconds(7L) : (playbackTimeout - TimeSpan.FromMilliseconds(Environment.TickCount64 - lastAudio)));
				if (timeSpan <= TimeSpan.Zero)
				{
					throw new IOException("Timed out waiting for audio.");
				}
				using CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
				idle.CancelAfter(timeSpan);
				CancellationToken token = idle.Token;
				int length = 0;
				ValueWebSocketReceiveResult valueWebSocketReceiveResult;
				do
				{
					if (length == frame.Length)
					{
						throw new IOException("UberSDR sent an oversized packet.");
					}
					valueWebSocketReceiveResult = await socket.ReceiveAsync(frame.AsMemory(length), token).ConfigureAwait(continueOnCapturedContext: false);
					if (valueWebSocketReceiveResult.MessageType == WebSocketMessageType.Close)
					{
						throw new IOException("The receiver closed this session.");
					}
					length += valueWebSocketReceiveResult.Count;
				}
				while (!valueWebSocketReceiveResult.EndOfMessage);
				if (length == 0)
				{
					continue;
				}
				if (valueWebSocketReceiveResult.MessageType == WebSocketMessageType.Text)
				{
					using JsonDocument jsonDocument = JsonDocument.Parse(frame.AsMemory(0, length), new JsonDocumentOptions
					{
						MaxDepth = 16
					});
					JsonElement rootElement = jsonDocument.RootElement;
					if (StringProperty(rootElement, "type") == "error")
					{
						string text = SafeText(StringProperty(rootElement, "error"), "The receiver rejected the request.");
						if (!ready.Task.IsCompletedSuccessfully)
						{
							throw new IOException(text);
						}
						this.Status?.Invoke(text);
					}
				}
				else
				{
					int length2 = zstd.Unwrap(frame.AsSpan(0, length), pcm);
					if (Decode(pcm.AsSpan(0, length2)))
					{
						lastAudio = Environment.TickCount64;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Fail(ex);
		}
	}

	private bool Decode(ReadOnlySpan<byte> bytes)
	{
		if (!converter.TryDecode(bytes, probe, out byte[] audio, out double power, out double noise, out int version))
		{
			return false;
		}
		if (probe || audio.Length != 0)
		{
			ready.TrySetResult();
		}
		if (!probe && audio.Length != 0)
		{
			this.Audio?.Invoke(audio);
		}
		if (double.IsFinite(power) && double.IsFinite(noise) && power > -998.0 && noise > -998.0)
		{
			int val = Volatile.Read(in currentWidth);
			double num = power - noise - ((version == 2) ? (10.0 * Math.Log10(Math.Max(1, val))) : 0.0);
			if (double.IsFinite(num) && num >= -80.0 && num <= 100.0)
			{
				this.Snr?.Invoke(num);
			}
		}
		if (!probe)
		{
			return audio.Length != 0;
		}
		return true;
	}

	private void Fail(Exception ex)
	{
		if (!stop.IsCancellationRequested && Interlocked.Exchange(ref terminal, 1) == 0)
		{
			string text = ((ex is OperationCanceledException) ? "Timed out waiting for audio." : SafeText(ex.Message, "Receiver connection ended."));
			bool isCompletedSuccessfully = ready.Task.IsCompletedSuccessfully;
			ready.TrySetException(new IOException(text, ex));
			Shutdown();
			if (isCompletedSuccessfully && Volatile.Read(in disposed) == 0)
			{
				this.Disconnected?.Invoke("UberSDR: " + text);
			}
		}
	}

	private void Shutdown()
	{
		stop.Cancel();
		tunes.Writer.TryComplete();
		socket.Abort();
	}

	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref disposed, 1) == 0)
		{
			Shutdown();
			if (receiving != null)
			{
				await receiving.ConfigureAwait(continueOnCapturedContext: false);
			}
			if (sending != null)
			{
				await sending.ConfigureAwait(continueOnCapturedContext: false);
			}
			socket.Dispose();
			stop.Dispose();
		}
	}
}
