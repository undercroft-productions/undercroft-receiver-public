using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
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
    internal const string PlatformTitle = "Linux Beta 2", DialFont = "monospace", BodyFont = "sans-serif", TitleFont = "serif";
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
    internal const string PlatformTitle = "Mac Beta 3", DialFont = "Menlo", BodyFont = "Avenir Next", TitleFont = "Georgia";
    const KeyModifiers QuickTuneModifier = KeyModifiers.Meta;
    static string ConfigurationPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "Undercroft Receiver", "mac-pilot.json");
    static IAudioPlayer DefaultAudio(double value) => new AudioQueuePlayer(value);
#endif
    readonly TextBox frequency = new() { Text = "9395", FontSize = 29, Padding = new Thickness(8,2), MinHeight=40, FontFamily = new FontFamily(DialFont), Foreground = Green };
    readonly TextBlock status = new() { Text = "Choose a receiver and start listening.", Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ReceiverTicker ticker=new();
    readonly CheckBox scroll=new() { Content="Scroll details", IsChecked=true, FontSize=12, MinHeight=32,
        VerticalContentAlignment=VerticalAlignment.Center };
    const string ReadyNotice="Choose a receiver and start listening.";
    string notice=ReadyNotice;
    (string Address,string Protocol) savedRoute;
    (Uri Address,string Protocol)? attemptedRoute;
    bool loadingPreferences=true, scrubPreferences;
    readonly TextBlock utc = new() { Foreground = Dim };
    readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 65, Width = 145 };
    readonly Button connect = ButtonFor("Start receiver", true);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly string configPath;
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
    internal RadioWindow(Func<double,IAudioPlayer> createAudio, string? preferencesFile=null)
    {
        this.createAudio=createAudio;
        configPath=preferencesFile??ConfigurationPath();
        savedRoute=(entries[0].Address,"KiwiSDR");
        AutomationProperties.SetName(frequency,"Frequency in kHz");
        AutomationProperties.SetName(modes,"Demodulation mode");
        AutomationProperties.SetName(receivers,"Preset receiver");
        AutomationProperties.SetName(protocol,"Receiver protocol");
        AutomationProperties.SetName(address,"Receiver address");
        AutomationProperties.SetName(volume,"Audio volume");
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        ticker.DetailsRequested+=async()=>await ShowDetailsAsync();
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
        address.TextChanged+=(_,_)=>TargetChanged();
        protocol.SelectionChanged+=(_,_)=>TargetChanged();
        scroll.IsCheckedChanged+=(_,_)=>{
            ticker.SetMotion(scroll.IsChecked==true);
            if(!loadingPreferences) SavePreferences();
        };
        ToolTip.SetTip(scroll,"Scroll long receiver details. Hover over the line or focus it with Tab to pause.");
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
        loadingPreferences=false;
        ticker.SetMotion(scroll.IsChecked==true);
        RefreshTicker();
        Tune();
        if(scrubPreferences) SavePreferences();
        long lastSecond=-1;
        timer.Tick += (_, _) =>
        {
            PollAudioFailure();
            face.Advance();
            display.Advance();
            ticker.Advance(Environment.TickCount64,IsActive&&WindowState!=WindowState.Minimized);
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
        // On short screens give the list room while keeping the action rows aligned.
        layout.SizeChanged+=(_,_)=> {
            var wanted=new GridLength(layout.Bounds.Height<570 ? 90 : 112);
            if(layout.RowDefinitions[0].Height!=wanted) layout.RowDefinitions[0].Height=wanted;
        };
        var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("245,*"), ColumnSpacing=10 };
        var tunePane=new Grid { RowDefinitions=new RowDefinitions("18,40,34,34"), RowSpacing=5 };
        var dialActions=Horizontal(modes,Click("Tune",()=>Tune()));
        var tuneLegend=Legend("01  /  FREQUENCY");
        tuneLegend.ZIndex=1; tuneLegend.Height=16;
        Place(tunePane,tuneLegend,0);
        Place(tunePane,new TextBlock { Text="kHz  ·  add MHz to enter MHz", FontSize=11, Height=18, Foreground=Dim,
            TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center },2);
        Place(tunePane,frequency,1);
        Place(tunePane,dialActions,3);
        controls.Children.Add(Case(tunePane));

        var rxPane=new Grid { RowDefinitions=new RowDefinitions("18,40,34,34"), RowSpacing=5 };
        rxPane.Children.Add(Legend("02  /  RECEIVER  /  INPUT"));
        var addressRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing=7 };
        addressRow.Children.Add(address); Place(addressRow,protocol,0,1);
        Place(rxPane,receivers,1); Place(rxPane,addressRow,2);
        var rxActions=new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"), ColumnSpacing=5 };
        rxActions.Children.Add(Horizontal(connect,Click("Refresh",async()=>await RefreshAsync())));
        Place(rxActions,scroll,0,1);
        Place(rxPane,rxActions,3);
        Place(controls,Case(rxPane),0,1);
        var connectionLayout=new Grid { RowDefinitions=new RowDefinitions("Auto,Auto"), RowSpacing=5 };
        connectionLayout.Children.Add(controls);
        Place(connectionLayout,new Border { Background=Ink("#10191C"), BorderBrush=Slate, BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(5), Child=ticker },1);
        Add(connectionLayout,1);

        var middle = new Grid { ColumnDefinitions=new ColumnDefinitions("*,255"), ColumnSpacing=10 };
        middle.Children.Add(display);
        var banks = new ComboBox { ItemsSource = new[] { Catalog.All }.Concat(Catalog.Memories.Select(m => m.Bank).Distinct()).ToArray(),
            SelectedIndex = 0, HorizontalAlignment=HorizontalAlignment.Stretch };
        AutomationProperties.SetName(banks,"Preset bank");
        var stationList = new ListBox { Background=Brushes.Transparent };
        AutomationProperties.SetName(stationList,"Station frequency presets; not a live schedule");
        var recall=Click("Tune",()=>TunePreset());
        AutomationProperties.SetName(recall,"Tune selected preset");
        ToolTip.SetTip(recall,"Tune the selected frequency preset; schedule and reception are not verified.");
        recall.IsEnabled=false;
        stationList.SelectionChanged+=(_,_)=>recall.IsEnabled=stationList.SelectedItem is not null;
        void Rebuild()
        {
            stationList.ItemsSource = Catalog.Memories.Where(m=>banks.SelectedIndex<=0 || Equals(m.Bank,banks.SelectedItem)).Select(m =>
                {
                    var dialLabel=FormattableString.Invariant($"{m.Khz:0.###} kHz · {m.Mode}");
                    var row=new ListBoxItem { Tag=m, Content=new StackPanel { Spacing=2, Children = {
                    new TextBlock { Text=m.Name, TextTrimming=TextTrimming.CharacterEllipsis },
                    new TextBlock { Text=dialLabel, Foreground=Green, FontSize=11 }
                    } } };
                    AutomationProperties.SetName(row,$"{m.Name}, {dialLabel}");
                    return row;
                }).ToArray();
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
        stationList.KeyDown+=(_,e)=> { if(e.Key==Key.Enter) { TunePreset(); e.Handled=true; } };
        var stations=new Grid { RowDefinitions=new RowDefinitions("Auto,Auto,*"), RowSpacing=5 };
        stations.Children.Add(Legend("PRESETS  /  FREQUENCY MEMORY"));
        var options=new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"), ColumnSpacing=6 };
        options.Children.Add(banks); Place(options,recall,0,1);
        Place(stations,options,1);
        Place(stations,stationList,2);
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
    static void Place(Grid grid,Control child,int row,int column=0)
    {
        Grid.SetRow(child,row); Grid.SetColumn(child,column); grid.Children.Add(child);
    }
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
        if (active && uber is { } client)
        {
            ShowSession(FormattableString.Invariant($"Requested {hz/1000:0.###} kHz · {Mode}; tune not confirmed."));
            client.Tune(hz,Mode,Bandwidth);
        }
        if(previous != hz) audio?.Clear();
        if (active && uber is null) ShowSession(FormattableString.Invariant($"Tuned to {hz/1000:0.###} kHz · {Mode}"));
        else if(!active) ShowSession(ReadyNotice);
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
            transition = StopWithStatusAsync((failed.FailureReason ?? $"Audio output failed ({failed.FailureCode}).")+" Try starting again.");
    }
    void ShowSession(string message)
    {
        message=string.Join(" ",message.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(message.Length>240) message=message[..239].TrimEnd()+"…";
        notice=message;
        if(status.Text!=message) status.Text=message;
        RefreshTicker();
    }
    static bool ValidRoute(string? address,string protocolName,out Uri root)
    {
        return Discovery.Validate(address?.Trim()??"",out root) && root.Query.Length==0 &&
            root.Fragment.Length==0 && (protocolName=="UberSDR" || root.AbsolutePath=="/");
    }
    string ProtocolName => protocol.SelectedItem as string ?? "KiwiSDR";
    void TargetChanged()
    {
        if(!busy && !active && !loadingPreferences)
        {
            attemptedRoute=null;
            ShowSession(ReadyNotice);
        }
        else RefreshTicker();
    }
    void RefreshTicker()
    {
        var protocolName=ProtocolName;
        var valid=ValidRoute(address.Text,protocolName,out var root);
        if ((active||pendingStart is not null)&&attemptedRoute is { } target)
        {
            root=target.Address; protocolName=target.Protocol; valid=true;
        }
        var host=valid ? root.Authority : "";
        var selected=receivers.SelectedItem is ReceiverEntry rx && rx.Protocol==protocolName &&
            ValidRoute(rx.Address,protocolName,out var listed) && valid && root==listed ? rx : null;
        string stage=active?"Active":pendingStart is not null?"Target":"Selected";
        var entries=new[] { notice,
            selected is not null ? $"{stage}: {selected.Name}" : host.Length>0 ? $"{stage}: manual receiver" : "",
            selected?.Place, host.Length>0?protocolName:"", host };
        ticker.SetMessage(string.Join("   •   ",entries
            .Where(v=>!string.IsNullOrWhiteSpace(v))
            .Select(v=>string.Join(" ",v!.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)))));
    }
    async Task ShowDetailsAsync()
    {
        var details=new TextBox { Text=ticker.Message, IsReadOnly=true, TextWrapping=TextWrapping.Wrap, AcceptsReturn=true };
        AutomationProperties.SetName(details,"Full receiver details");
        var close=ButtonFor("Close");
        var dialog=new Window { Title="Receiver details", Width=530, Height=235,
            MinWidth=330, MinHeight=160, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Background, Foreground=Foreground };
        close.Click+=(_,_)=>dialog.Close();
        dialog.KeyDown+=(_,e)=> { if(e.Key==Key.Escape) { e.Handled=true;dialog.Close(); } };
        var content=new Grid { RowDefinitions=new RowDefinitions("*,Auto"), RowSpacing=10,Margin=new Thickness(14) };
        content.Children.Add(details); Place(content,close,1);
        dialog.Content=content;
        dialog.Opened+=(_,_)=>details.Focus();
        await dialog.ShowDialog(this);
        ticker.Focus();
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
        if(!ValidRoute(address.Text,ProtocolName,out var root))
        { ShowSession("Enter a valid receiver base address without a query or fragment. For KiwiSDR, use host and port only."); address.Focus(); return; }
        if(!Tune()) return;
        using var attempt = new CancellationTokenSource();
        pendingStart = attempt;
        attemptedRoute=(root,ProtocolName);
        busy = true;
        SetTargetEnabled(false);
        frequency.IsEnabled = modes.IsEnabled = false;
        var id = ++session;
        string? error = null;
        display.Reset();
        face.State=1; ShowSession("Connecting…"); connect.Content="Cancel connection";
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
                uber.Status+=message=>Dispatcher.UIThread.Post(()=>{
                    if(id==session && active && !closingRequested) ShowSession("UberSDR: "+message);
                });
                await uber.ConnectAsync(root.AbsoluteUri,hz,Mode,Bandwidth,attempt.Token);
            }
            else
            {
                kiwi=new KiwiClient(playbackEnabled:false);
                kiwi.DemodulatedAudio+=Pcm;
                kiwi.WaterfallLine+=(_,line)=> { lock (sessionGate) { if(id==session) display.Push(line); } };
                kiwi.Level+=value=> { lock (sessionGate) { if(id==session && active) face.PushLevel(value); } };
                kiwi.WaterfallUnavailable+=(_,reason)=> { lock (sessionGate) { if(id==session) display.LoseSpectrum(reason); } };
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
            ShowSession("Receiving");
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
            RefreshTicker();
        }
    }
    async Task StopWithStatusAsync(string message)
    {
        busy=true; connect.IsEnabled=false;
        try { await StopAsync(); ShowSession(message); }
        finally { busy=false; connect.IsEnabled=!closingRequested; if(!closingRequested) SetTargetEnabled(true); RefreshTicker(); }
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
            string protocolName=pref.Protocol=="UberSDR"?"UberSDR":"KiwiSDR";
            bool valid=ValidRoute(pref.Address,protocolName,out var root);
            if(valid) savedRoute=(root.AbsoluteUri,protocolName);
            receivers.SelectedItem=savedRoute.Protocol=="KiwiSDR" ? entries.FirstOrDefault(x=>
                ValidRoute(x.Address,"KiwiSDR",out var entry) && entry.AbsoluteUri==savedRoute.Address) : null;
            address.Text=savedRoute.Address; protocol.SelectedIndex=savedRoute.Protocol=="UberSDR"?1:0;
            frequency.Text=pref.Frequency; modes.SelectedItem=pref.Mode;
            if(modes.SelectedIndex<0) modes.SelectedIndex=0;
            volume.Value=Math.Clamp(pref.Volume,0,100);
            scroll.IsChecked=pref.ScrollReceiverDetails;
            scrubPreferences=!valid;
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException) { }
    }
    void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            if(ValidRoute(address.Text,ProtocolName,out var root)) savedRoute=(root.AbsoluteUri,ProtocolName);
            File.WriteAllText(configPath+".tmp",JsonSerializer.Serialize(new Preferences(savedRoute.Address,savedRoute.Protocol,
                FormattableString.Invariant($"{hz/1000:0.###}"),Mode,volume.Value,scroll.IsChecked==true)));
            File.Move(configPath+".tmp",configPath,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }
    sealed record Preferences(string Address,string Protocol,string Frequency,string Mode,double Volume,bool ScrollReceiverDetails=true);
}
