using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KiwiDX;

sealed class RadioWindow : Window
{
    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse(hex));
    static readonly IBrush Green = Ink("#A3F5A8"), Dim = Ink("#A2B1B9"), Slate = Ink("#303C43");
    readonly DialFace face = new();
    readonly TuningDisplay display = new();
    readonly ComboBox receivers = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox protocol = new() { ItemsSource = new[] { "KiwiSDR", "UberSDR" }, SelectedIndex = 0 };
    readonly ComboBox modes = new() { ItemsSource = new[] { "AM", "USB", "LSB", "CW", "NFM" }, SelectedIndex = 0 };
    readonly TextBox address = new() { Watermark = "Receiver URL or host:port" };
#if UNDERCROFT_LINUX
    internal const string PlatformTitle = "Linux Beta 1", DialFont = "monospace", BodyFont = "sans-serif", TitleFont = "serif";
    const KeyModifiers QuickTuneModifier = KeyModifiers.Control;
    static string ConfigurationPath()
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!Path.IsPathFullyQualified(config ?? ""))
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(config!, "undercroft-receiver", "settings.json");
    }
    static IAudioPlayer DefaultAudio(double value) => new OpenAlPlayer(value);
#else
    internal const string PlatformTitle = "Mac Beta 2", DialFont = "Menlo", BodyFont = "Avenir Next", TitleFont = "Georgia";
    const KeyModifiers QuickTuneModifier = KeyModifiers.Meta;
    static string ConfigurationPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "Undercroft Receiver", "mac-pilot.json");
    static IAudioPlayer DefaultAudio(double value) => new AudioQueuePlayer(value);
