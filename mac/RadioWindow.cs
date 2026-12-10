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

sealed partial class RadioWindow : Window
{
    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse(hex));
    static readonly IBrush Green = Ink("#A3F5A8"), Dim = Ink("#A2B1B9"), Slate = Ink("#303C43");
    readonly DialFace face = new();
    readonly TuningDisplay display = new();
    readonly ComboBox receivers = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox protocol = new() { ItemsSource = new[] { "KiwiSDR", "UberSDR", "OpenWebRX", "SDRconnect", "WebSDR" }, SelectedIndex = 0 };
    readonly ComboBox modes = new() { ItemsSource = new[] { "AM", "USB", "LSB", "CW", "NFM", "WFM" }, SelectedIndex = 0 };
    readonly ComboBox profiles = new(){IsVisible=false,HorizontalAlignment=HorizontalAlignment.Stretch};
    double? profileCenter, profileSpan;
    readonly TextBox address = new() { Watermark = "Receiver URL or host:port" };
#if UNDERCROFT_LINUX
    internal const string PlatformTitle = "2.0.5 Linux Beta 4", DialFont = "monospace", BodyFont = "sans-serif", TitleFont = "serif";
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
    internal const string PlatformTitle = "2.0.5 Mac Beta 5", DialFont = "Menlo", BodyFont = "Avenir Next", TitleFont = "Georgia";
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
    const string ReadyNotice="Ready · start receiver.";
    string notice=ReadyNotice;
    (string Address,string Protocol) savedRoute;
    (Uri Address,string Protocol)? attemptedRoute;
    bool loadingPreferences=true, scrubPreferences;
    readonly TextBlock utc = new() { Foreground = Dim };
    readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 65, Width = 145 };
    readonly Button connect = ButtonFor("Start receiver", true);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly string configPath;
    readonly List<ReceiverEntry> entries = Catalog.Featured.Where(x=>x.Protocol is "KiwiSDR" or "UberSDR" or "OpenWebRX" or "SDRconnect" or "WebSDR").ToList();
    KiwiClient? kiwi;
    UberSdrClient? uber;
    IDesktopProfiledReceiver? extra;
    IAudioPlayer? audio;
    readonly Func<double,IAudioPlayer> createAudio;
    bool busy, active, shuttingDown;
    readonly object sessionGate = new();
    Task transition = Task.CompletedTask;
    CancellationTokenSource? pendingStart;
    bool closingRequested;
    int session, zoom = 10;
    double hz = 9_395_000;
    string currentMode="AM";
    readonly DecoderDesk decoderDesk;
    public RadioWindow() : this(DefaultAudio) { }
    internal RadioWindow(Func<double,IAudioPlayer> createAudio, string? preferencesFile=null)
    {
        this.createAudio=createAudio;
        configPath=preferencesFile??ConfigurationPath();
        decoderDesk=new DecoderDesk(createAudio,khz=>SetDial(khz,"USB"),()=>active,()=>busy||active);
        LoadWorkbench();
        savedRoute=(entries[0].Address,"KiwiSDR");
        AutomationProperties.SetName(frequency,"Frequency in kHz");
        AutomationProperties.SetName(modes,"Demodulation mode");
        AutomationProperties.SetName(receivers,"Preset receiver");
        AutomationProperties.SetName(protocol,"Receiver protocol");
        AutomationProperties.SetName(address,"Receiver address");
        AutomationProperties.SetName(profiles,"OpenWebRX profile");
        profiles.SelectionChanged+=(_,_)=>{if(profiles.IsVisible&&profiles.SelectedItem is ProfileOption choice)extra?.SelectProfile(choice.Id);};
        AutomationProperties.SetName(volume,"Audio volume");
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        ticker.DetailsRequested+=async()=>await ShowDetailsAsync();
        Title = "Undercroft Receiver · " + PlatformTitle;
        Width = 1190; Height = 765; MinWidth = 810; MinHeight = 675;
        Background = Ink("#080D11"); Foreground = Ink("#E5EAEE");
        address.Text = entries[0].Address;
        receivers.ItemsSource = entries;
        receivers.SelectedIndex = 0;
        receivers.SelectionChanged += (_, _) =>
        {
            if (receivers.SelectedItem is ReceiverEntry rx) { protocol.SelectedItem=rx.Protocol; address.Text = rx.Address; }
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
        modes.SelectionChanged += (_, _) => { if (active&&!settingDial) Tune(); };
        KeyDown += (_, e) =>
        {
            if(e.Key==Key.Escape&&activeDesk is not null&&!receivers.IsDropDownOpen&&!profiles.IsDropDownOpen&&!protocol.IsDropDownOpen&&!modes.IsDropDownOpen){SetDesk(null);e.Handled=true;return;}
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
            AdvanceWorkbench();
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
        Closed+=(_,_)=>{FinishRecording();decoderDesk.Dispose();};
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
        var receiverRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=7};
        receiverRow.Children.Add(receivers);Place(receiverRow,profiles,0,1);
        Place(rxPane,receiverRow,1); Place(rxPane,addressRow,2);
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

        Add(BuildWorkbench(),2);
        var footer=new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto"), RowDefinitions=new RowDefinitions("Auto,Auto"), ColumnSpacing=12,RowSpacing=6 };
        var lower=Horizontal(Legend("VOLUME"),volume,Click("Zoom −",()=>Zoom(-1)),Click("Zoom +",()=>Zoom(1)),recordWav,
            libraryButton,cwButton,imagesButton);
        footer.Children.Add(lower);Grid.SetColumnSpan(lower,2);
        status.VerticalAlignment=VerticalAlignment.Center;Place(footer,status,1);
        utc.VerticalAlignment=VerticalAlignment.Center;Place(footer,Horizontal(BuildWeather(),utc),1,1);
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
    int Bandwidth => Mode switch { "AM"=>6000, "CW"=>500, "NFM"=>8000, "WFM"=>150000, _=>2600 };
    record ProfileOption(string Id,string Name){public override string ToString()=>Name;}
    bool Connected=>kiwi?.IsConnected==true||uber?.IsConnected==true||extra?.IsConnected==true;
    void SetWaterfall(bool clear=true)
    {
        var span=30_000_000/Math.Pow(2,zoom);
        double center=hz;
        if(profileSpan is >0&&profileCenter is { } p)
        {
            span=Math.Min(span,profileSpan.Value);
            center=Math.Clamp(hz,p-(profileSpan.Value-span)/2,p+(profileSpan.Value-span)/2);
        }
        display.SetDial(hz,zoom,clear,center,span);
        extra?.SetView(center,span);
    }
    void Zoom(int change)
    {
        zoom=Math.Clamp(zoom+change,4,14);
        kiwi?.SetWaterfallView(zoom,hz);SetWaterfall();
    }
    bool Tune()
    {
        string raw=(frequency.Text??"").Trim();
        double multiplier=1000;
        if(raw.EndsWith("MHz",StringComparison.OrdinalIgnoreCase)) { multiplier=1_000_000; raw=raw[..^3].Trim(); }
        else if(raw.EndsWith("kHz",StringComparison.OrdinalIgnoreCase)) raw=raw[..^3].Trim();
        if(!double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var dial) || !ReceiverCapabilities.Accepts(ProtocolName,dial*multiplier/1000))
        {
            var range=ReceiverCapabilities.Range(ProtocolName);
            ShowSession(FormattableString.Invariant($"Enter {range.Min:0}–{range.Max:0} kHz, or use a suffix like 9.395 MHz."));
            frequency.Focus(); return false;
        }
        if(Mode=="WFM"&&ProtocolName!="SDRconnect")
        {
            var oldSetting=settingDial;settingDial=true;
            try{modes.SelectedItem="AM";}finally{settingDial=oldSetting;}
        }
        var previous=hz;var oldMode=currentMode;hz=dial*multiplier;currentMode=Mode;
        if(previous!=hz||oldMode!=currentMode)decoderDesk.SourceChanged("Dial changed · start a new live decode.");
        frequency.Text=(hz/1000).ToString("0.###",CultureInfo.InvariantCulture);
        SetWaterfall(clear:previous!=hz);
        if(active && kiwi is not null) { kiwi.SetMode(Mode); kiwi.SetBandwidth(Bandwidth); kiwi.SetFrequency(hz); kiwi.SetWaterfallView(zoom,hz); }
        if (active && uber is { } client)
        {
            ShowSession(FormattableString.Invariant($"Requested {hz/1000:0.###} kHz · {Mode}; tune not confirmed."));
            client.Tune(hz,Mode,Bandwidth);
        }
        if(active&&extra is { } other)
        {
            other.Tune(hz,Mode,Bandwidth);
            ShowSession(FormattableString.Invariant($"Requested {hz/1000:0.###} kHz · {Mode}; tune not confirmed."));
        }
        if(previous!=hz)audio?.Clear();
        if(active&&uber is null&&extra is null) ShowSession(FormattableString.Invariant($"Tuned to {hz/1000:0.###} kHz · {Mode}"));
        else if(!active) ShowSession(ReadyNotice);
        return true;
    }
    async Task RefreshAsync()
    {
        try
        {
            status.Text="Refreshing the public receiver directory…";
            var list=Discovery.ParseDirectory(await Discovery.Fetch(Discovery.DirectoryUrl));
            var starterAddresses=Catalog.Featured.Select(x=>x.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(!list.Any(x=>!starterAddresses.Contains(x.Address)))
                throw new IOException("The directory returned no additional receivers; kept the current list.");
            if (busy || active || closingRequested) { status.Text="Receiver list unchanged while connected."; return; }
            var selected=receivers.SelectedItem as ReceiverEntry;
            var oldAddress=address.Text;
            var oldProtocol=protocol.SelectedIndex;
            var all=entries.Concat(list.Where(x=>x.Protocol is "KiwiSDR" or "OpenWebRX" or "WebSDR")).DistinctBy(x=>x.Protocol+" "+x.Address,StringComparer.OrdinalIgnoreCase).ToArray();
            entries.Clear();entries.AddRange(all);
            receivers.ItemsSource=entries.ToArray();
            RefreshLibraryReceivers();
            if(selected is not null) receivers.SelectedItem=selected;
            address.Text=oldAddress; protocol.SelectedIndex=oldProtocol;
            status.Text=$"{all.Length} receivers available to try.";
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
        var footerText=message;
        if(message==ReadyNotice)
            footerText=!ValidRoute(address.Text,ProtocolName,out _)?"Choose a receiver or enter an address.":
                ProtocolName=="WebSDR"?"Ready · open receiver in browser.":message;
        if(status.Text!=footerText)status.Text=footerText;
        RefreshTicker();
    }
    static bool ValidRoute(string? address,string protocolName,out Uri root)
    {
        return ReceiverCapabilities.TryAddress(protocolName,address?.Trim()??"",out root)&&root.Query.Length==0&&root.Fragment.Length==0&&
            (protocolName!="KiwiSDR"||root.AbsolutePath=="/");
    }
    string ProtocolName => protocol.SelectedItem as string ?? "KiwiSDR";
    void TargetChanged()
    {
        if(!busy && !active && !loadingPreferences)
        {
            attemptedRoute=null;
            connect.Content=ProtocolName=="WebSDR"?"Open browser":"Start receiver";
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
        var entries=new[] { notice==ReadyNotice?status.Text:notice,
            selected is not null ? $"{stage}: {selected.Name}" : host.Length>0 ? $"{stage}: manual receiver" : "",
            selected?.Place, host.Length>0?protocolName:"", host };
        if(active)display.SetNotice("Waiting for spectrum","Receiver connected · "+DialSummary());
        else if(pendingStart is not null)display.SetNotice(pendingStart.IsCancellationRequested?"Cancelling connection…":"Connecting…",selected?.Name??(valid?host:"Selected receiver"));
        else if(notice!=ReadyNotice)display.SetNotice(notice.Contains("busy",StringComparison.OrdinalIgnoreCase)?"Receiver busy":notice,"Choose another receiver in Library, or retry.");
        else display.SetNotice(valid?"Ready · "+(selected?.Name??host):"Choose a receiver",valid?(protocolName=="WebSDR"?"Open the selected receiver in your browser.":"Start receiver to listen at "+DialSummary()+"."):"Pick a station in Library or enter a receiver address.");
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
        if(!Tune())return;
        if(ProtocolName=="WebSDR"){
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(root.AbsoluteUri){UseShellExecute=true});ShowSession("Opened WebSDR in the browser · tune there.");SavePreferences();}
            catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){ShowSession("Could not open the receiver in your browser.");}
            return;
        }
        decoderDesk.SourceChanged("Receiver starting · live decode was stopped.");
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
                int rate=extra?.AudioSampleRate??uber?.AudioSampleRate??12000;
                decoderDesk.Receive(pcm,rate);
                if(rate==12000)WriteRecording(pcm);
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
            await decoderDesk.StopPlaybackAsync();
            attempt.Token.ThrowIfCancellationRequested();
            extra=ExtraDesktopReceivers.Create(ProtocolName);
            if(extra is { } preview)
            {
                preview.Audio+=Pcm;
                preview.Spectrum+=line=>{lock(sessionGate){if(id==session)display.Push(line);}};
                preview.Level+=val=>{lock(sessionGate){if(id==session&&active)face.PushLevel(val);}};
                preview.Status+=message=>Dispatcher.UIThread.Post(()=>{if(id==session&&!closingRequested)ShowSession(message);});
                preview.Disconnected+=ReceiverLost;
                preview.Profiles+=options=>Dispatcher.UIThread.Post(()=>{
                    if(id!=session||closingRequested)return;
                    profiles.IsVisible=false;
                    profiles.ItemsSource=options.Select(x=>new ProfileOption(x.Id,x.Name)).ToArray();
                    profiles.IsVisible=options.Length>0;
                });
                preview.Configuration+=(center,span,actual)=>Dispatcher.UIThread.Post(()=>{
                    if(id!=session||closingRequested)return;
                    if(double.IsFinite(center)&&double.IsFinite(span)&&span>0){profileCenter=center;profileSpan=span;}
                    if(ReceiverCapabilities.Accepts(ProtocolName,actual/1000))
                    {
                        if(Math.Abs(actual-hz)>1)decoderDesk.SourceChanged("Receiver changed frequency · start a new live decode.");
                        hz=actual;frequency.Text=Number(hz/1000);
                        if(active)ShowSession("Receiver confirmed "+DialSummary()+".");
                    }
                    SetWaterfall(clear:true);
                });
                await preview.ConnectAsync(root.AbsoluteUri,hz,Mode,Bandwidth,attempt.Token);
            }
            else if(ProtocolName=="UberSDR")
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
            if (!Connected) throw new IOException("Receiver disconnected during startup.");
#if UNDERCROFT_LINUX
            var startingVolume = volume.Value / 100;
            var player = await Task.Run(() => createAudio(startingVolume), attempt.Token);
            if (attempt.IsCancellationRequested || error is not null || !Connected)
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
            face.State=2; display.Active=true; connect.Content="Stop receiver";UpdateRecordButton();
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
        busy=true; connect.IsEnabled=false;StopScan();
        try { await StopAsync(); ShowSession(message); }
        finally { busy=false; connect.IsEnabled=!closingRequested; if(!closingRequested) SetTargetEnabled(true); RefreshTicker(); }
    }
    async Task StopAsync()
    {
        IAudioPlayer? oldAudio;
        lock (sessionGate) { session++; active=false; oldAudio=audio; audio=null; }
        FinishRecording();decoderDesk.SourceChanged("Receiver stopped · kept current work.");
        face.State=0; face.PushLevel(-120); display.Reset();
        connect.Content=ProtocolName=="WebSDR"?"Open browser":"Start receiver";UpdateRecordButton();
        var oldKiwi=kiwi; kiwi=null;
        var oldUber=uber; uber=null;
        var oldExtra=extra;extra=null;
        profiles.IsVisible=false;profiles.ItemsSource=null;
        profileCenter=profileSpan=null;SetWaterfall();
        oldAudio?.Dispose();
        try { if(oldKiwi is not null) await oldKiwi.DisposeAsync(); }
        catch(Exception ex) { status.Text=ex.Message; }
        try { if(oldUber is not null) await oldUber.DisposeAsync(); }
        catch(Exception ex) { status.Text=ex.Message; }
        try { if(oldExtra is not null) await oldExtra.DisposeAsync(); }
        catch(Exception ex) { status.Text=ex.Message; }
    }
    void LoadPreferences()
    {
        try
        {
            if(!File.Exists(configPath)) return;
            var pref=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(configPath));
            if(pref is null) return;
            string protocolName=pref.Protocol is "UberSDR" or "OpenWebRX" or "SDRconnect" or "WebSDR"?pref.Protocol:"KiwiSDR";
            bool valid=ValidRoute(pref.Address,protocolName,out var root);
            if(valid) savedRoute=(root.AbsoluteUri,protocolName);
            receivers.SelectedItem=entries.FirstOrDefault(x=>x.Protocol==savedRoute.Protocol&&
                ValidRoute(x.Address,x.Protocol,out var entry)&&entry.AbsoluteUri==savedRoute.Address);
            address.Text=savedRoute.Address;protocol.SelectedItem=savedRoute.Protocol;
            connect.Content=ProtocolName=="WebSDR"?"Open browser":"Start receiver";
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
