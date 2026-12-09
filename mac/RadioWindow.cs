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
    readonly TextBox frequency = new() { Text = "9395", FontSize = 29, FontFamily = new FontFamily("Menlo"), Foreground = Green };
    readonly TextBlock status = new() { Text = "Choose a receiver and start listening.", Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock utc = new() { Foreground = Dim };
    readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 65, Width = 145 };
    readonly Button connect = ButtonFor("Start receiver", true);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Undercroft Receiver", "mac-pilot.json");
    readonly List<ReceiverEntry> entries = Catalog.Featured.Where(x=>x.Protocol=="KiwiSDR").ToList();
    KiwiClient? kiwi;
    UberSdrClient? uber;
    AudioQueuePlayer? audio;
    bool busy, active, shuttingDown;
    string? connectionError;
    int session, zoom = 10;
    double hz = 9_395_000;
    public RadioWindow()
    {
        Title = "Undercroft Receiver · Mac Beta";
        Width = 1190; Height = 765; MinWidth = 810; MinHeight = 560;
        Background = Ink("#080D11"); Foreground = Ink("#E5EAEE");
        address.Text = entries[0].Address;
        receivers.ItemsSource = entries;
        receivers.SelectedIndex = 0;
        receivers.SelectionChanged += (_, _) =>
        {
            if (receivers.SelectedItem is ReceiverEntry rx) { protocol.SelectedIndex = rx.Protocol=="UberSDR"?1:0; address.Text = rx.Address; }
        };
        connect.Click += async (_, _) => await ToggleAsync();
        volume.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) audio?.SetVolume(volume.Value/100); };
        frequency.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Tune(); e.Handled=true; } };
        modes.SelectionChanged += (_, _) => { if (active) Tune(); };
        KeyDown += (_, e) =>
        {
            if ((e.KeyModifiers & KeyModifiers.Meta) != 0 && e.Key == Key.L) { frequency.Focus(); frequency.SelectAll(); e.Handled = true; }
        };
        Content = BuildLayout();
        LoadPreferences();
        Tune();
        timer.Tick += (_, _) =>
        {
            face.Advance();
            display.Advance();
            utc.Text = DateTimeOffset.UtcNow.ToString("HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
        };
        timer.Start();
        Closing += async (_, e) =>
        {
            if (shuttingDown) return;
            if (!busy && !active) { SavePreferences(); timer.Stop(); return; }
            e.Cancel = true;
            if (busy) { status.Text = "Let the receiver finish connecting, then close."; return; }
            shuttingDown = true;
            SavePreferences();
            timer.Stop();
            await StopAsync();
            Close();
        };
    }
    Control BuildLayout()
    {
        var layout = new Grid { RowDefinitions = new RowDefinitions("112,Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(16) };
        void Add(Control c,int row) { Grid.SetRow(c,row); layout.Children.Add(c); }
        Add(face,0);
        var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*,Auto"), ColumnSpacing=10 };
        controls.Children.Add(Panel("FREQUENCY  /  kHz", Horizontal(frequency,modes, Click("Tune",Tune))));
        var rxControls = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing=8, RowSpacing=7 };
        Grid.SetColumnSpan(receivers,2); rxControls.Children.Add(receivers);
        Grid.SetRow(address,1); rxControls.Children.Add(address);
        Grid.SetRow(protocol,1); Grid.SetColumn(protocol,1); rxControls.Children.Add(protocol);
        var rxPanel = Panel("RECEIVER  /  NETWORK",rxControls); Grid.SetColumn(rxPanel,1); controls.Children.Add(rxPanel);
        var buttons = Panel("CONNECTION",new StackPanel { Spacing=7, Children = { connect, Click("Refresh receivers", async () => await RefreshAsync()) } });
        Grid.SetColumn(buttons,2); controls.Children.Add(buttons); Add(controls,1);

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
    void Tune()
    {
        string raw=(frequency.Text??"").Trim();
        double multiplier=1000;
        if(raw.EndsWith("MHz",StringComparison.OrdinalIgnoreCase)) { multiplier=1_000_000; raw=raw[..^3].Trim(); }
        else if(raw.EndsWith("kHz",StringComparison.OrdinalIgnoreCase)) raw=raw[..^3].Trim();
        if(!double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var dial) || !double.IsFinite(dial) || dial*multiplier is <10000 or >30000000)
        { status.Text="Enter 10–30000 kHz, or use a suffix like 9.395 MHz."; return; }
        var previous = hz; hz=dial*multiplier;
        frequency.Text=(hz/1000).ToString("0.###",CultureInfo.InvariantCulture);
        frequency.Width=115;
        display.SetDial(hz,zoom,clear:previous!=hz);
        if(kiwi is not null) { kiwi.SetMode(Mode); kiwi.SetBandwidth(Bandwidth); kiwi.SetFrequency(hz); kiwi.SetWaterfallView(zoom,hz); }
        uber?.Tune(hz,Mode,Bandwidth);
        if(previous != hz) audio?.Clear();
        if (active) status.Text=FormattableString.Invariant($"Tuned to {hz/1000:0.###} kHz · {Mode}");
    }
    async Task RefreshAsync()
    {
        try
        {
            status.Text="Refreshing the public KiwiSDR directory…";
            var list=Discovery.ParseDirectory(await Discovery.Fetch(Discovery.DirectoryUrl));
            if(list.Count==0) throw new IOException("The directory returned no receivers.");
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
    async Task ToggleAsync()
    {
        if(busy) return;
        busy=true; connect.IsEnabled=false;
        try
        {
            if(active) { await StopAsync(); status.Text="Receiver stopped."; return; }
            if(!Discovery.Validate(address.Text??"",out var root)||root.Query.Length!=0||root.Fragment.Length!=0||root.AbsolutePath!="/")
            { status.Text="Enter the receiver's base address, without a path or query."; return; }
            Tune();
            var id=++session;
            connectionError=null;
            display.Reset();
            face.State=1; status.Text="Connecting…"; connect.Content="Connecting…";
            audio=new AudioQueuePlayer(); audio.SetVolume(volume.Value/100);
            var sink=audio;
            void Post(Action action)=>Dispatcher.UIThread.Post(()=> { if(id==session) action(); });
            void Pcm(byte[] pcm) { sink.Add(pcm); display.Beat(pcm); }
            void ReceiverLost(string message)=>Post(()=>{ connectionError=message; if(active&&!busy) _=LostAsync(message); });
            if(protocol.SelectedIndex==1)
            {
                uber=new UberSdrClient();
                uber.Audio+=Pcm; uber.Disconnected+=ReceiverLost;
                await uber.ConnectAsync(root.AbsoluteUri,hz,Mode,Bandwidth);
                display.AudioOnly=true;
            }
            else
            {
                kiwi=new KiwiClient(playbackEnabled:false);
                kiwi.DemodulatedAudio+=Pcm;
                kiwi.WaterfallLine+=(_,line)=> { if(Volatile.Read(ref session)==id) display.Push(line); };
                kiwi.Level+=value=> { if (Volatile.Read(ref session)==id) face.PushLevel(value); };
                kiwi.WaterfallUnavailable+=(_,_)=>Post(()=>display.AudioOnly=true);
                kiwi.Error+=(_,err)=>ReceiverLost(err);
                await kiwi.ConnectAsync(root.AbsoluteUri,hz,Mode.ToLowerInvariant(),Bandwidth);
                kiwi.SetWaterfallView(zoom,hz);
                kiwi.RequestAudio();
            }
            if(connectionError is not null) throw new IOException(connectionError);
            active=true; face.State=2; display.Active=true; connect.Content="Stop receiver";
            status.Text=$"Receiving · {root.Host}";
            SavePreferences();
        }
        catch(Exception ex)
        {
            await StopAsync();
            status.Text=$"Could not start: {ex.Message}";
        }
        finally { busy=false; connect.IsEnabled=true; }
    }
    async Task LostAsync(string message)
    {
        busy=true; connect.IsEnabled=false;
        try { await StopAsync(); status.Text=message; }
        finally { busy=false; connect.IsEnabled=true; }
    }
    async Task StopAsync()
    {
        Interlocked.Increment(ref session);
        active=false;
        face.State=0; face.PushLevel(-120); display.Reset(); connect.Content="Start receiver";
        var oldKiwi=kiwi; kiwi=null;
        var oldUber=uber; uber=null;
        audio?.Dispose(); audio=null;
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
