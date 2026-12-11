using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KiwiDX;

internal sealed class OpenWebRxClient : IAsyncDisposable
{
	private readonly ClientWebSocket socket = new ClientWebSocket();

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private readonly CancellationTokenSource audioDeadline;

	private readonly TimeSpan audioIdleLimit;

	private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);

	private readonly TaskCompletionSource ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	private OpenWebRxAdpcm audioCodec = new OpenWebRxAdpcm();

	private Task? receiving;

	private string audioCompression = "none";

	private string fftCompression = "none";

	private bool started;

	private bool audioReceived;

	private bool spectrumReceived;

	private double center;

	private double rate;

	private double frequency;

	private double viewCenter;

	private double viewSpan;

	private string mode = "usb";

	private string sdrId = "";

	private string profileId = "";

	private int width = 2400;

	private readonly object state = new object();

	public string ProfileId => sdrId + "|" + profileId;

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

	public double Center
	{
		get
		{
			lock (state)
			{
				return center;
			}
		}
	}

	public double SampleRate
	{
		get
		{
			lock (state)
			{
				return rate;
			}
		}
	}

	public double Frequency
	{
		get
		{
			lock (state)
			{
				return frequency;
			}
		}
	}

	public event Action<byte[]>? Audio;

	public event Action<double>? Level;

	public event Action<byte[]>? Spectrum;

	public event Action<string>? Status;

	public event Action<double, double, double>? Configuration;

	public event Action<(string Id, string Name)[]>? Profiles;

	public event Action<string, string>? Details;

	public OpenWebRxClient(TimeSpan? audioIdleLimit = null)
	{
		this.audioIdleLimit = audioIdleLimit ?? TimeSpan.FromSeconds(18L);
		audioDeadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
	}

	public async Task ConnectAsync(string address, double hz, string modulation, int bandwidth, CancellationToken cancellationToken = default(CancellationToken))
	{
		if (!double.IsFinite(hz) || hz <= 0.0)
		{
			throw new ArgumentException("Invalid frequency.");
		}
		frequency = hz;
		mode = modulation;
		width = bandwidth;
		Uri uri = new Uri(address.TrimEnd('/') + "/");
		UriBuilder uriBuilder = new UriBuilder(new Uri(uri, "ws/"))
		{
			Scheme = ((uri.Scheme == "https") ? "wss" : "ws")
		};
		socket.Options.SetRequestHeader("Origin", uri.GetLeftPart(UriPartial.Authority));
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(20L));
		await socket.ConnectAsync(uriBuilder.Uri, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
		await SendText("SERVER DE CLIENT client=UndercroftReceiver type=receiver", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
		await Send(new
		{
			type = "connectionproperties",
			@params = new
			{
				output_rate = 12000,
				hd_output_rate = 12000
			}
		}, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
		receiving = Task.Run((Func<Task?>)Receive);
		try
		{
			await ready.Task.WaitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch
		{
			stop.Cancel();
			socket.Abort();
			throw;
		}
	}

	private Task Send(object value, CancellationToken token = default(CancellationToken))
	{
		return SendText(JsonSerializer.Serialize(value), token);
	}

	private async Task SendText(string value, CancellationToken token = default(CancellationToken))
	{
		if (!token.CanBeCanceled)
		{
			token = audioDeadline.Token;
		}
		await sendLock.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			await socket.SendAsync(Encoding.UTF8.GetBytes(value), WebSocketMessageType.Text, endOfMessage: true, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			sendLock.Release();
		}
	}

	private async Task Receive()
	{
		_ = 1;
		try
		{
			byte[] buffer = new byte[65536];
			while (!stop.IsCancellationRequested)
			{
				audioDeadline.Token.ThrowIfCancellationRequested();
				using MemoryStream message = new MemoryStream();
				WebSocketReceiveResult webSocketReceiveResult;
				do
				{
					webSocketReceiveResult = await socket.ReceiveAsync(buffer, audioDeadline.Token).ConfigureAwait(continueOnCapturedContext: false);
					if (webSocketReceiveResult.MessageType == WebSocketMessageType.Close)
					{
						throw new IOException("Receiver closed the connection.");
					}
					message.Write(buffer, 0, webSocketReceiveResult.Count);
					if (message.Length > 4194304)
					{
						throw new IOException("Receiver packet too large.");
					}
				}
				while (!webSocketReceiveResult.EndOfMessage);
				byte[] array = message.ToArray();
				if (webSocketReceiveResult.MessageType == WebSocketMessageType.Text)
				{
					await Text(Encoding.UTF8.GetString(array)).ConfigureAwait(continueOnCapturedContext: false);
				}
				else
				{
					Binary(array);
				}
			}
		}
		catch (Exception ex)
		{
			if (!stop.IsCancellationRequested)
			{
				ready.TrySetException(ex);
				stop.Cancel();
				socket.Abort();
				this.Status?.Invoke("Connection lost: " + ((ex is OperationCanceledException) ? "OpenWebRX audio stalled. Try reconnecting or choosing another profile." : ex.Message));
			}
		}
	}

	private async Task Text(string text)
	{
		if (text.StartsWith("CLIENT DE SERVER", StringComparison.Ordinal))
		{
			return;
		}
		using JsonDocument doc = JsonDocument.Parse(text);
		JsonElement rootElement = doc.RootElement;
		if (rootElement.ValueKind != JsonValueKind.Object || !rootElement.TryGetProperty("type", out var value) || value.ValueKind != JsonValueKind.String || !rootElement.TryGetProperty("value", out var value2))
		{
			return;
		}
		string text2 = value.GetString();
		if (text2 == null)
		{
			return;
		}
		switch (text2.Length)
		{
		default:
			return;
		case 6:
			switch (text2[0])
			{
			case 'c':
			{
				if (!(text2 == "config"))
				{
					break;
				}
				if (value2.TryGetProperty("sdr_id", out var value4))
				{
					sdrId = value4.ToString();
				}
				if (value2.TryGetProperty("profile_id", out var value5))
				{
					profileId = value5.ToString();
				}
				if (value2.TryGetProperty("profile_id", out var _))
				{
					audioCodec = new OpenWebRxAdpcm();
				}
				lock (state)
				{
					if (value2.TryGetProperty("audio_compression", out var value7))
					{
						audioCompression = value7.GetString() ?? "none";
					}
					if (value2.TryGetProperty("fft_compression", out var value8))
					{
						fftCompression = value8.GetString() ?? "none";
					}
					if (value2.TryGetProperty("center_freq", out var value9))
					{
						center = value9.GetDouble();
					}
					if (value2.TryGetProperty("samp_rate", out var value10))
					{
						rate = value10.GetDouble();
					}
					if (rate > 0.0 && (frequency < center - rate / 2.0 || frequency > center + rate / 2.0))
					{
						frequency = center;
					}
				}
				string text3 = audioCompression;
				bool flag = ((text3 == "none" || text3 == "adpcm") ? true : false);
				bool flag2 = !flag;
				if (!flag2)
				{
					string text4 = fftCompression;
					bool flag3 = ((text4 == "none" || text4 == "adpcm") ? true : false);
					flag2 = !flag3;
				}
				if (flag2)
				{
					throw new NotSupportedException("Unsupported OpenWebRX compression.");
				}
				if (!double.IsFinite(center) || !double.IsFinite(rate) || rate < 0.0 || rate > 10000000000.0)
				{
					throw new IOException("Invalid receiver frequency range.");
				}
				if (rate > 0.0)
				{
					if (!started)
					{
						started = true;
						await Send(new
						{
							type = "dspcontrol",
							action = "start"
						}).ConfigureAwait(continueOnCapturedContext: false);
					}
					await SendTuning().ConfigureAwait(continueOnCapturedContext: false);
					this.Configuration?.Invoke(Center, SampleRate, Frequency);
				}
				break;
			}
			case 's':
			{
				if (text2 == "smeter" && value2.ValueKind == JsonValueKind.Number && value2.TryGetDouble(out var value3) && value3 > 0.0 && double.IsFinite(value3))
				{
					this.Level?.Invoke(10.0 * Math.Log10(value3));
				}
				break;
			}
			}
			return;
		case 8:
		{
			if (!(text2 == "profiles") || value2.ValueKind != JsonValueKind.Array)
			{
				return;
			}
			Action<(string, string)[]> action = this.Profiles;
			if (action == null)
			{
				return;
			}
			List<(string, string)> list = new List<(string, string)>();
			foreach (JsonElement item in value2.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var value11) || value11.ValueKind != JsonValueKind.String || !item.TryGetProperty("name", out var value12) || value12.ValueKind != JsonValueKind.String)
				{
					continue;
				}
				string text5 = value11.GetString();
				if (text5 != null && text5.Length > 0)
				{
					string text6 = value12.GetString();
					if (text6 != null && text6.Length > 0)
					{
						list.Add((text5, text6));
					}
				}
			}
			action(list.ToArray());
			return;
		}
		case 16:
			if (text2 == "receiver_details" && value2.ValueKind == JsonValueKind.Object)
			{
				this.Details?.Invoke(Get("receiver_name"), "Location: " + Get("receiver_location") + Environment.NewLine + "Antenna: " + Get("receiver_antenna"));
			}
			return;
		case 9:
			if (!(text2 == "sdr_error"))
			{
				return;
			}
			break;
		case 17:
			if (!(text2 == "demodulator_error"))
			{
				return;
			}
			break;
		case 7:
			if (!(text2 == "backoff"))
			{
				return;
			}
			break;
		}
		throw new IOException(value2.ToString());
		string Get(string n)
		{
			if (!value2.TryGetProperty(n, out var value13))
			{
				return "Not reported";
			}
			return value13.ToString();
		}
	}

	private void Binary(byte[] data)
	{
		if (data.Length < 2)
		{
			return;
		}
		if (data[0] == 2)
		{
			byte[] array = ((audioCompression == "adpcm") ? audioCodec.DecodeAudio(data.AsSpan(1)) : data[1..]);
			if (array.Length % 2 != 0)
			{
				throw new IOException("Invalid PCM packet.");
			}
			if (array.Length != 0)
			{
				audioDeadline.CancelAfter(audioIdleLimit);
				this.Audio?.Invoke(array);
				audioReceived = true;
			}
		}
		else if (data[0] == 1)
		{
			float[] array2 = DecodeSpectrum(data.AsSpan(1), fftCompression);
			double num;
			double num2;
			double num3;
			double num4;
			lock (state)
			{
				num = center;
				num2 = rate;
				num3 = viewCenter;
				num4 = viewSpan;
			}
			if (num2 <= 0.0)
			{
				return;
			}
			if (num4 <= 0.0)
			{
				num3 = num;
				num4 = num2;
			}
			byte[] array3 = new byte[1200];
			for (int i = 0; i < array3.Length; i++)
			{
				int num5 = (int)Math.Floor((num3 - num4 / 2.0 + (double)i * num4 / (double)array3.Length - (num - num2 / 2.0)) / num2 * (double)array2.Length);
				array3[i] = (byte)((num5 >= 0 && num5 < array2.Length) ? ((byte)Math.Clamp(Math.Round(array2[num5] + 255f), 0.0, 255.0)) : 0);
			}
			this.Spectrum?.Invoke(array3);
			spectrumReceived = true;
		}
		if (audioReceived && spectrumReceived)
		{
			ready.TrySetResult();
		}
	}

	internal static float[] DecodeSpectrum(ReadOnlySpan<byte> data, string compression)
	{
		if (compression == "adpcm")
		{
			short[] array = new OpenWebRxAdpcm().Decode(data);
			if (array.Length < 10)
			{
				throw new IOException("Invalid compressed spectrum.");
			}
			return (from v in array.Skip(10)
				select (float)v / 100f).ToArray();
		}
		if (data.Length % 4 != 0)
		{
			throw new IOException("Invalid spectrum packet.");
		}
		float[] array2 = new float[data.Length / 4];
		for (int num = 0; num < array2.Length; num++)
		{
			array2[num] = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(num * 4, 4));
			if (!float.IsFinite(array2[num]))
			{
				array2[num] = -255f;
			}
		}
		return array2;
	}

	private Task SendTuning()
	{
		lock (state)
		{
			string mod = mode;
			double offset_freq = frequency - center;
			int low_cut;
			if (mode == "lsb")
			{
				low_cut = -width;
			}
			else
			{
				string text = mode;
				bool flag = ((text == "usb" || text == "cw") ? true : false);
				low_cut = ((!flag) ? (-width / 2) : 0);
			}
			int high_cut;
			if (mode == "lsb")
			{
				high_cut = 0;
			}
			else
			{
				string text = mode;
				bool flag = ((text == "usb" || text == "cw") ? true : false);
				high_cut = (flag ? width : (width / 2));
			}
			return Send(new
			{
				type = "dspcontrol",
				@params = new { mod, offset_freq, low_cut, high_cut }
			});
		}
	}

	private async void Command(Func<Task> command)
	{
		try
		{
			await command().ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			if (!stop.IsCancellationRequested)
			{
				this.Status?.Invoke("OpenWebRX: " + ex.Message);
			}
		}
	}

	public void Tune(double? hz = null, string? modulation = null, int? bandwidth = null)
	{
		lock (state)
		{
			if (hz.HasValue)
			{
				if (rate > 0.0 && Math.Abs(hz.Value - center) > rate / 2.0)
				{
					this.Status?.Invoke("Frequency outside the active profile. Select an OpenWebRX profile from Receiver.");
					this.Configuration?.Invoke(center, rate, frequency);
					return;
				}
				frequency = hz.Value;
			}
			if (modulation != null)
			{
				mode = modulation;
			}
			if (bandwidth.HasValue)
			{
				width = bandwidth.Value;
			}
		}
		if (started)
		{
			Command(SendTuning);
		}
	}

	public void SetView(double c, double span)
	{
		lock (state)
		{
			viewCenter = c;
			viewSpan = span;
		}
	}

	public void SelectProfile(string id)
	{
		Command(async delegate
		{
			started = false;
			if (ready.Task.IsCompletedSuccessfully)
			{
				audioDeadline.CancelAfter(audioIdleLimit);
			}
			await Send(new
			{
				type = "selectprofile",
				@params = new
				{
					profile = id
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
		});
	}

	public async ValueTask DisposeAsync()
	{
		stop.Cancel();
		socket.Abort();
		if (receiving != null)
		{
			await receiving.ConfigureAwait(continueOnCapturedContext: false);
		}
		socket.Dispose();
		sendLock.Dispose();
		audioDeadline.Dispose();
		stop.Dispose();
	}
}
