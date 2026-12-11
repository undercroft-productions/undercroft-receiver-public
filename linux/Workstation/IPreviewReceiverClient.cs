using System;
using System.Threading.Tasks;

internal interface IPreviewReceiverClient : IAsyncDisposable
{
	bool IsConnected { get; }

	int AudioSampleRate { get; }

	event Action<byte[]>? Audio;

	event Action<byte[]>? Spectrum;

	event Action<double>? Level;

	event Action<string>? Disconnected;

	event Action<string>? Status;

	Task ConnectAsync(string address, double hz, string mode, int bandwidth);

	void Tune(double hz, string mode, int bandwidth);

	void SetView(double centerHz, double spanHz);
}
