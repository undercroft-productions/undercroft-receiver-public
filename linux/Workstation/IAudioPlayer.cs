using System;

internal interface IAudioPlayer : IDisposable
{
	int FailureCode { get; }

	string? FailureReason => null;

	void Add(byte[] data);

	void Clear();

	void SetVolume(double value);
}
