using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;

AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var audio = new FakePlayer();
bool live = true;
using var desk = new DecoderDesk(_ => audio, _ => {}, () => live);
var win = new Window { Width = 300, Height = 250, Content = desk.CwView };
win.Show();
Dispatcher.UIThread.RunJobs();
desk.VerifyFixture();
desk.VerifySstvFixture();
win.Content = desk.ImageView;
Dispatcher.UIThread.RunJobs();
if (desk.ImageView.Bounds.Height < 200) throw new InvalidOperationException("Image Desk collapsed at compact dimensions.");
win.Content = desk.CwView;
live = false;
var replay = desk.VerifyReplayAsync();
long deadline = Environment.TickCount64 + 10000;
while (!replay.IsCompleted && Environment.TickCount64 < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
if (!replay.IsCompleted) throw new TimeoutException("CW replay smoke exceeded 10 seconds.");
replay.GetAwaiter().GetResult();
if (audio.Bytes < 2000 || !audio.Disposed) throw new InvalidOperationException("CW WAV did not feed and drain the player.");
win.Close();
Console.WriteLine("PASS: Avalonia CW live copy, hide/reveal, retune and WAV playback routing; weatherfax decode, retention, PNG export, and all three SSTV modes.");

sealed class TestApp : Application { public override void Initialize() { Styles.Add(new FluentTheme()); } }
sealed class FakePlayer : IAudioPlayer
{
    public int FailureCode => 0;
    public bool Disposed { get; private set; }
    public int Bytes { get; private set; }
    public void Add(byte[] data) => Bytes += data.Length;
    public void Clear() { }
    public void SetVolume(double value) { }
    public void Dispose() => Disposed = true;
}
