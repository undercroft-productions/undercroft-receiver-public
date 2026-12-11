using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace KiwiDX;

public sealed class KiwiClient : IAsyncDisposable
{
	private readonly bool playbackEnabled;

	private static readonly HttpClient Http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(10L)
	};

	private volatile int receiverChannel = -1;

	private ClientWebSocket? audioSocket;

	private ClientWebSocket? waterfallSocket;

	private CancellationTokenSource? cancellation;

	private WaveOutEvent? audioOutput;

	private BufferedWaveProvider? audioBuffer;

	private Timer? statsTimer;

	private Timer? keepAliveTimer;

	private Timer? watchdogTimer;

	private TaskCompletionSource<bool> audioReady = NewSignal();

	private TaskCompletionSource<bool> waterfallReady = NewSignal();

	private TaskCompletionSource<string> connectionRejected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

	private long lastAudioDataTicks;

	private long lastWaterfallDataTicks;

	private int audioPlaybackRequested;

	private volatile bool connectionEstablished;

	private int waterfallUnavailable;

	private static int connectionId = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Environment.ProcessId);

	private int handlingConnectionLoss;

	private readonly object recordingSync = new object();

	private WaveFileWriter? recordingWriter;

	private string? recordingTempPath;

	private readonly SemaphoreSlim audioSendLock = new SemaphoreSlim(1, 1);

	private readonly SemaphoreSlim waterfallSendLock = new SemaphoreSlim(1, 1);

	private double frequencyHz;

	private string currentMode = "usb";

	private int lowCut = 300;

	private int highCut = 2700;

	private int currentBandwidth = 2400;

	private int waterfallZoom = 11;

	private double waterfallCenterHz = 7100000.0;

	private int waterfallMinimumDb = -150;

	private int waterfallMaximumDb = -50;

	private int audioAdpcmIndex;

	private int audioAdpcmValue;

	private static readonly int[] AdpcmIndexAdjust = new int[16]
	{
		-1, -1, -1, -1, 2, 4, 6, 8, -1, -1,
		-1, -1, 2, 4, 6, 8
	};

	private static readonly int[] AdpcmSteps = new int[89]
	{
		7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
		19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
		50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
		130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
		337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
		876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
		2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
		5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
		15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
	};

	private long audioPackets;

	private long waterfallPackets;

	private long audioBytes;

	private long waterfallBytes;

	private readonly object disconnectSync = new object();

	private Task? disconnectTask;

	public bool IsConnected
	{
		get
		{
			ClientWebSocket? clientWebSocket = audioSocket;
			if (clientWebSocket == null)
			{
				return false;
			}
			return clientWebSocket.State == WebSocketState.Open;
		}
	}

	public bool IsRecording
	{
		get
		{
			lock (recordingSync)
			{
				return recordingWriter != null;
			}
		}
	}

	public event EventHandler<(int Percent, string Stage)>? ConnectionProgress;

	public event EventHandler<byte[]>? WaterfallLine;

	public event Action<double>? Level;

	public event Action<byte[]>? DemodulatedAudio;

	public event EventHandler<string>? WaterfallUnavailable;

	public event EventHandler<string>? StatusChanged;

	public event EventHandler<string>? Error;

	public event EventHandler<string>? Log;

	public event EventHandler<string>? ServerInfoChanged;

	public event EventHandler<TimeSpan?>? ReceiverTimeChanged;

	public KiwiClient(bool playbackEnabled = true)
	{
		this.playbackEnabled = playbackEnabled;
	}

	private static TaskCompletionSource<bool> NewSignal()
	{
		return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	public async Task ConnectAsync(string input, double frequency, string mode, int bandwidth, CancellationToken stop = default(CancellationToken))
	{
		lock (disconnectSync)
		{
			disconnectTask = null;
		}
		receiverChannel = -1;
		this.ReceiverTimeChanged?.Invoke(this, null);
		Uri baseUri = new Uri(input.Contains("://", StringComparison.Ordinal) ? input : ("http://" + input));
		string scheme = baseUri.Scheme;
		bool flag = ((scheme == "https" || scheme == "wss") ? true : false);
		string text = (flag ? "wss" : "ws");
		int port = ((!baseUri.IsDefaultPort) ? baseUri.Port : ((text == "wss") ? 443 : 80));
		string text2 = ((uint)Interlocked.Increment(ref connectionId)).ToString(CultureInfo.InvariantCulture);
		Uri uri = new UriBuilder(text, baseUri.Host, port, "/ws/kiwi/" + text2 + "/SND").Uri;
		Uri waterfallEndpoint = new UriBuilder(text, baseUri.Host, port, "/ws/kiwi/" + text2 + "/W/F").Uri;
		cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
		audioReady = NewSignal();
		waterfallReady = NewSignal();
		connectionRejected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		connectionEstablished = false;
		Interlocked.Exchange(ref waterfallUnavailable, 0);
		handlingConnectionLoss = 0;
		audioPackets = (waterfallPackets = (audioBytes = (waterfallBytes = 0L)));
		audioAdpcmIndex = (audioAdpcmValue = 0);
		Interlocked.Exchange(ref audioPlaybackRequested, 0);
		frequencyHz = frequency;
		currentMode = NormalizeMode(mode);
		currentBandwidth = bandwidth;
		(int, int) passband = GetPassband(currentMode, currentBandwidth);
		lowCut = passband.Item1;
		highCut = passband.Item2;
		waterfallCenterHz = frequency;
		audioSocket = new ClientWebSocket();
		waterfallSocket = new ClientWebSocket();
		this.StatusChanged?.Invoke(this, "Connecting...");
		this.Log?.Invoke(this, $"Connecting audio to {uri}");
		this.Log?.Invoke(this, $"Connecting waterfall to {waterfallEndpoint}");
		using (CancellationTokenSource connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token))
		{
			connectTimeout.CancelAfter(TimeSpan.FromSeconds(10L));
			try
			{
				await audioSocket.ConnectAsync(uri, connectTimeout.Token);
				await waterfallSocket.ConnectAsync(waterfallEndpoint, connectTimeout.Token);
			}
			catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
			{
				throw new TimeoutException("Receiver temporarily unavailable: the connection timed out.");
			}
		}
		this.ConnectionProgress?.Invoke(this, (45, "Authenticating receiver..."));
		if (this.ServerInfoChanged != null)
		{
			LoadServerInfoAsync(baseUri);
		}
		CancellationToken receiveToken = cancellation.Token;
		ClientWebSocket receiveWaterfall = waterfallSocket;
		ClientWebSocket receiveAudio = audioSocket;
		Task.Run(() => ReceiveLoop(receiveWaterfall, waterfall: true, receiveToken));
		Task.Run(() => ReceiveLoop(receiveAudio, waterfall: false, receiveToken));
		await SendAsync(audioSocket, audioSendLock, "SET auth t=kiwi p=");
		await SendAsync(waterfallSocket, waterfallSendLock, "SET auth t=kiwi p=");
		await SendAsync(audioSocket, audioSendLock, "SET ident_user=Undercroft%20Receiver");
		await SendAsync(audioSocket, audioSendLock, "SET keepalive");
		await SendAsync(waterfallSocket, waterfallSendLock, "SET keepalive");
		await SendTuningAsync();
		await SendAsync(audioSocket, audioSendLock, "SET compression=0");
		await SendAsync(audioSocket, audioSendLock, "SET little-endian");
		if (playbackEnabled)
		{
			audioBuffer = new BufferedWaveProvider(new WaveFormat(12000, 16, 1))
			{
				DiscardOnBufferOverflow = true
			};
			audioOutput = new WaveOutEvent();
			audioOutput.Init(audioBuffer);
			audioOutput.Pause();
		}
		await ConfigureWaterfallAsync(11, frequency);
		this.ConnectionProgress?.Invoke(this, (65, "Waiting for audio and waterfall..."));
		InlineArray2<Task<bool>> buffer = default(InlineArray2<Task<bool>>);
		buffer[0] = audioReady.Task;
		buffer[1] = waterfallReady.Task;
		Task<bool[]> ready = Task.WhenAll<bool>(buffer);
		Task timeout = Task.Delay(TimeSpan.FromSeconds(12L), cancellation.Token);
		InlineArray3<Task> buffer2 = default(InlineArray3<Task>);
		buffer2[0] = ready;
		buffer2[1] = connectionRejected.Task;
		buffer2[2] = timeout;
		Task task = await Task.WhenAny(buffer2);
		cancellation.Token.ThrowIfCancellationRequested();
		if (task == connectionRejected.Task)
		{
			throw new InvalidOperationException(await connectionRejected.Task);
		}
		if (task == timeout)
		{
			throw new TimeoutException("Receiver temporarily unavailable: it did not confirm the audio and waterfall channels.");
		}
		await ready;
		this.ConnectionProgress?.Invoke(this, (80, "Preparing audio buffer..."));
		connectionEstablished = true;
		long ticks = DateTime.UtcNow.Ticks;
		Interlocked.Exchange(ref lastAudioDataTicks, ticks);
		Interlocked.Exchange(ref lastWaterfallDataTicks, ticks);
		statsTimer = new Timer(delegate
		{
			this.Log?.Invoke(this, $"Status: WF {waterfallPackets} packets/{waterfallBytes} bytes; audio {audioPackets} packets/{audioBytes} bytes; buffer {audioBuffer?.BufferedBytes ?? 0} bytes");
		}, null, 1000, 1000);
		keepAliveTimer = new Timer(delegate
		{
			SendText(audioSocket, audioSendLock, "SET keepalive");
			SendText(waterfallSocket, waterfallSendLock, "SET keepalive");
			if (receiverChannel >= 0)
			{
				SendText(audioSocket, audioSendLock, $"SET STATS_UPD ch={receiverChannel}");
			}
		}, null, 0, 5000);
		watchdogTimer = new Timer(delegate
		{
			CheckConnectionHealth();
		}, null, 5000, 5000);
		this.StatusChanged?.Invoke(this, "Connected");
		this.Log?.Invoke(this, "WebSockets open: audio and waterfall");
	}

	public void SetFrequency(double frequency)
	{
		frequencyHz = Math.Clamp(frequency, 10000.0, 30000000.0);
		SendTuning();
	}

	public void SetMode(string mode)
	{
		currentMode = NormalizeMode(mode);
		(lowCut, highCut) = GetPassband(currentMode, currentBandwidth);
		SendTuning();
	}

	public void SetBandwidth(int bandwidth)
	{
		currentBandwidth = bandwidth;
		(lowCut, highCut) = GetPassband(currentMode, currentBandwidth);
		SendTuning();
	}

	public void SetWaterfallView(int zoom, double centerFrequency)
	{
		waterfallZoom = Math.Clamp(zoom, 0, 14);
		waterfallCenterHz = Math.Clamp(centerFrequency, 0.0, 30000000.0);
		SendText(waterfallSocket, waterfallSendLock, FormattableString.Invariant($"SET zoom={waterfallZoom} cf={waterfallCenterHz / 1000.0:0.000}"));
	}

	public void SetWaterfallRange(int minimumDb, int maximumDb)
	{
		waterfallMinimumDb = minimumDb;
		waterfallMaximumDb = maximumDb;
		SendText(waterfallSocket, waterfallSendLock, $"SET maxdb={waterfallMaximumDb} mindb={waterfallMinimumDb}");
	}

	public void PlayAudio()
	{
		if (audioOutput != null)
		{
			audioOutput.Play();
			RequestAudio();
		}
	}

	public void RequestAudio()
	{
		Interlocked.Exchange(ref lastAudioDataTicks, DateTime.UtcNow.Ticks);
		Interlocked.Exchange(ref audioPlaybackRequested, 1);
		SendText(audioSocket, audioSendLock, "SET reinit");
		SendText(audioSocket, audioSendLock, "SET agc=1 hang=0 thresh=-100 slope=6 decay=1000 manGain=50");
		SendText(audioSocket, audioSendLock, "SET squelch=0 max=0");
		SendText(audioSocket, audioSendLock, "SET little-endian");
		this.Log?.Invoke(this, "Audio requested: reinit, AGC and open squelch");
		this.StatusChanged?.Invoke(this, "Audio playing");
	}

	public void StopAudio()
	{
		Interlocked.Exchange(ref audioPlaybackRequested, 0);
		audioOutput?.Pause();
		this.StatusChanged?.Invoke(this, "Audio stopped");
	}

	public void SetVolume(float volume)
	{
		if (audioOutput != null)
		{
			audioOutput.Volume = Math.Clamp(volume, 0f, 1f);
		}
	}

	public void StartRecording(string path)
	{
		lock (recordingSync)
		{
			if (recordingWriter != null)
			{
				return;
			}
			FileStream fileStream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
			try
			{
				recordingWriter = new WaveFileWriter(fileStream, new WaveFormat(12000, 16, 1));
			}
			catch
			{
				fileStream.Dispose();
				throw;
			}
			recordingTempPath = path;
		}
		this.StatusChanged?.Invoke(this, "Recording audio...");
	}

	public string StopRecording()
	{
		lock (recordingSync)
		{
			if (recordingWriter == null || recordingTempPath == null)
			{
				throw new InvalidOperationException("No recording is active.");
			}
			recordingWriter.Dispose();
			recordingWriter = null;
			string? result = recordingTempPath;
			recordingTempPath = null;
			return result;
		}
	}

	private void CaptureRecordingAudio(byte[] pcm)
	{
		lock (recordingSync)
		{
			recordingWriter?.Write(pcm, 0, pcm.Length);
		}
	}

	private void CancelRecording()
	{
		lock (recordingSync)
		{
			recordingWriter?.Dispose();
			recordingWriter = null;
			recordingTempPath = null;
		}
	}

	private void SendTuning()
	{
		SendText(audioSocket, audioSendLock, TuningCommand());
	}

	private string TuningCommand()
	{
		return FormattableString.Invariant($"SET mod={currentMode} low_cut={lowCut} high_cut={highCut} freq={frequencyHz / 1000.0:0.000}");
	}

	private Task SendTuningAsync()
	{
		return SendAsync(audioSocket, audioSendLock, TuningCommand());
	}

	private async Task ConfigureWaterfallAsync(int zoom, double center)
	{
		waterfallZoom = zoom;
		waterfallCenterHz = center;
		await SendAsync(waterfallSocket, waterfallSendLock, "SET send_dB=1");
		await SendAsync(waterfallSocket, waterfallSendLock, FormattableString.Invariant($"SET zoom={waterfallZoom} cf={waterfallCenterHz / 1000.0:0.000}"));
		await SendAsync(waterfallSocket, waterfallSendLock, $"SET maxdb={waterfallMaximumDb} mindb={waterfallMinimumDb}");
		await SendAsync(waterfallSocket, waterfallSendLock, "SET wf_comp=0");
		await SendAsync(waterfallSocket, waterfallSendLock, "SET interp=13");
		await SendAsync(waterfallSocket, waterfallSendLock, "SET wf_speed=3");
	}

	private void SendText(ClientWebSocket? socket, SemaphoreSlim sendLock, string command)
	{
		if (socket != null && socket.State == WebSocketState.Open)
		{
			SendSafelyAsync(socket, sendLock, command);
		}
	}

	private async Task SendSafelyAsync(ClientWebSocket socket, SemaphoreSlim sendLock, string command)
	{
		try
		{
			await SendAsync(socket, sendLock, command);
		}
		catch (Exception ex)
		{
			this.Log?.Invoke(this, "TX error: " + ex.Message);
			if (connectionEstablished && Volatile.Read(in handlingConnectionLoss) == 0 && socket.State == WebSocketState.Open)
			{
				this.Error?.Invoke(this, ex.Message);
			}
		}
	}

	private async Task ReceiveLoop(ClientWebSocket socket, bool waterfall, CancellationToken token)
	{
		byte[] buffer = new byte[65536];
		string detail = "stream ended";
		bool terminal = false;
		try
		{
			while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
			{
				using MemoryStream stream = new MemoryStream();
				WebSocketReceiveResult webSocketReceiveResult;
				do
				{
					webSocketReceiveResult = await socket.ReceiveAsync(buffer, token).ConfigureAwait(continueOnCapturedContext: false);
					if (webSocketReceiveResult.MessageType == WebSocketMessageType.Close)
					{
						break;
					}
					if (stream.Length + webSocketReceiveResult.Count > 65536)
					{
						throw new IOException("Receiver sent an oversized message.");
					}
					stream.Write(buffer, 0, webSocketReceiveResult.Count);
				}
				while (!webSocketReceiveResult.EndOfMessage);
				if (webSocketReceiveResult.MessageType == WebSocketMessageType.Close)
				{
					bool flag;
					switch (webSocketReceiveResult.CloseStatus)
					{
					case WebSocketCloseStatus.ProtocolError:
					case WebSocketCloseStatus.PolicyViolation:
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					terminal = flag;
					WebSocketCloseStatus? closeStatus = webSocketReceiveResult.CloseStatus;
					object obj;
					if (closeStatus.HasValue)
					{
						WebSocketCloseStatus valueOrDefault = closeStatus.GetValueOrDefault();
						obj = $" ({(int)valueOrDefault})";
					}
					else
					{
						obj = "";
					}
					string text = (string)obj;
					string text2 = ShortReason(webSocketReceiveResult.CloseStatusDescription);
					detail = "server closed the stream" + text + ((text2.Length > 0) ? (": " + text2) : "");
					break;
				}
				byte[] array = stream.ToArray();
				if (waterfall)
				{
					waterfallPackets++;
					waterfallBytes += array.Length;
				}
				else
				{
					audioPackets++;
					audioBytes += array.Length;
				}
				if ((waterfall ? waterfallPackets : audioPackets) <= 5 || (waterfall ? waterfallPackets : audioPackets) % 50 == 0L)
				{
					this.Log?.Invoke(this, $"{(waterfall ? "WF" : "AUD")} packet #{(waterfall ? waterfallPackets : audioPackets)}: {array.Length} bytes [{Convert.ToHexString(array.AsSpan(0, Math.Min(16, array.Length)))}]");
				}
				string text3 = ((array.Length >= 3) ? Encoding.ASCII.GetString(array, 0, 3) : "");
				if (array.Length >= 4 && text3 == "MSG")
				{
					string message = Encoding.UTF8.GetString(array, 4, array.Length - 4);
					this.Log?.Invoke(this, (waterfall ? "WF" : "AUD") + " server: " + message.Trim());
					ReadReceiverTime(message);
					string text4 = ClassifyServerRejection(message);
					if (text4 != null)
					{
						terminal = true;
						detail = text4;
						break;
					}
					if (!waterfall && message.Contains("audio_rate=", StringComparison.Ordinal))
					{
						await SendAsync(socket, audioSendLock, "SET AR OK in=12000 out=12000");
						audioReady.TrySetResult(result: true);
					}
					if (waterfall && message.Contains("wf_setup", StringComparison.Ordinal))
					{
						await ConfigureWaterfallAsync(waterfallZoom, waterfallCenterHz);
						waterfallReady.TrySetResult(result: true);
					}
					if (!waterfall && message.StartsWith("audio_adpcm_state=", StringComparison.Ordinal))
					{
						string[] array2 = message.Substring(18).Split(' ', 2)[0].Split(',');
						if (array2.Length >= 2 && int.TryParse(array2[0], out var result) && int.TryParse(array2[1], out var result2))
						{
							audioAdpcmIndex = Math.Clamp(result, 0, 88);
							audioAdpcmValue = Math.Clamp(result2, -32768, 32767);
						}
					}
				}
				else if (waterfall && text3 == "W/F" && array.Length > 16)
				{
					Interlocked.Exchange(ref lastWaterfallDataTicks, DateTime.UtcNow.Ticks);
					Interlocked.Exchange(ref waterfallUnavailable, 0);
					this.WaterfallLine?.Invoke(this, array[16..]);
					if (waterfallPackets <= 5 || waterfallPackets % 50 == 0L)
					{
						this.Log?.Invoke(this, $"WF line received: {array.Length - 16} bytes");
					}
				}
				else
				{
					if (waterfall || !(text3 == "SND") || array.Length <= 10)
					{
						continue;
					}
					Interlocked.Exchange(ref lastAudioDataTicks, DateTime.UtcNow.Ticks);
					int num = 0;
					if (array.Length <= num + 10)
					{
						continue;
					}
					byte b = array[num + 3];
					this.Level?.Invoke((double)((array[8] << 8) | array[9]) * 0.1 - 127.0);
					int length = array.Length - num - 10;
					if ((b & 0x10) != 0)
					{
						byte[] array3 = DecodeAdpcm(array, num + 10, length);
						audioBuffer?.AddSamples(array3, 0, array3.Length);
						CaptureRecordingAudio(array3);
						this.DemodulatedAudio?.Invoke(array3);
						if (audioPackets <= 5 || audioPackets % 50 == 0L)
						{
							this.Log?.Invoke(this, $"ADPCM audio decoded: {array3.Length} PCM bytes, buffer {audioBuffer?.BufferedBytes ?? 0} bytes");
						}
					}
					else
					{
						byte[] array4 = ToLittleEndianPcm(array, num + 10, length, (b & 0x80) != 0);
						audioBuffer?.AddSamples(array4, 0, array4.Length);
						CaptureRecordingAudio(array4);
						this.DemodulatedAudio?.Invoke(array4);
						if (audioPackets <= 5 || audioPackets % 50 == 0L)
						{
							this.Log?.Invoke(this, $"Audio PCM: {array4.Length} bytes, buffer {audioBuffer?.BufferedBytes ?? 0} bytes");
						}
					}
					continue;
				}
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			return;
		}
		catch (Exception ex2)
		{
			this.Log?.Invoke(this, "Error " + (waterfall ? "WF" : "AUD") + ": " + ex2.Message);
			detail = ((ex2 is WebSocketException) ? "connection interrupted" : "stream could not be decoded");
		}
		if (token.IsCancellationRequested)
		{
			return;
		}
		string text5 = (waterfall ? "Waterfall" : "Audio");
		if (!connectionEstablished)
		{
			connectionRejected.TrySetResult(terminal ? detail : (text5 + " ended during setup: " + detail + "."));
			return;
		}
		if (waterfall && !terminal)
		{
			ClientWebSocket? clientWebSocket = audioSocket;
			if (clientWebSocket != null && clientWebSocket.State == WebSocketState.Open)
			{
				MarkWaterfallUnavailable(detail);
				return;
			}
		}
		HandleConnectionLostAsync(terminal ? detail : (text5 + " disconnected: " + detail));
	}

	private static string ShortReason(string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return new string(value.Where((char c) => !char.IsControl(c)).Take(120).ToArray()).Trim();
		}
		return "";
	}

	private void MarkWaterfallUnavailable(string reason)
	{
		if (Interlocked.Exchange(ref waterfallUnavailable, 1) == 0)
		{
			this.WaterfallUnavailable?.Invoke(this, "Waterfall unavailable (" + reason + "). Audio is still connected.");
		}
	}

	private void ReadReceiverTime(string message)
	{
		string[] array = message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		foreach (string text in array)
		{
			if (int.TryParse(text.StartsWith("rx_chan=", StringComparison.Ordinal) ? text.Substring(8) : (text.StartsWith("is_local=", StringComparison.Ordinal) ? text.Substring(9).Split(',')[0] : null), out var result) && result >= 0)
			{
				receiverChannel = result;
			}
		}
		int num = message.IndexOf("stats_cb=", StringComparison.Ordinal);
		if (num < 0 || (num > 0 && !char.IsWhiteSpace(message[num - 1])))
		{
			return;
		}
		try
		{
			string text2 = message.Substring(num + "stats_cb=".Length).Trim();
			if (!text2.StartsWith('{'))
			{
				text2 = Uri.UnescapeDataString(text2);
			}
			Utf8JsonReader reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text2));
			using JsonDocument jsonDocument = JsonDocument.ParseValue(ref reader);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.ValueKind == JsonValueKind.Object)
			{
				TimeSpan? e = null;
				if (rootElement.TryGetProperty("tl", out var value) && value.ValueKind == JsonValueKind.String && TimeSpan.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var result2) && result2 >= TimeSpan.Zero && result2 < TimeSpan.FromDays(1) && (!rootElement.TryGetProperty("tn", out var value2) || (value2.ValueKind == JsonValueKind.String && value2.GetString() != "null")))
				{
					e = result2;
				}
				this.ReceiverTimeChanged?.Invoke(this, e);
			}
		}
		catch (Exception ex) when (((ex is JsonException || ex is UriFormatException) ? 1 : 0) != 0)
		{
			this.Log?.Invoke(this, "RX clock metadata could not be read: " + ex.Message);
		}
	}

	private static string? ClassifyServerRejection(string message)
	{
		string[] array = message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < array.Length; i++)
		{
			string[] array2 = array[i].Split('=', 2);
			string obj = array2[0];
			string text = ((array2.Length > 1) ? array2[1] : "");
			switch (obj)
			{
			case "too_busy":
				return "Receiver busy: all public channels are in use.";
			case "down":
				return "Receiver temporarily offline by operator.";
			case "inactivity_timeout":
				return "Receiver ended the session because of its inactivity limit.";
			case "ip_limit":
				return "Receiver ended the session because of its daily listening limit.";
			case "password_timeout":
				return "Receiver requires a password; public access timed out.";
			case "exclusive_use":
				return "Receiver reserved for an exclusive session.";
			case "wb_only":
				return "Receiver is set to wideband-only mode.";
			case "badp":
				switch (text)
				{
				case "1":
					return "Receiver busy or protected: no public channel is available.";
				case "2":
					return "Receiver is still initializing; try later.";
				case "5":
					return "Receiver does not allow another connection from your IP address.";
				case "6":
					return "Receiver is updating; try later.";
				}
				break;
			}
		}
		return null;
	}

	private void CheckConnectionHealth()
	{
		if (connectionEstablished)
		{
			DateTime utcNow = DateTime.UtcNow;
			TimeSpan timeSpan = utcNow - new DateTime(Interlocked.Read(in lastAudioDataTicks), DateTimeKind.Utc);
			TimeSpan timeSpan2 = utcNow - new DateTime(Interlocked.Read(in lastWaterfallDataTicks), DateTimeKind.Utc);
			if (Volatile.Read(in waterfallUnavailable) == 0 && timeSpan2 > TimeSpan.FromSeconds(18L))
			{
				MarkWaterfallUnavailable("no spectrum data for 18 seconds");
			}
			if (Volatile.Read(in audioPlaybackRequested) != 0 && timeSpan > TimeSpan.FromSeconds(15L))
			{
				HandleConnectionLostAsync("Connection lost: Play is active, but no audio data was received for 15 seconds.");
			}
		}
	}

	private async Task HandleConnectionLostAsync(string message)
	{
		if (Interlocked.Exchange(ref handlingConnectionLoss, 1) == 0)
		{
			this.StatusChanged?.Invoke(this, message);
			this.Error?.Invoke(this, message);
			await DisconnectAsync();
		}
	}

	private static int Find(byte[] data, byte[] marker)
	{
		for (int i = 0; i <= data.Length - marker.Length; i++)
		{
			if (((ReadOnlySpan<byte>)data.AsSpan(i, marker.Length)).SequenceEqual((ReadOnlySpan<byte>)marker))
			{
				return i;
			}
		}
		return -1;
	}

	private async Task SendAsync(ClientWebSocket socket, SemaphoreSlim sendLock, string text)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation?.Token ?? CancellationToken.None);
		timeout.CancelAfter(TimeSpan.FromSeconds(5L));
		await sendLock.WaitAsync(timeout.Token);
		try
		{
			await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, timeout.Token);
			this.Log?.Invoke(this, "TX " + ((socket == waterfallSocket) ? "WF" : "AUD") + ": " + text);
		}
		finally
		{
			sendLock.Release();
		}
	}

	private static string NormalizeMode(string mode)
	{
		string text = mode.ToLowerInvariant();
		if (text == "nfm")
		{
			return "nbfm";
		}
		return text;
	}

	private static (int low, int high) GetPassband(string mode, int bandwidth)
	{
		bandwidth = Math.Clamp(bandwidth, 50, 12000);
		switch (mode)
		{
		case "usb":
		case "usn":
			return (low: Math.Max(0, 300), high: Math.Max(350, bandwidth));
		case "lsb":
		case "lsn":
			return (low: -Math.Max(350, bandwidth), high: -Math.Max(0, 300));
		case "cw":
		case "cwn":
			return (low: -bandwidth / 2, high: bandwidth / 2);
		default:
			return (low: -bandwidth / 2, high: bandwidth / 2);
		}
	}

	private byte[] DecodeAdpcm(byte[] source, int offset, int length)
	{
		byte[] array = new byte[length * 4];
		for (int i = 0; i < length; i++)
		{
			WriteSample(array, i * 4, DecodeNibble(source[offset + i] & 0xF));
			WriteSample(array, i * 4 + 2, DecodeNibble(source[offset + i] >> 4));
		}
		return array;
	}

	private int DecodeNibble(int nibble)
	{
		int num = AdpcmSteps[audioAdpcmIndex];
		int num2 = num >> 3;
		if ((nibble & 1) != 0)
		{
			num2 += num >> 2;
		}
		if ((nibble & 2) != 0)
		{
			num2 += num >> 1;
		}
		if ((nibble & 4) != 0)
		{
			num2 += num;
		}
		audioAdpcmValue += (((nibble & 8) != 0) ? (-num2) : num2);
		audioAdpcmValue = Math.Clamp(audioAdpcmValue, -32768, 32767);
		audioAdpcmIndex = Math.Clamp(audioAdpcmIndex + AdpcmIndexAdjust[nibble], 0, 88);
		return audioAdpcmValue;
	}

	private static byte[] ToLittleEndianPcm(byte[] source, int offset, int length, bool littleEndian)
	{
		byte[] array = source.AsSpan(offset, length).ToArray();
		if (!littleEndian)
		{
			for (int i = 0; i + 1 < array.Length; i += 2)
			{
				ref byte reference = ref array[i];
				ref byte reference2 = ref array[i + 1];
				byte b = array[i + 1];
				byte b2 = array[i];
				reference = b;
				reference2 = b2;
			}
		}
		return array;
	}

	private static void WriteSample(byte[] target, int offset, int sample)
	{
		target[offset] = (byte)sample;
		target[offset + 1] = (byte)(sample >> 8);
	}

	private async Task LoadServerInfoAsync(Uri baseUri)
	{
		_ = 2;
		try
		{
			Uri uri = new UriBuilder(baseUri)
			{
				Path = baseUri.AbsolutePath.TrimEnd('/') + "/status",
				Query = ""
			}.Uri;
			using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10L));
			using HttpResponseMessage response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			response.EnsureSuccessStatusCode();
			if (response.Content.Headers.ContentLength > 65536)
			{
				throw new IOException("Receiver status is larger than expected.");
			}
			using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			using MemoryStream body = new MemoryStream();
			byte[] buffer = new byte[4096];
			int num;
			while ((num = await source.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(continueOnCapturedContext: false)) != 0)
			{
				if (body.Length + num > 65536)
				{
					throw new IOException("Receiver status is larger than expected.");
				}
				body.Write(buffer, 0, num);
			}
			string text = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
			Dictionary<string, string> values = (from line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
				select line.Trim().Split('=', 2) into parts
				where parts.Length == 2
				select parts).ToDictionary<string[], string, string>((string[] parts) => parts[0], (string[] parts) => parts[1], StringComparer.OrdinalIgnoreCase);
			int num2;
			if (baseUri.IsDefaultPort)
			{
				string scheme = baseUri.Scheme;
				bool flag = ((scheme == "https" || scheme == "wss") ? true : false);
				num2 = (flag ? 443 : 80);
			}
			else
			{
				num2 = baseUri.Port;
			}
			int value = num2;
			string e = $"Server: {baseUri.Host}:{value}{Environment.NewLine}URL: {baseUri}{Environment.NewLine}Station / operator message: {Get("name")}{Environment.NewLine}Location: {Get("loc")}{Environment.NewLine}Grid: {Get("grid")}{Environment.NewLine}Altitude: {Get("asl")} m{Environment.NewLine}Antenna: {Get("antenna")}{Environment.NewLine}Antenna connected: {Get("ant_connected")}{Environment.NewLine}Hardware: {Get("sdr_hw")}{Environment.NewLine}Software: {Get("sw_version")}{Environment.NewLine}Coverage: {Get("bands")} Hz{Environment.NewLine}Users: {Get("users")}/{Get("users_max")}{Environment.NewLine}SNR: {Get("snr")} dB{Environment.NewLine}GPS fixes: {Get("gps_good")}";
			this.ServerInfoChanged?.Invoke(this, e);
			string Get(string key, string fallback = "Not reported")
			{
				if (!values.TryGetValue(key, out var value2) || string.IsNullOrWhiteSpace(value2))
				{
					return fallback;
				}
				return value2;
			}
		}
		catch (Exception ex)
		{
			this.ServerInfoChanged?.Invoke(this, $"Server: {baseUri}{Environment.NewLine}Public server details unavailable: {ex.Message}");
		}
	}

	public Task DisconnectAsync()
	{
		lock (disconnectSync)
		{
			return disconnectTask ?? (disconnectTask = DisconnectCoreAsync());
		}
	}

	private async Task DisconnectCoreAsync()
	{
		connectionEstablished = false;
		Interlocked.Exchange(ref audioPlaybackRequested, 0);
		CancelRecording();
		cancellation?.Cancel();
		statsTimer?.Dispose();
		statsTimer = null;
		keepAliveTimer?.Dispose();
		keepAliveTimer = null;
		watchdogTimer?.Dispose();
		watchdogTimer = null;
		audioOutput?.Stop();
		audioOutput?.Dispose();
		audioOutput = null;
		audioBuffer = null;
		if (audioSocket != null)
		{
			await Close(audioSocket);
		}
		if (waterfallSocket != null)
		{
			await Close(waterfallSocket);
		}
		audioSocket = null;
		waterfallSocket = null;
		this.StatusChanged?.Invoke(this, "Disconnected");
	}

	private static async Task Close(ClientWebSocket socket)
	{
		using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2L));
		try
		{
			if (socket.State == WebSocketState.Open)
			{
				await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "close", timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		catch (Exception ex) when (((ex is OperationCanceledException || ex is WebSocketException) ? 1 : 0) != 0)
		{
			socket.Abort();
		}
		finally
		{
			socket.Dispose();
		}
	}

	public async ValueTask DisposeAsync()
	{
		await DisconnectAsync();
		cancellation?.Dispose();
	}
}
