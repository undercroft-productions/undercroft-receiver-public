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
        var ticker=nodes.OfType<ReceiverTicker>().Single();
        var option=nodes.OfType<CheckBox>().Single(t=>Equals(t.Content,"Scroll details"));
        var dial=nodes.OfType<TextBox>().Single(t=>t.FontSize==29);
        var tune=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Tune"));
        dial.Text="9.395 MHz";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(dial.Text!="9395") throw new Exception("MHz input failed.");
        dial.Text="NaN";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(!ticker.Message.StartsWith("Enter 10–30000 kHz")) throw new Exception("Invalid dial input accepted.");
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
        var boundsTop=window.PointToClient(tune.PointToScreen(default)).Y;
        var connectTop=window.PointToClient(start.PointToScreen(default)).Y;
        if(Math.Abs(boundsTop-connectTop)>1||ticker.Bounds.Height<20) throw new Exception("Connection and tuning actions are misaligned.");
        if(!nodes.OfType<TextBlock>().Any(t=>t.Text?.Contains("FREQUENCY")==true&&t.Bounds.Height>=12))
            throw new Exception("Frequency caption has no room to render.");
        option.IsChecked=true;
        ticker.SetMessage(string.Concat(Enumerable.Repeat("Receiver metadata wraps only inside one scrolling region. ",18)));
        using var overflow=window.CaptureRenderedFrame() ?? throw new Exception("Ticker did not render.");
        if(!ticker.Overflows) throw new Exception("Expected long details to overflow.");
        long now=Environment.TickCount64+3000;
        ticker.Advance(now,true);
        if(ticker.Offset<=0) throw new Exception("No scroll after initial reading delay.");
        double before=ticker.Offset;
        ticker.Advance(now+100,false);
        if(ticker.Offset!=before) throw new Exception("Inactive window scrolls.");
        if(!ticker.Focus()) throw new Exception("Ticker cannot receive keyboard focus.");
        ticker.Advance(now+200,true);
        if(ticker.Offset!=before) throw new Exception("Keyboard focus did not pause motion.");
        dial.Focus();
        option.IsChecked=false;
        ticker.Advance(now+300,true);
        if(ticker.Offset!=0||ticker.Motion) throw new Exception("Disabled ticker still scrolls.");
        option.IsChecked=true;
        ticker.SetMessage("Short.");
        using var shortFrame=window.CaptureRenderedFrame();
        ticker.Advance(now+4000,true);
        if(ticker.Overflows||ticker.Offset!=0) throw new Exception("Short ticker text should remain still.");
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
            if(opens!=0||!ticker.Message.StartsWith("Connection cancelled."))
                throw new Exception("Cancellation started audio or did not restore Start.");
            SetFixture("healthy");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Stop receiver")&&Volatile.Read(ref output.Blocks)>0,"healthy receiver");
            Volatile.Write(ref output.Failure,-50);
            window.PollAudioFailure();
            window.PollAudioFailure();
            PumpUntil(()=>Equals(start.Content,"Start receiver")&&start.IsEnabled,"audio error cleanup");
            if(output.Disposals!=1||!ticker.Message.Contains("Audio output failed (-50)"))
                throw new Exception("Expected one disposal and a visible device error.");
            SetFixture("slow-waterfall");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpFor(TimeSpan.FromMilliseconds(300));
            window.Close();
            PumpUntil(()=>!window.IsVisible,"close during connect");
            if(opens!=1) throw new Exception("Closing a pending connection opened an audio device.");
            Console.WriteLine("PASS: real UI Start/Cancel/Close against Kiwi loopback and simulated audio failure.");
        }
        Console.WriteLine("PASS: aligned actions, clipping, overflow-only ticker, inactive-window and keyboard pause, motion off. ");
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
