using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

static class MacUiSmoke
{
    public static void Main(string[] args)
    {
        AppBuilder.Configure<ReceiverApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
        int opens=0, deviceDelay=0;
        var output=new FakeAudio();
        var testPrefs=Path.Combine(Path.GetTempPath(),$"undercroft-beta-smoke-{Guid.NewGuid():N}.json");
        var window=new RadioWindow(_=> { Interlocked.Increment(ref opens); Thread.Sleep(Volatile.Read(ref deviceDelay)); return output; },testPrefs);
        var address=window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t=>t.Watermark?.ToString()?.Contains("Receiver URL")==true);
        if(args.Length>0 && args[0].StartsWith("http://127.0.0.1:",StringComparison.Ordinal))
        {
            // Kestrel group in the existing repo test server provides the local receiver.
            window.Show();
            address=window.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Watermark?.ToString()?.Contains("Receiver URL")==true);
            address.Text=args[0];
        }
        if(!window.IsVisible) window.Show();
        Dispatcher.UIThread.RunJobs();
        var nodes=window.GetVisualDescendants().OfType<Control>().ToArray();
        var face=nodes.OfType<DialFace>().Single();
        var scope=nodes.OfType<TuningDisplay>().Single();
        if(face.Bounds.Width<750 || scope.Bounds.Height<100) throw new Exception("Faceplate or waterfall layout collapsed.");
        address ??= nodes.OfType<TextBox>().Single(t=>t.Watermark?.ToString()?.Contains("Receiver URL")==true);
        var ticker=nodes.OfType<ReceiverTicker>().Single();
        var peer=ControlAutomationPeer.CreatePeerForElement(ticker);
        if(peer is null||!peer.IsControlElement()||!peer.IsContentElement()||string.IsNullOrWhiteSpace(peer.GetName()))
            throw new Exception("Receiver details absent from the automation tree.");
        var presetList=nodes.OfType<ListBox>().Single(c=>AutomationProperties.GetName(c)=="Station frequency presets; not a live schedule");
        var option=nodes.OfType<CheckBox>().Single(t=>Equals(t.Content,"Scroll details"));
        var dial=nodes.OfType<TextBox>().Single(t=>t.FontSize==29);
        var tune=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Tune")&&AutomationProperties.GetName(t) is null);
        dial.Text="9.395 MHz";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(dial.Text!="9395") throw new Exception("MHz input failed.");
        dial.Text="NaN";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(!ticker.Message.StartsWith("Enter 10–30000 kHz")) throw new Exception("Invalid dial input accepted.");
        var selectedAddress=address.Text;
        option.IsChecked=false; // Save the last valid route before editing.
        address.Text="not a receiver address";
        option.IsChecked=true;
        var persisted=File.ReadAllText(testPrefs);
        if(persisted.Contains("not a receiver address",StringComparison.Ordinal) || ticker.Message.Contains("not a receiver address",StringComparison.Ordinal))
            throw new Exception("Invalid manual entry was persisted or exposed in details.");
        address.Text=selectedAddress;
        var start=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Start receiver"));
        start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(opens!=0||!Equals(start.Content,"Start receiver")) throw new Exception("Invalid Start opened audio or began admission.");
        dial.Text="15770.125";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.Width=window.MinWidth;window.Height=window.MinHeight;Dispatcher.UIThread.RunJobs();
        using(var minimum=window.CaptureRenderedFrame()){}
        if(presetList.Bounds.Height<46) throw new Exception($"Preset list has less than one full row: {presetList.Bounds.Height}.");
        if(presetList.ItemsSource?.Cast<ListBoxItem>().FirstOrDefault() is not {} preset||string.IsNullOrWhiteSpace(AutomationProperties.GetName(preset)))
            throw new Exception("Preset rows do not carry station and dial accessibility names.");
        if(dial.Bounds.Width<165||dial.Text!="15770.125") throw new Exception("Long dial is clipped at minimum requested width.");
        var library=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Library"));
        var cw=nodes.OfType<Button>().Single(t=>Equals(t.Content,"CW Desk"));
        var images=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Fax / SSTV"));
        double dockedWidth=scope.Bounds.Width;
        void DeskClick(Button button)
        {
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.CompleteWorkbenchTransitionForTest();
            Dispatcher.UIThread.RunJobs();
            using var frame=window.CaptureRenderedFrame();
        }
        DeskClick(library);
        if(scope.Bounds.Width<dockedWidth+200)throw new Exception("Closing Library did not widen the waterfall.");
        DeskClick(cw);
        if(Math.Abs(scope.Bounds.Width-dockedWidth)>5)throw new Exception("CW did not reopen the desk and restore scope width.");
        DeskClick(images);
        if(Math.Abs(scope.Bounds.Width-dockedWidth)>5)throw new Exception("Desk switch changed waterfall size.");
        DeskClick(library);
        if(presetList.Bounds.Height<46)throw new Exception("Library did not restore its preset page.");
        Console.WriteLine("PASS: Full-width scope, CW and image panes, and restores Library.");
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
            // Audio admission is immediate, but the local device wait outlasts the fixture's spectrum-only closure.
            Volatile.Write(ref deviceDelay,900);
            SetFixture("waterfall");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Stop receiver")&&Volatile.Read(ref output.Blocks)>0,"healthy receiver");
            PumpUntil(()=>scope.IsAudioOnly,"waterfall loss during audio device startup");
            Volatile.Write(ref output.Failure,-50);
            window.PollAudioFailure();
            window.PollAudioFailure();
            PumpUntil(()=>Equals(start.Content,"Start receiver")&&start.IsEnabled,"audio error cleanup");
            if(output.Disposals!=1||!ticker.Message.Contains("Audio output failed (-50)"))
                throw new Exception("Expected one disposal and a visible device error.");
            Volatile.Write(ref output.Failure,0);
            Volatile.Write(ref deviceDelay,0);
            var protocol=nodes.OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)=="Receiver protocol");
            protocol.SelectedItem="UberSDR";
            address.Text=args[0]+"/beta-uber";
            if(ticker.Message.Contains("Audio output failed")) throw new Exception("The old receiver's reason followed the selection.");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Stop receiver"),"UberSDR receiver");
            dial.Text="5950";
            tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if(!ticker.Message.StartsWith("Requested 5950 kHz")||!ticker.Message.Contains("not confirmed"))
                throw new Exception("A requested tune was shown as confirmed.");
            PumpUntil(()=>ticker.Message.StartsWith("UberSDR: Requested frequency is outside"),"UberSDR tune refusal");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpUntil(()=>Equals(start.Content,"Start receiver")&&start.IsEnabled,"stop UberSDR");
            if(!ticker.Message.Contains("Selected:")||ticker.Message.Contains("Target:")) throw new Exception("Expected Selected after stop.");
            protocol.SelectedItem="KiwiSDR";
            address.Text=args[0];
            SetFixture("slow-waterfall");
            start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            PumpFor(TimeSpan.FromMilliseconds(300));
            window.Close();
            PumpUntil(()=>!window.IsVisible,"close during connect");
            if(opens!=2) throw new Exception("Closing a pending connection opened an audio device.");
            Console.WriteLine("PASS: real UI Start/Cancel/Close against Kiwi loopback and simulated audio failure.");
        }
        Console.WriteLine("PASS: aligned actions, clipping, overflow-only ticker, inactive-window and keyboard pause, motion off. ");
        Console.WriteLine("PASS: named details and presets, retained preset height, rejected address persistence, and waterfall fallback.");
        File.Delete(testPrefs);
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