#endif
    readonly TextBox frequency = new() { Text = "9395", FontSize = 29, FontFamily = new FontFamily(DialFont), Foreground = Green };
    readonly TextBlock status = new() { Text = "Choose a receiver and start listening.", Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock sessionNotice = new() { Text="Not connected.", Foreground=Dim, TextWrapping=TextWrapping.Wrap, MaxLines=2, TextTrimming=TextTrimming.CharacterEllipsis, Focusable=true };
    readonly TextBlock utc = new() { Foreground = Dim };
    readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 65, Width = 145 };
    readonly Button connect = ButtonFor("Start receiver", true);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly string configPath = ConfigurationPath();
    readonly List<ReceiverEntry> entries = Catalog.Featured.Where(x=>x.Protocol=="KiwiSDR").ToList();
    KiwiClient? kiwi;
    UberSdrClient? uber;
    IAudioPlayer? audio;
    readonly Func<double,IAudioPlayer> createAudio;
    bool busy, active, shuttingDown;
    readonly object sessionGate = new();
    Task transition = Task.CompletedTask;
    CancellationTokenSource? pendingStart;
    bool closingRequested;
    int session, zoom = 10;
    double hz = 9_395_000;
    public RadioWindow() : this(DefaultAudio) { }
    internal RadioWindow(Func<double,IAudioPlayer> createAudio)
    {
        this.createAudio=createAudio;
        Title = "Undercroft Receiver · " + PlatformTitle;
        Width = 1190; Height = 765; MinWidth = 810; MinHeight = 560;
        Background = Ink("#080D11"); Foreground = Ink("#E5EAEE");
        address.Text = entries[0].Address;
        receivers.ItemsSource = entries;
        receivers.SelectedIndex = 0;
        receivers.SelectionChanged += (_, _) =>
        {
            if (receivers.SelectedItem is ReceiverEntry rx) { protocol.SelectedIndex = rx.Protocol=="UberSDR"?1:0; address.Text = rx.Address; }
        };
        connect.Click += (_, _) => Toggle();
        volume.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) audio?.SetVolume(volume.Value/100); };
        frequency.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Tune(); e.Handled=true; } };
        modes.SelectionChanged += (_, _) => { if (active) Tune(); };
        KeyDown += (_, e) =>
        {
            if ((e.KeyModifiers & QuickTuneModifier) != 0 && e.Key == Key.L) { frequency.Focus(); frequency.SelectAll(); e.Handled = true; }
        };
        Content = BuildLayout();
        LoadPreferences();
        Tune();
        long lastSecond=-1;
        timer.Tick += (_, _) =>
        {
            PollAudioFailure();
            face.Advance();
            display.Advance();
            var now=DateTimeOffset.UtcNow;
            if(now.ToUnixTimeSeconds()!=lastSecond)
            {
                lastSecond=now.ToUnixTimeSeconds();
                utc.Text=now.ToString("HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
            }
        };
        timer.Start();
        Closing += async (_, e) =>
        {
            if (shuttingDown) return;
            if (!busy && !active) { SavePreferences(); timer.Stop(); return; }
            e.Cancel = true;
            if (closingRequested) return;
            closingRequested = true;
            pendingStart?.Cancel();
            await transition;
            if (active) await StopWithStatusAsync("Receiver stopped.");
            SavePreferences();
            timer.Stop();
            shuttingDown = true;
            Close();
        };
    }
    Control BuildLayout()
    {
        var layout = new Grid { RowDefinitions = new RowDefinitions("112,Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(16) };
        void Add(Control c,int row) { Grid.SetRow(c,row); layout.Children.Add(c); }
        Add(face,0);
        var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*,Auto"), ColumnSpacing=10 };
        controls.Children.Add(Panel("FREQUENCY  /  kHz", new StackPanel { Spacing=5, Children={frequency,Horizontal(modes, Click("Tune",()=>Tune()))} }));
        var rxControls = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing=8, RowSpacing=7 };
        Grid.SetColumnSpan(receivers,2); rxControls.Children.Add(receivers);
        Grid.SetRow(address,1); rxControls.Children.Add(address);
        Grid.SetRow(protocol,1); Grid.SetColumn(protocol,1); rxControls.Children.Add(protocol);
        var rxPanel = Panel("RECEIVER  /  NETWORK",rxControls); Grid.SetColumn(rxPanel,1); controls.Children.Add(rxPanel);
        var buttons = Panel("CONNECTION",new StackPanel { Spacing=7, Children = { connect, Click("Refresh receivers", async () => await RefreshAsync()) } });
        Grid.SetColumn(buttons,2); controls.Children.Add(buttons);
        Grid.SetRow(sessionNotice,1);
        var connectionLayout=new Grid { RowDefinitions=new RowDefinitions("Auto,Auto"), RowSpacing=5 };
        connectionLayout.Children.Add(controls); connectionLayout.Children.Add(sessionNotice);
        Add(connectionLayout,1);

        var middle = new Grid { ColumnDefinitions=new ColumnDefinitions("*,255"), ColumnSpacing=10 };
        middle.Children.Add(display);
        var banks = new ComboBox { ItemsSource = new[] { Catalog.All }.Concat(Catalog.Memories.Select(m => m.Bank).Distinct()).ToArray(),
            SelectedIndex = 0, HorizontalAlignment=HorizontalAlignment.Stretch };
        var stationList = new ListBox { Background=Brushes.Transparent };
        void Rebuild()
        {
            stationList.ItemsSource = Catalog.Memories.Where(m=>banks.SelectedIndex<=0 || Equals(m.Bank,banks.SelectedItem)).Select(m =>
                new ListBoxItem { Tag = m, Content = new StackPanel { Spacing=2, Children = {
                    new TextBlock { Text=m.Name, TextTrimming=TextTrimming.CharacterEllipsis },
                    new TextBlock { Text=FormattableString.Invariant($"{m.Khz:0.###} kHz  ·  {m.Mode}"), Foreground=Green, FontSize=11 }
                } } }).ToArray();
        }
        void TunePreset()
        {
            if(busy) return;
            if (stationList.SelectedItem is ListBoxItem { Tag: Memory preset })
            {
                frequency.Text=preset.Khz.ToString("0.###",CultureInfo.InvariantCulture);
                modes.SelectedItem=preset.Mode;
                if (modes.SelectedIndex<0) modes.SelectedIndex=0;
                Tune();
            }
        }
        banks.SelectionChanged += (_,_)=>Rebuild(); Rebuild();
        stationList.DoubleTapped += (_,_)=>TunePreset();
        var stations = new Grid { RowDefinitions=new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing=8 };
        stations.Children.Add(Legend("STATION LIBRARY  /  PRESETS"));
        Grid.SetRow(banks,1); stations.Children.Add(banks);
        Grid.SetRow(stationList,2); stations.Children.Add(stationList);
        var recall=Click("Tune preset",TunePreset); Grid.SetRow(recall,3); stations.Children.Add(recall);
        var side=Case(stations); Grid.SetColumn(side,1); middle.Children.Add(side);
        Add(middle,2);
        var footer=new Grid { ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing=12 };
        footer.Children.Add(Horizontal(Legend("VOLUME"),volume,Click("Zoom −",()=>Zoom(-1)),Click("Zoom +",()=>Zoom(1))));
        status.VerticalAlignment=VerticalAlignment.Center; Grid.SetColumn(status,1); footer.Children.Add(status);
        utc.VerticalAlignment=VerticalAlignment.Center; Grid.SetColumn(utc,2); footer.Children.Add(utc);
        Add(Case(footer),3);
        return layout;
    }
    static Control Case(Control content)=>new Border { Background=Ink("#131C22"), BorderBrush=Slate, BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(12), Padding=new Thickness(10), Child=content };
    static Control Panel(string caption,Control content)=>Case(new StackPanel { Spacing=6, Children={Legend(caption),content} });
    static TextBlock Legend(string text)=>new() { Text=text, FontSize=11, Foreground=Green, VerticalAlignment=VerticalAlignment.Center };
    static StackPanel Horizontal(params Control[] controls)
    {
        var result=new StackPanel { Orientation=Orientation.Horizontal, Spacing=7, VerticalAlignment=VerticalAlignment.Center };
        foreach(var c in controls) result.Children.Add(c);
        return result;
    }
    static Button ButtonFor(string name,bool primary=false)=>new()
    {
        Content=name, CornerRadius=new CornerRadius(7), FontSize=12, BorderThickness=new Thickness(1.25),
        BorderBrush=new LinearGradientBrush { StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
            GradientStops=new GradientStops{new(Color.Parse("#CDD9E1"),0),new(Color.Parse("#36444E"),0.55),new(Color.Parse("#788791"),1)} },
        Background=Ink(primary?"#245037":"#25313A"),
        Foreground=Ink(primary?"#DFFFE0":"#EBEFF2"), Padding=new Thickness(10,7)
    };
    static Button Click(string name,Action action) { var b=ButtonFor(name); b.Click+=(_,_)=>action(); return b; }
    static Button Click(string name,Func<Task> action) { var b=ButtonFor(name); b.Click+=async (_,_)=>await action(); return b; }
    string Mode => modes.SelectedItem as string ?? "AM";
    int Bandwidth => Mode switch { "AM"=>6000, "CW"=>500, "NFM"=>8000, _=>2600 };
    void Zoom(int change)
    {
        zoom=Math.Clamp(zoom+change,4,14);
        kiwi?.SetWaterfallView(zoom,hz); display.SetDial(hz,zoom,clear:true);
    }
    bool Tune()
    {
        string raw=(frequency.Text??"").Trim();
        double multiplier=1000;
        if(raw.EndsWith("MHz",StringComparison.OrdinalIgnoreCase)) { multiplier=1_000_000; raw=raw[..^3].Trim(); }
        else if(raw.EndsWith("kHz",StringComparison.OrdinalIgnoreCase)) raw=raw[..^3].Trim();
        if(!double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var dial) || !double.IsFinite(dial) || dial*multiplier is <10000 or >30000000)
        { ShowSession("Enter 10–30000 kHz, or use a suffix like 9.395 MHz."); frequency.Focus(); return false; }
        var previous = hz; hz=dial*multiplier;
        frequency.Text=(hz/1000).ToString("0.###",CultureInfo.InvariantCulture);
        display.SetDial(hz,zoom,clear:previous!=hz);
        if(active && kiwi is not null) { kiwi.SetMode(Mode); kiwi.SetBandwidth(Bandwidth); kiwi.SetFrequency(hz); kiwi.SetWaterfallView(zoom,hz); }
        if(active) uber?.Tune(hz,Mode,Bandwidth);
        if(previous != hz) audio?.Clear();
        if (active) status.Text=FormattableString.Invariant($"Tuned to {hz/1000:0.###} kHz · {Mode}");
        return true;
    }
    async Task RefreshAsync()
    {
        try
        {
            status.Text="Refreshing the public KiwiSDR directory…";
            var list=Discovery.ParseDirectory(await Discovery.Fetch(Discovery.DirectoryUrl));
            var starterAddresses=entries.Select(x=>x.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(!list.Any(x=>x.Protocol=="KiwiSDR" && !starterAddresses.Contains(x.Address)))
                throw new IOException("The directory returned no additional KiwiSDRs; kept the current list.");
            if (busy || active || closingRequested) { status.Text="Receiver list unchanged while connected."; return; }
            var selected=receivers.SelectedItem as ReceiverEntry;
            var oldAddress=address.Text;
            var oldProtocol=protocol.SelectedIndex;
            var all=entries.Concat(list.Where(x=>x.Protocol=="KiwiSDR")).DistinctBy(x=>x.Address,StringComparer.OrdinalIgnoreCase).ToArray();
            receivers.ItemsSource=all;
            if(selected is not null) receivers.SelectedItem=selected;
            address.Text=oldAddress; protocol.SelectedIndex=oldProtocol;
            status.Text=$"{all.Length} KiwiSDRs available to try.";
        }
        catch(Exception ex) { status.Text=$"Directory unavailable. Starter receivers still work. {ex.Message}"; }
    }
    internal void PollAudioFailure()
    {
        if (active && !busy && audio is { FailureCode: not 0 } failed)
            transition = StopWithStatusAsync($"Audio output failed ({failed.FailureCode}). Try starting again.");
    }
    void ShowSession(string message)
    {
        sessionNotice.Text = message;
        ToolTip.SetTip(sessionNotice, message);
    }
    void SetTargetEnabled(bool enabled)
    {
        receivers.IsEnabled = address.IsEnabled = protocol.IsEnabled = enabled;
    }
    void Toggle()
    {
        if (closingRequested) return;
        if (pendingStart is { IsCancellationRequested: false } attempt)
        {
            attempt.Cancel();
            connect.IsEnabled = false;
            ShowSession("Cancelling connection…");
            return;
        }
        if (busy) return;
        transition = active ? StopWithStatusAsync("Receiver stopped.") : StartAsync();
    }
    async Task StartAsync()
    {
        if(!Discovery.Validate(address.Text??"",out var root)||root.Query.Length!=0||root.Fragment.Length!=0||root.AbsolutePath!="/")
        { ShowSession("Enter the receiver's base address, without a path or query."); address.Focus(); return; }
        if(!Tune()) return;
        using var attempt = new CancellationTokenSource();
        pendingStart = attempt;
        busy = true;
        SetTargetEnabled(false);
        frequency.IsEnabled = modes.IsEnabled = false;
        var id = ++session;
        string? error = null;
        display.Reset();
        var host = root.IsDefaultPort ? root.Host : root.Authority;
        var name = receivers.SelectedItem is ReceiverEntry item &&
            Discovery.Validate(item.Address,out var listed) && listed == root ? $"{item.Name} · {host}" : host;
        face.State=1; ShowSession($"Connecting to {name}…"); connect.Content="Cancel connection";
        void Pcm(byte[] pcm)
        {
            lock (sessionGate)
            {
                if (id != session || !active) return;
                audio?.Add(pcm);
                display.Beat(pcm);
            }
        }
        void ReceiverLost(string message) => Dispatcher.UIThread.Post(() =>
        {
            if (id != session) return;
            error=message;
            if(active && !busy && !closingRequested) transition=StopWithStatusAsync(message);
        });
        try
        {
            if(protocol.SelectedIndex==1)
            {
                uber=new UberSdrClient();
                uber.Audio+=Pcm; uber.Disconnected+=ReceiverLost;
                await uber.ConnectAsync(root.AbsoluteUri,hz,Mode,Bandwidth,attempt.Token);
            }
            else
            {
                kiwi=new KiwiClient(playbackEnabled:false);
                kiwi.DemodulatedAudio+=Pcm;
                kiwi.WaterfallLine+=(_,line)=> { lock (sessionGate) { if(id==session && active) display.Push(line); } };
                kiwi.Level+=value=> { lock (sessionGate) { if(id==session && active) face.PushLevel(value); } };
                kiwi.WaterfallUnavailable+=(_,reason)=> { lock (sessionGate) { if(id==session && active) display.LoseSpectrum(reason); } };
                kiwi.Error+=(_,err)=>ReceiverLost(err);
                await kiwi.ConnectAsync(root.AbsoluteUri,hz,Mode.ToLowerInvariant(),Bandwidth,attempt.Token);
            }
            attempt.Token.ThrowIfCancellationRequested();
            if(error is not null) throw new IOException(error);
            if (!(kiwi?.IsConnected ?? uber?.IsConnected ?? false)) throw new IOException("Receiver disconnected during startup.");
#if UNDERCROFT_LINUX
            var startingVolume = volume.Value / 100;
            var player = await Task.Run(() => createAudio(startingVolume), attempt.Token);
            if (attempt.IsCancellationRequested || error is not null || !(kiwi?.IsConnected ?? uber?.IsConnected ?? false))
            {
                player.Dispose();
                attempt.Token.ThrowIfCancellationRequested();
                throw new IOException(error ?? "Receiver disconnected during audio startup.");
            }
            player.SetVolume(volume.Value / 100);
#else
            var player = createAudio(volume.Value/100);
#endif
            if(uber is not null) display.LoseSpectrum("This receiver does not supply a waterfall.");
            lock (sessionGate) { audio=player; active=true; }
            kiwi?.SetWaterfallView(zoom,hz);
            kiwi?.RequestAudio();
            face.State=2; display.Active=true; connect.Content="Stop receiver";
            ShowSession($"Receiving: {name}");
            SavePreferences();
        }
        catch(Exception ex)
        {
            await StopAsync();
            if (!closingRequested)
                ShowSession(attempt.IsCancellationRequested ? "Connection cancelled." : $"Could not start: {error??ex.Message}");
        }
        finally
        {
            pendingStart = null; busy=false; connect.IsEnabled=!closingRequested;
            frequency.IsEnabled = modes.IsEnabled = !closingRequested;
            if(!active && !closingRequested) SetTargetEnabled(true);
        }
    }
    async Task StopWithStatusAsync(string message)
    {
        busy=true; connect.IsEnabled=false;
        try { await StopAsync(); ShowSession(message); }
        finally { busy=false; connect.IsEnabled=!closingRequested; if(!closingRequested) SetTargetEnabled(true); }
    }
    async Task StopAsync()
    {
        IAudioPlayer? oldAudio;
        lock (sessionGate) { session++; active=false; oldAudio=audio; audio=null; }
        face.State=0; face.PushLevel(-120); display.Reset();
        connect.Content="Start receiver";
        var oldKiwi=kiwi; kiwi=null;
        var oldUber=uber; uber=null;
        oldAudio?.Dispose();
        try { if(oldKiwi is not null) await oldKiwi.DisposeAsync(); }
        catch(Exception ex) { status.Text=ex.Message; }
        try { if(oldUber is not null) await oldUber.DisposeAsync(); }
        catch(Exception ex) { status.Text=ex.Message; }
    }
    void LoadPreferences()
    {
        try
        {
            if(!File.Exists(configPath)) return;
            var pref=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(configPath));
            if(pref is null) return;
            receivers.SelectedItem=pref.Protocol=="KiwiSDR" ? entries.FirstOrDefault(x=>x.Address.Equals(pref.Address,StringComparison.OrdinalIgnoreCase)) : null;
            address.Text=pref.Address; protocol.SelectedIndex=pref.Protocol=="UberSDR"?1:0;
            frequency.Text=pref.Frequency; modes.SelectedItem=pref.Mode;
            if(modes.SelectedIndex<0) modes.SelectedIndex=0;
            volume.Value=Math.Clamp(pref.Volume,0,100);
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException) { }
    }
    void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.WriteAllText(configPath+".tmp",JsonSerializer.Serialize(new Preferences(address.Text??"",protocol.SelectedItem as string??"KiwiSDR",frequency.Text??"9395",Mode,volume.Value)));
            File.Move(configPath+".tmp",configPath,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }
    sealed record Preferences(string Address,string Protocol,string Frequency,string Mode,double Volume);
}
