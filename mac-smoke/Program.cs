using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

static class MacUiSmoke
{
    public static void Main(string[] args)
    {
        AppBuilder.Configure<ReceiverApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
        int opens=0;
        var output=new FakeAudio();
        var window=new RadioWindow(_=> { Interlocked.Increment(ref opens); return output; });
        if(args.Length>0 && args[0].StartsWith("http://127.0.0.1:",StringComparison.Ordinal))
        {
            // Kestrel group in the existing repo test server provides the local receiver.
            window.Show();
            var address=window.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Watermark?.ToString()?.Contains("Receiver URL")==true);
            address.Text=args[0];
        }
        if(!window.IsVisible) window.Show();
        Dispatcher.UIThread.RunJobs();
        var nodes=window.GetVisualDescendants().OfType<Control>().ToArray();
        var face=nodes.OfType<DialFace>().Single();
        var scope=nodes.OfType<TuningDisplay>().Single();
        if(face.Bounds.Width<750 || scope.Bounds.Height<100) throw new Exception("Faceplate or waterfall layout collapsed.");
        var dial=nodes.OfType<TextBox>().Single(t=>t.FontSize==29);
        var tune=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Tune"));
        dial.Text="9.395 MHz";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(dial.Text!="9395") throw new Exception("MHz input failed.");
        dial.Text="NaN";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(!nodes.OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Enter 10–30000 kHz")==true)) throw new Exception("Invalid dial input accepted.");
        var start=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Start receiver"));
        start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(opens!=0||!Equals(start.Content,"Start receiver")) throw new Exception("Invalid Start opened audio or began admission.");
        dial.Text="15770.125";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.Width=810;window.Height=560;Dispatcher.UIThread.RunJobs();
        if(dial.Bounds.Width<165||dial.Text!="15770.125") throw new Exception("Long dial is clipped at minimum requested width.");
        face.State=2; face.PushLevel(-55);face.Advance();
        scope.Active=true; scope.Push(Enumerable.Range(0,1024).Select(i=>(byte)(i%256)).ToArray());scope.Advance();
        using var frame=window.CaptureRenderedFrame() ?? throw new Exception("Faceplate did not render.");
        scope.LoseSpectrum("Fixture disconnected waterfall.");
        scope.Advance();
        if(!scope.IsAudioOnly) throw new Exception("Stale waterfall did not switch to audio-only.");
        scope.Push(Enumerable.Repeat((byte)160,1024).ToArray());
        scope.Advance();
        if(scope.IsAudioOnly) throw new Exception("New waterfall did not restore the display.");
        if(args.Length>0)
        {
            using var http=new HttpClient();
            void SetFixture(string name)
            {
                using var result=http.PostAsync(args[0]+"/fixture-fault/"+name,null).GetAwaiter().GetResult();
                result.EnsureSuccessStatusCode();
            }
            SetFixture("slow-waterfall");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if(!Equals(start.Content,"Cancel connection")||opens!=0) throw new Exception("Audio opened before receiver admission.");
            PumpFor(TimeSpan.FromMilliseconds(300));
            if(opens!=0) throw new Exception("Pending waterfall admission opened audio.");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Start receiver")&&start.IsEnabled,"cancel pending connection");
            if(opens!=0||!nodes.OfType<TextBlock>().Any(t=>Equals(t.Text,"Connection cancelled.")))
                throw new Exception("Cancellation started audio or did not restore Start.");
            SetFixture("healthy");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Stop receiver")&&Volatile.Read(ref output.Blocks)>0,"healthy receiver");
            Volatile.Write(ref output.Failure,-50);
            window.PollAudioFailure();
            window.PollAudioFailure();
            PumpUntil(()=>Equals(start.Content,"Start receiver")&&start.IsEnabled,"audio error cleanup");
            if(output.Disposals!=1||!nodes.OfType<TextBlock>().Any(t=>t.Text?.Contains("Audio output failed (-50)")==true))
                throw new Exception("Expected one disposal and a visible device error.");
            SetFixture("slow-waterfall");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpFor(TimeSpan.FromMilliseconds(300));
            window.Close();
            PumpUntil(()=>!window.IsVisible,"close during connect");
            if(opens!=1) throw new Exception("Closing a pending connection opened an audio device.");
            Console.WriteLine("PASS: real UI Start/Cancel/Close against Kiwi loopback and simulated audio failure.");
        }
        Console.WriteLine("PASS: headless layout, valid/invalid Start, and waterfall loss and recovery.");
        Environment.Exit(0); // Do not persist smoke-test preferences.
    }
    static void PumpFor(TimeSpan duration)
    {
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        PumpUntil(()=>elapsed.Elapsed>=duration,"headless wait");
    }
    static void PumpUntil(Func<bool> predicate,string phase)
    {
        var deadline=System.Diagnostics.Stopwatch.StartNew();
        while(!predicate())
        {
            if(deadline.Elapsed>TimeSpan.FromSeconds(15)) throw new TimeoutException(phase);
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }
    }
    sealed class FakeAudio:IAudioPlayer
    {
        public int Blocks, Failure, Disposals;
        public int FailureCode => Volatile.Read(ref Failure);
        public void Add(byte[] data) => Interlocked.Increment(ref Blocks);
        public void SetVolume(double value) { }
        public void Clear() { }
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }
}
