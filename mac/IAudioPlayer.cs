interface IAudioPlayer : IDisposable
{
    int FailureCode { get; }
    void Add(byte[] data);
    void Clear();
    void SetVolume(double value);
}
