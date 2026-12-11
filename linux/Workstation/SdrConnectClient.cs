using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

internal sealed class SdrConnectClient : IPreviewReceiverClient, IAsyncDisposable
{
	private readonly record struct Settings(long Hertz, string Mode, int Bandwidth);

	private const int MaximumMessageBytes = 1048576;

	private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(12L);

	private readonly ClientWebSocket socket = new ClientWebSocket();

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private readonly CancellationTokenSource audioDeadline;

	private readonly TimeSpan audioIdleLimit;

	private readonly TaskCompletionSource firstAudio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly Channel<Settings> tuning = Channel.CreateBounded<Settings>(new BoundedChannelOptions(1)
	{
		SingleReader = true,
		FullMode = BoundedChannelFullMode.DropOldest
	});

	private readonly SdrConnectAudio audioFormat = new SdrConnectAudio();

	private readonly object sync = new object();

	private Task? receiving;

	private Task? sending;

	private Settings current;

	private double center;

	private double sampleRate;

	private double frequency;

	private double viewCenter;

	private double viewSpan;

	private double requestedCenter;

	private bool gotSpectrum;

	private int disposing;

	private int streamReady;

	private int failureReported;

	public bool IsConnected
	{
		get
		{
			if (socket.State == WebSocketState.Open)
			{
				return !stop.IsCancellationRequested;
			}
			return false;
		}
	}

	public int AudioSampleRate => 12000;

	public double Center
	{
		get
		{
			lock (sync)
			{
				return center;
			}
		}
	}

	public double SampleRate
	{
		get
		{
			lock (sync)
			{
				return sampleRate;
			}
		}
	}

	public double Frequency
	{
		get
		{
			lock (sync)
			{
				return frequency;
			}
		}
	}

	public event Action<byte[]>? Audio;

	public event Action<byte[]>? Spectrum;

	public event Action<double>? Level;

	public event Action<string>? Status;

	public event Action<string>? Disconnected;

	public event Action<double, double, double>? Configuration;

	public SdrConnectClient(TimeSpan? audioIdleLimit = null)
	{
		this.audioIdleLimit = audioIdleLimit ?? TimeSpan.FromSeconds(18L);
		audioDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
	}

