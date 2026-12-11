using System;
using System.Threading;
using System.Threading.Tasks;

internal interface IDesktopProfiledReceiver : IPreviewReceiverClient, IAsyncDisposable
{
	event Action<double, double, double>? Configuration;

	event Action<(string Id, string Name)[]>? Profiles;

	Task ConnectAsync(string address, double hz, string mode, int bandwidth, CancellationToken cancellationToken);

	void SelectProfile(string id);
}
