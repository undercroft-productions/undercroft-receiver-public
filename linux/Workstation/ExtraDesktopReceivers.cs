using System;
using System.Threading;
using System.Threading.Tasks;
using KiwiDX;

internal static class ExtraDesktopReceivers
{
	private sealed class OpenWeb : IDesktopProfiledReceiver, IPreviewReceiverClient, IAsyncDisposable
	{
		private readonly OpenWebRxClient client = new OpenWebRxClient();

		private int disposeStarted;

		public bool IsConnected => client.IsConnected;

		public int AudioSampleRate => 12000;

		public event Action<byte[]>? Audio
		{
			add
			{
				client.Audio += value;
			}
			remove
			{
				client.Audio -= value;
			}
		}

		public event Action<byte[]>? Spectrum
		{
			add
			{
				client.Spectrum += value;
			}
			remove
			{
				client.Spectrum -= value;
			}
		}

		public event Action<double>? Level
		{
			add
			{
				client.Level += value;
			}
			remove
			{
				client.Level -= value;
			}
		}

		public event Action<string>? Disconnected;

		public event Action<string>? Status;

		public event Action<double, double, double>? Configuration
		{
			add
			{
				client.Configuration += value;
			}
			remove
			{
				client.Configuration -= value;
			}
		}

		public event Action<(string Id, string Name)[]>? Profiles
		{
			add
			{
				client.Profiles += value;
			}
			remove
			{
				client.Profiles -= value;
			}
		}

		public OpenWeb()
		{
			client.Status += delegate(string text)
			{
				if (Volatile.Read(in disposeStarted) == 0)
				{
					if (client.IsConnected)
					{
						this.Status?.Invoke(text);
					}
					else
					{
						this.Disconnected?.Invoke(text);
					}
				}
			};
		}

		public Task ConnectAsync(string address, double hz, string mode, int bandwidth)
		{
			return ConnectAsync(address, hz, mode, bandwidth, CancellationToken.None);
		}

		public async Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken)
		{
			if (!ReceiverCapabilities.TryAddress("OpenWebRX", address, out Uri uri) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
			{
				throw new ArgumentException("Enter an OpenWebRX base address without credentials, query or fragment.");
			}
			try
			{
				await client.ConnectAsync(uri.AbsoluteUri, hz, mode.ToLowerInvariant(), bandwidth, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				throw new TimeoutException("OpenWebRX did not provide audio and waterfall. Try another receiver or profile.");
			}
		}

		public void Tune(double hz, string mode, int bandwidth)
		{
			client.Tune(hz, mode.ToLowerInvariant(), bandwidth);
		}

		public void SetView(double centerHz, double spanHz)
		{
			client.SetView(centerHz, spanHz);
		}

		public void SelectProfile(string id)
		{
			client.SelectProfile(id);
		}

		public ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref disposeStarted, 1) != 0)
			{
				return ValueTask.CompletedTask;
			}
			return client.DisposeAsync();
		}
	}

	private sealed class Shack : IDesktopProfiledReceiver, IPreviewReceiverClient, IAsyncDisposable
	{
		private readonly SdrConnectClient client = new SdrConnectClient();

		public bool IsConnected => client.IsConnected;

		public int AudioSampleRate => client.AudioSampleRate;

		public event Action<byte[]>? Audio
		{
			add
			{
				client.Audio += value;
			}
			remove
			{
				client.Audio -= value;
			}
		}

		public event Action<byte[]>? Spectrum
		{
			add
			{
				client.Spectrum += value;
			}
			remove
			{
				client.Spectrum -= value;
			}
		}

		public event Action<double>? Level
		{
			add
			{
				client.Level += value;
			}
			remove
			{
				client.Level -= value;
			}
		}

		public event Action<string>? Disconnected
		{
			add
			{
				client.Disconnected += value;
			}
			remove
			{
				client.Disconnected -= value;
			}
		}

		public event Action<string>? Status
		{
			add
			{
				client.Status += value;
			}
			remove
			{
				client.Status -= value;
			}
		}

		public event Action<double, double, double>? Configuration
		{
			add
			{
				client.Configuration += value;
			}
			remove
			{
				client.Configuration -= value;
			}
		}

		public event Action<(string Id, string Name)[]>? Profiles
		{
			add
			{
			}
			remove
			{
			}
		}

		public Task ConnectAsync(string address, double hz, string mode, int bandwidth)
		{
			return ConnectAsync(address, hz, mode, bandwidth, CancellationToken.None);
		}

		public Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken)
		{
			return client.ConnectAsync(address, hz, mode, bandwidth, cancellationToken);
		}

		public void Tune(double hz, string mode, int bandwidth)
		{
			client.Tune(hz, mode, bandwidth);
		}

		public void SetView(double centerHz, double spanHz)
		{
			client.SetView(centerHz, spanHz);
		}

		public void SelectProfile(string id)
		{
		}

		public ValueTask DisposeAsync()
		{
			return client.DisposeAsync();
		}
	}

	internal static IDesktopProfiledReceiver? Create(string protocol)
	{
		if (!(protocol == "OpenWebRX"))
		{
			if (protocol == "SDRconnect")
			{
				return new Shack();
			}
			return null;
		}
		return new OpenWeb();
	}
}