	public static Uri Endpoint(string address)
	{
		bool flag = !Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri result);
		if (!flag)
		{
			bool flag2;
			switch (result.Scheme)
			{
			case "ws":
			case "wss":
			case "http":
			case "https":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (flag || string.IsNullOrEmpty(result.Host) || result.UserInfo.Length != 0 || result.Query.Length != 0 || result.Fragment.Length != 0)
		{
			throw new ArgumentException("Enter an SDRconnect WebSocket URL such as ws://127.0.0.1:5454.");
		}
		UriBuilder uriBuilder = new UriBuilder(result);
		UriBuilder uriBuilder2 = uriBuilder;
		string scheme = result.Scheme;
		flag = ((scheme == "wss" || scheme == "https") ? true : false);
		uriBuilder2.Scheme = (flag ? "wss" : "ws");
		UriBuilder uriBuilder3 = uriBuilder;
		if (result.IsDefaultPort && !HasPort(address))
		{
			uriBuilder3.Port = 5454;
		}
		return uriBuilder3.Uri;
		static bool HasPort(string text)
		{
			ReadOnlySpan<char> span = text.Trim().AsSpan();
			span = span.Slice(span.IndexOf("://".AsSpan(), StringComparison.Ordinal) + 3);
			int num = span.IndexOf('/');
			if (num >= 0)
			{
				span = span.Slice(0, num);
			}
			int num2 = span.LastIndexOf(']');
			return span.Slice(num2 + 1).Contains(':');
		}
	}

	Task IPreviewReceiverClient.ConnectAsync(string address, double hz, string mode, int bandwidth)
	{
		return ConnectAsync(address, hz, mode, bandwidth, CancellationToken.None);
	}

	public async Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken = default(CancellationToken))
	{
		current = Validate(hz, mode, bandwidth);
		frequency = current.Hertz;
		Uri uri = Endpoint(address);
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
		timeout.CancelAfter(StartupLimit);
		try
		{
			await socket.ConnectAsync(uri, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			receiving = Receive();
			await Send("device_stream_enable", "", "true", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			await ApplyTuning(current, default(Settings), timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			string[] array = new string[3] { "device_center_frequency", "device_vfo_frequency", "device_sample_rate" };
			foreach (string property in array)
			{
				await Send("get_property", property, "", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
			await Send("spectrum_enable", "", "true", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			await Send("audio_stream_enable", "", "true", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			await firstAudio.Task.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			Interlocked.Exchange(ref streamReady, 1);
			if (!IsConnected)
			{
				throw new IOException("SDRconnect closed the connection during startup.");
			}
			sending = SendTuning();
			bool flag;
			lock (sync)
			{
				flag = gotSpectrum;
			}
			if (!flag)
			{
				this.Status?.Invoke("My Shack audio connected; waiting for SDRconnect spectrum.");
			}
		}
		catch (Exception) when (firstAudio.Task.IsFaulted)
		{
			await firstAudio.Task.ConfigureAwait(continueOnCapturedContext: false);
			throw;
		}
		catch (OperationCanceledException) when (!stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			Stop();
			throw new TimeoutException("No audio from SDRconnect. Enable its WebSocket API, select the RSP1B, and check it can play in SDRconnect.");
		}
		catch (WebSocketException innerException)
		{
			Stop();
			throw new IOException("Could not reach SDRconnect. Check the WebSocket API address and port.", innerException);
		}
		catch
		{
			Stop();
			throw;
		}
	}

	public void Tune(double hz, string mode, int bandwidth)
	{
		if (Volatile.Read(in streamReady) == 0 || !IsConnected)
		{
			return;
		}
		try
		{
			tuning.Writer.TryWrite(Validate(hz, mode, bandwidth));
		}
		catch (ArgumentException ex)
		{
			this.Status?.Invoke(ex.Message);
		}
	}

	private static Settings Validate(double hz, string mode, int bandwidth)
	{
		bool flag = !double.IsFinite(hz);
		if (!flag)
		{
			bool flag2 = ((hz < 1000.0 || hz > 2000000000.0) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			throw new ArgumentException("Tune between 1 kHz and 2 GHz for the RSP1B.");
		}
		string text = mode.ToUpperInvariant();
		string text2;
		if (text != null)
		{
			int length = text.Length;
			if (length != 2)
			{
				if (length == 3)
				{
					switch (text[0])
					{
					case 'S':
						break;
					case 'U':
						goto IL_0102;
					case 'L':
						goto IL_0112;
					case 'N':
						goto IL_0122;
					case 'W':
						goto IL_0132;
					default:
						goto IL_0155;
					}
					if (text == "SAM")
					{
						goto IL_014b;
					}
				}
			}
			else
			{
				char c = text[0];
				if (c != 'A')
				{
					if (c != 'C')
					{
						if (c == 'F' && text == "FM")
						{
							text2 = "NFM";
							goto IL_0160;
						}
					}
					else if (text == "CW")
					{
						goto IL_014b;
					}
				}
				else if (text == "AM")
				{
					goto IL_014b;
				}
			}
		}
		goto IL_0155;
		IL_0112:
		if (text == "LSB")
		{
			goto IL_014b;
		}
		goto IL_0155;
		IL_0160:
		string text3 = text2;
		int bandwidth2 = ((text3 == "WFM" && bandwidth < 80000) ? 180000 : Math.Clamp(bandwidth, 100, 250000));
		return new Settings((long)Math.Round(hz), text3, bandwidth2);
		IL_014b:
		text2 = mode.ToUpperInvariant();
		goto IL_0160;
		IL_0102:
		if (text == "USB")
		{
			goto IL_014b;
		}
		goto IL_0155;
		IL_0132:
		if (text == "WFM")
		{
			goto IL_014b;
		}
		goto IL_0155;
		IL_0122:
		if (text == "NFM")
		{
			goto IL_014b;
		}
		goto IL_0155;
		IL_0155:
		throw new ArgumentException("Unsupported SDRconnect demodulator.");
	}

	private async Task SendTuning()
	{
		_ = 2;
		try
		{
			await foreach (Settings next in tuning.Reader.ReadAllAsync(stop.Token).ConfigureAwait(continueOnCapturedContext: false))
			{
				Settings settings = current;
				if (!(next == settings))
				{
					using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
					timeout.CancelAfter(TimeSpan.FromSeconds(5L));
					await ApplyTuning(next, settings, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
					current = next;
				}
			}
		}
		catch (Exception ex) when (((ex is WebSocketException || ex is OperationCanceledException || ex is IOException || ex is ObjectDisposedException) ? 1 : 0) != 0)
		{
			if (!stop.IsCancellationRequested)
			{
				Fail("SDRconnect could no longer accept tuning commands.");
			}
		}
	}

	private async Task ApplyTuning(Settings next, Settings prior, CancellationToken token)
	{
		if (next.Hertz != prior.Hertz)
		{
			string hz = next.Hertz.ToString(CultureInfo.InvariantCulture);
			double c;
			double span;
			double num;
			lock (sync)
			{
				c = center;
				span = sampleRate;
				num = requestedCenter;

			}
			bool Fits(double mid) => mid > 0 && span > 0 && Math.Abs(next.Hertz - mid) + next.Bandwidth / 2.0 < span * .45;
			if (!Fits(c) || (num > 0.0 && !Fits(num)))
			{
				lock (sync)
				{
					requestedCenter = next.Hertz;
				}
				await Send("set_property", "device_center_frequency", hz, token).ConfigureAwait(continueOnCapturedContext: false);
			}
			await Send("set_property", "device_vfo_frequency", hz, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		if (next.Mode != prior.Mode)
		{
			await Send("set_property", "demodulator", next.Mode, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		if (next.Mode != prior.Mode || next.Bandwidth != prior.Bandwidth)
		{
			await Send("set_property", "filter_bandwidth", next.Bandwidth.ToString(CultureInfo.InvariantCulture), token).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private ValueTask Send(string type, string property, string value, CancellationToken token)
	{
		return socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new
		{
			event_type = type,
			property = property,
			value = value
		}).AsMemory(), WebSocketMessageType.Text, endOfMessage: true, token);
	}

	public void SetView(double centerHz, double spanHz)
	{
		if (!double.IsFinite(centerHz) || !double.IsFinite(spanHz) || spanHz <= 0.0)
		{
			return;
		}
		lock (sync)
		{
			viewCenter = centerHz;
			viewSpan = spanHz;
		}
	}

	private async Task Receive()
	{
		byte[] bytes = ArrayPool<byte>.Shared.Rent(32768);
		try
		{
			using MemoryStream message = new MemoryStream();
			while (!stop.IsCancellationRequested)
			{
				audioDeadline.Token.ThrowIfCancellationRequested();
				ValueWebSocketReceiveResult valueWebSocketReceiveResult = await socket.ReceiveAsync(bytes.AsMemory(), audioDeadline.Token).ConfigureAwait(continueOnCapturedContext: false);
				if (valueWebSocketReceiveResult.MessageType == WebSocketMessageType.Close)
				{
					throw new IOException("The server closed the connection.");
				}
				if (message.Length + valueWebSocketReceiveResult.Count > 1048576)
				{
					throw new IOException("SDRconnect sent an oversized message.");
				}
				message.Write(bytes, 0, valueWebSocketReceiveResult.Count);
				if (valueWebSocketReceiveResult.EndOfMessage)
				{
					Memory<byte> memory = message.GetBuffer().AsMemory(0, (int)message.Length);
					if (valueWebSocketReceiveResult.MessageType == WebSocketMessageType.Text)
					{
						ReadEvent(memory);
					}
					else
					{
						ReadBinary(memory.Span);
					}
					message.SetLength(0L);
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is JsonException || ex is WebSocketException || ex is OperationCanceledException || ex is NotSupportedException || ex is ObjectDisposedException) ? 1 : 0) != 0)
		{
			if (!stop.IsCancellationRequested)
			{
				Fail((ex is OperationCanceledException) ? "Audio stalled. Try reconnecting or checking SDRconnect." : ex.Message);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(bytes);
		}
	}

	private void ReadEvent(ReadOnlyMemory<byte> data)
	{
		using (JsonDocument jsonDocument = JsonDocument.Parse(data, new JsonDocumentOptions
		{
			MaxDepth = 8
		}))
		{
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object)
			{
				return;
			}
			JsonElement rootElement = jsonDocument.RootElement;
			bool flag;
			switch (Field(rootElement, "event_type"))
			{
			case "auth_request":
				throw new NotSupportedException("My Shack supports the SDRconnect WebSocket API, not receivers that require API authentication.");
			case "get_property_response":
			case "property_changed":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag || Field(rootElement, "device") == "secondary" || !double.TryParse(Field(rootElement, "value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || !double.IsFinite(result))
			{
				return;
			}
			string text = Field(rootElement, "property");
			if (text == "signal_power")
			{
				if (result >= -250.0 && result <= 30.0)
				{
					this.Level?.Invoke(result);
				}
				return;
			}
			double arg;
			double num3;
			double num4;
			lock (sync)
			{
				switch (text)
				{
				default:
					return;
				case "device_center_frequency":
					if (!(result > 0.0) || !(result <= 2100000000.0))
					{
						return;
					}
					center = result;
					if (requestedCenter == result)
					{
						requestedCenter = 0.0;
					}
					break;
				case "device_sample_rate":
					if (!(result > 0.0) || !(result <= 100000000.0))
					{
						return;
					}
					sampleRate = result;
					break;
				case "device_vfo_frequency":
					if (!(result > 0.0) || !(result <= 2100000000.0))
					{
						return;
					}
					frequency = result;
					break;
				}
				double num = center;
				double num2 = sampleRate;
				arg = frequency;
				num3 = num2;
				num4 = num;
			}
			if (num3 > 0.0 && num4 > 0.0)
			{
				this.Configuration?.Invoke(num4, num3, arg);
			}
		}
		static string? Field(JsonElement root, string name)
		{
			if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
			{
				return null;
			}
			return value.GetString();
		}
	}

	private void ReadBinary(ReadOnlySpan<byte> data)
	{
		if (data.Length < 2)
		{
			return;
		}
		ushort num = BinaryPrimitives.ReadUInt16LittleEndian(data);
		ReadOnlySpan<byte> readOnlySpan = data.Slice(2);
		switch (num)
		{
		case 1:
		{
			if (readOnlySpan.Length % 4 != 0)
			{
				throw new IOException("Invalid SDRconnect audio packet.");
			}
			byte[] array = audioFormat.Push(readOnlySpan);
			if (array.Length != 0)
			{
				audioDeadline.CancelAfter(audioIdleLimit);
				this.Audio?.Invoke(array);
				firstAudio.TrySetResult();
			}
			break;
		}
		case 3:
		{
			if (readOnlySpan.Length < 64)
			{
				break;
			}
			double num5;
			double num6;
			double num7;
			double num8;
			lock (sync)
			{
				double num2 = center;
				double num3 = sampleRate;
				double num4 = viewCenter;
				num5 = viewSpan;
				num6 = num4;
				num7 = num3;
				num8 = num2;
			}
			if (!(num8 <= 0.0) && !(num7 <= 0.0))
			{
				lock (sync)
				{
					gotSpectrum = true;
				}
				this.Spectrum?.Invoke(RemapSpectrum(readOnlySpan, num8, num7, num6, num5));
			}
			break;
		}
		}
	}

	internal static byte[] RemapSpectrum(ReadOnlySpan<byte> data, double center, double rate, double viewCenter, double viewSpan)
	{
		if (viewSpan <= 0.0)
		{
			viewSpan = rate;
			viewCenter = center;
		}
		byte[] array = new byte[1200];
		double num = (viewCenter - viewSpan / 2.0 - (center - rate / 2.0)) / rate;
		double num2 = viewSpan / rate;
		for (int i = 0; i < array.Length; i++)
		{
			double num3 = num + ((double)i + 0.5) * num2 / (double)array.Length;
			if (!(num3 < 0.0) && !(num3 >= 1.0))
			{
				array[i] = (byte)(105 + data[(int)(num3 * (double)data.Length)] * 85 / 255);
			}
		}
		return array;
	}

	private void Fail(string reason)
	{
		if (Interlocked.Exchange(ref failureReported, 1) == 0)
		{
			firstAudio.TrySetException(new IOException("SDRconnect: " + reason));
			Stop();
			if (Volatile.Read(in streamReady) != 0)
			{
				this.Disconnected?.Invoke("SDRconnect: " + reason);
			}
		}
	}

	private void Stop()
	{
		stop.Cancel();
		tuning.Writer.TryComplete();
		socket.Abort();
	}

	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref disposing, 1) != 0)
		{
			return;
		}
		Stop();
		try
		{
			if (receiving != null)
			{
				await receiving.ConfigureAwait(continueOnCapturedContext: false);
			}
			if (sending != null)
			{
				await sending.ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		finally
		{
			socket.Dispose();
			audioDeadline.Dispose();
			stop.Dispose();
		}
	}
}
