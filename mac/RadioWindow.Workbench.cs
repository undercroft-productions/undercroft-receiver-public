using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NAudio.Wave;

sealed partial class RadioWindow
{
    enum Workbench { Library, Cw, Image }
    static readonly IBrush DeskOff=Ink("#25313A"), DeskOn=Ink("#245037");
    const double DrawerWidth=330;
    readonly Button libraryButton=ButtonFor("Library"),cwButton=ButtonFor("CW Desk"),imagesButton=ButtonFor("Fax / SSTV");
    readonly DispatcherTimer drawerTimer=new(){Interval=TimeSpan.FromMilliseconds(15)};
    readonly TranslateTransform drawerPosition=new();
    Grid? workbenchGrid;
    Border? drawer;
    Control[] deskFaces=[];
    Workbench? activeDesk=Workbench.Library,shownDesk=Workbench.Library;
    long drawerStart;
    double drawerFrom,drawerTarget;
    readonly ListBox libraryReceivers=new(),presetList=new(),onAirList=new(),logList=new();
    readonly TextBox receiverFilter=new(){Watermark="Find receiver"},presetFilter=new(){Watermark="Search presets"},scheduleFilter=new(){Watermark="Search station or kHz"};
    readonly TextBox logNote=new(){Watermark="What did you hear?",MaxLength=240};
    readonly TextBlock onAirStatus=new(){Foreground=Dim,FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock routeSummary=new(){Foreground=Green,TextWrapping=TextWrapping.Wrap,FontSize=12};
    readonly TextBlock libraryHint=new(){Foreground=Dim,FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly Button logAction=ButtonFor("Tune to catch");
    readonly Button recordWav=ButtonFor("Record WAV"),scanPresets=ButtonFor("Scan favorites");
    readonly CheckBox animatePanels=new(){Content="Animate desk",IsChecked=true,FontSize=12};
    readonly DispatcherTimer scanClock=new(){Interval=TimeSpan.FromSeconds(2.5)};
    readonly HashSet<string> pinnedReceivers=new(StringComparer.OrdinalIgnoreCase);
    List<Preset> stars=Catalog.FillFavorites([],false);
    List<LogEntry> catches=[];
    List<Broadcast> broadcasts=[];
    Hfcc? scheduleHfcc;
    bool settingDial,scanRunning,updatingSchedule;
    int scanIndex;
    WaveFileWriter? wav;
    string? recordingFailure;
    LogEntry? recordingDetails;
    string ProfileFolder=>Path.GetDirectoryName(Path.GetFullPath(configPath))!;
    string DeskFile=>configPath+".workbench";
    string AirchecksFolder=>Path.Combine(ProfileFolder,"airchecks");

    Control BuildWorkbench()
    {
        workbenchGrid=new Grid{ColumnDefinitions=new ColumnDefinitions($"*,{DrawerWidth}"),ColumnSpacing=10,ClipToBounds=true};
        workbenchGrid.Children.Add(display);
        var library=MakeLibrary();
        deskFaces=[library,WithTitle("04  /  CW DESK",decoderDesk.CwView),WithTitle("04  /  WEATHERFAX + SSTV",decoderDesk.ImageView)];
        var shell=new Panel();
        foreach(var page in deskFaces){page.IsVisible=page==library;shell.Children.Add(page);}
        drawer=(Border)Case(shell);
        drawer.RenderTransform=drawerPosition;
        Place(workbenchGrid,drawer,0,1);
        foreach(var (which,button) in new[]{(Workbench.Library,libraryButton),(Workbench.Cw,cwButton),(Workbench.Image,imagesButton)})
        {
            AutomationProperties.SetName(button,button.Content?.ToString()??"Desk");
            button.Click+=(_,_)=>SetDesk(activeDesk==which?null:which);
        }
        SetDeskAppearance();
        drawerTimer.Tick+=(_,_)=>AdvanceDrawer();
        animatePanels.IsCheckedChanged+=(_,_)=>SaveWorkbench();
        recordWav.Click+=(_,_)=>ToggleRecording();
        scanPresets.Click+=(_,_)=>ToggleScan();
        scanClock.Tick+=(_,_)=>AdvanceScan();
        Closed+=(_,_)=>{drawerTimer.Stop();scanClock.Stop();};
        UpdateRecordButton();
        return workbenchGrid;
    }
    Control WithTitle(string title,Control body)
    {
        var panel=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),RowSpacing=7};
        panel.Children.Add(Legend(title));
        Place(panel,body,1);
        return panel;
    }
    void SetDesk(Workbench? next)
    {
        if(drawer is null||workbenchGrid is null||activeDesk==next)return;
        var previous=shownDesk;
        activeDesk=next;
        SetDeskAppearance();
        if(next is { } requested)
        {
            if(!drawer.IsVisible){drawerPosition.X=DrawerWidth+12;drawer.IsVisible=true;}
            workbenchGrid.ColumnDefinitions[1].Width=new GridLength(DrawerWidth);
            workbenchGrid.ColumnSpacing=10;
            if(previous!=next&&previous is not null)drawerPosition.X=Math.Max(drawerPosition.X,DrawerWidth);
            foreach(var (control,index) in deskFaces.Select((c,i)=>(c,i)))control.IsVisible=index==(int)requested;
            shownDesk=requested;
        }
        drawerFrom=drawerPosition.X;
        drawerTarget=next is null?DrawerWidth+12:0;
        drawerStart=Environment.TickCount64;
        if(animatePanels.IsChecked!=true||Math.Abs(drawerFrom-drawerTarget)<1){FinishDrawer();return;}
        drawerTimer.Start();
    }
    void SetDeskAppearance()
    {
        foreach(var (which,button) in new[]{(Workbench.Library,libraryButton),(Workbench.Cw,cwButton),(Workbench.Image,imagesButton)})
        {
            bool open=activeDesk==which;
            button.Background=open?DeskOn:DeskOff;
            button.Foreground=open?Green:Foreground;
            string action=open?"Hide this desk and widen the waterfall":"Show "+button.Content;
            ToolTip.SetTip(button,action);AutomationProperties.SetHelpText(button,action);
        }
    }
    void AdvanceDrawer()
    {
        var t=Math.Clamp((Environment.TickCount64-drawerStart)/170d,0,1);
        if(t>=1){FinishDrawer();return;}
        double ease=t*t*(3-2*t);
        drawerPosition.X=drawerFrom+(drawerTarget-drawerFrom)*ease;
    }
    internal void CompleteWorkbenchTransitionForTest()=>FinishDrawer();
    void FinishDrawer()
    {
        drawerTimer.Stop();
        drawerPosition.X=drawerTarget;
        if(activeDesk is not null||drawer is null||workbenchGrid is null)return;
        drawer.IsVisible=false;
        workbenchGrid.ColumnDefinitions[1].Width=new GridLength(0);
        workbenchGrid.ColumnSpacing=0;
        shownDesk=null;
    }
    void AdvanceWorkbench()
    {
        if(recordingFailure is { } failure){FinishRecording();ShowSession(failure);}
    }

    Control MakeLibrary()
    {
        var tabs=new TabControl();
        AutomationProperties.SetName(tabs,"Station Library");
        tabs.ItemsSource=new[]{
            Tab("Presets",MakePresets()),Tab("Receivers",MakeReceivers()),Tab("On Air",MakeSchedule()),Tab("Logbook",MakeLogbook())
        };
        tabs.SelectedIndex=0;
        return WithTitle("03  /  STATION LIBRARY",tabs);
    }
    static TabItem Tab(string label,Control content)
    {
        var tab=new TabItem{Header=new TextBlock{Text=label,FontSize=12},Content=content,
            FontSize=12,MinHeight=28,MinWidth=0,Padding=new Thickness(6,3)};
        AutomationProperties.SetName(tab,label);
        return tab;
    }
    static Grid DeskPage(params Control[] children)
    {
        var grid=new Grid{RowSpacing=5};
        for(int i=0;i<children.Length;i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(children[i] is ListBox?GridLength.Star:GridLength.Auto));
            Place(grid,children[i],i);
        }
        return grid;
    }
    static ListBoxItem DeskRow(string title,string metadata,object value)
    {
        var row=new ListBoxItem{Tag=value,Content=new StackPanel{Spacing=2,Children={
            new TextBlock{Text=title,TextTrimming=TextTrimming.CharacterEllipsis},
            new TextBlock{Text=metadata,Foreground=Green,FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis}
        }}};
        AutomationProperties.SetName(row,title+", "+metadata);
        ToolTip.SetTip(row,title+"\n"+metadata);
        return row;
    }
    static T? Selected<T>(ListBox list) where T:class=>(list.SelectedItem as ListBoxItem)?.Tag as T;
    static bool Matches(string? prompt,params string[] values)
    {
        var needle=prompt?.Trim()??"";
        return needle.Length==0||values.Any(s=>s.Contains(needle,StringComparison.OrdinalIgnoreCase));
    }
    static void ActivateByKey(ListBox list,Action action)
    {
        list.DoubleTapped+=(_,_)=>action();
        list.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){action();e.Handled=true;}};
    }

    Control MakePresets()
    {
        var banks=new ComboBox{ItemsSource=new[]{Catalog.All,Catalog.FavoriteBank}.Concat(Catalog.Memories.Select(m=>m.Bank).Distinct().Where(x=>x!=Catalog.FavoriteBank)).ToArray(),
            SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(banks,"Preset bank");
        AutomationProperties.SetName(presetList,"Station frequency presets; not a live schedule");
        var recall=Click("Tune",()=>TunePreset());
        AutomationProperties.SetName(recall,"Tune selected preset");
        ToolTip.SetTip(recall,"Tune the preset frequency; schedule and reception are not verified.");
        var star=ButtonFor("Add favorite");
        void Rebuild()
        {
            string bank=banks.SelectedItem as string??Catalog.All;
            var current=Selected<Memory>(presetList);
            IEnumerable<Memory> rows=bank==Catalog.FavoriteBank?stars.Select(p=>new Memory(Catalog.FavoriteBank,p.Name,p.Khz,p.Mode,"Saved favorite")):
                Catalog.Memories.Where(m=>bank==Catalog.All||m.Bank==bank);
            var rendered=rows.Where(m=>Matches(presetFilter.Text,m.Name,m.Bank,Number(m.Khz))).Select(m=>DeskRow(m.Name,
                Number(m.Khz)+" kHz · "+m.Mode+(m.Bank==Catalog.FavoriteBank?" · favorite":" · "+m.Bank),m)).ToArray();
            presetList.ItemsSource=rendered;
            if(current is not null)presetList.SelectedItem=rendered.FirstOrDefault(x=>Equals(x.Tag,current));
            Update();
        }
        void Update()
        {
            var selected=Selected<Memory>(presetList);
            recall.IsEnabled=selected is not null;
            star.Content=selected is not null&&stars.Any(x=>x.Khz==selected.Khz&&x.Mode==selected.Mode)?"Remove favorite":"Add favorite";
        }
        void TunePreset(){if(Selected<Memory>(presetList) is { } p){StopScan();SetDial(p.Khz,p.Mode);}}
        banks.SelectionChanged+=(_,_)=>Rebuild();presetFilter.TextChanged+=(_,_)=>Rebuild();presetList.SelectionChanged+=(_,_)=>Update();
        star.Click+=(_,_)=>{
            var p=Selected<Memory>(presetList)??new Memory(Catalog.FavoriteBank,"Manual · "+DialSummary(),hz/1000,Mode,"");
            if(stars.RemoveAll(x=>x.Khz==p.Khz&&x.Mode==p.Mode)==0&&stars.Count<256)stars.Add(new(p.Name,p.Khz,p.Mode));
            SaveWorkbench();Rebuild();
        };
        ActivateByKey(presetList,TunePreset);Rebuild();
        var filters=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=6};
        filters.Children.Add(presetFilter);Place(filters,banks,0,1);
        return DeskPage(filters,presetList,Horizontal(recall,star,scanPresets));
    }
    Control MakeReceivers()
    {
        AutomationProperties.SetName(libraryReceivers,"Available and saved receivers");
        var listen=Click("Listen",async()=>{if(Selected<ReceiverEntry>(libraryReceivers) is { } r)await ListenAt(r,null);});
        var pin=Click("★ Favorite",()=>{
            if(Selected<ReceiverEntry>(libraryReceivers) is not { } r)return;
            var key=RouteKey(r.Address);
            if(!pinnedReceivers.Remove(key)&&pinnedReceivers.Count<256)pinnedReceivers.Add(key);
            SaveWorkbench();RefreshLibraryReceivers();
        });
        libraryReceivers.SelectionChanged+=(_,_)=>listen.IsEnabled=pin.IsEnabled=libraryReceivers.SelectedItem is not null;
        listen.IsEnabled=pin.IsEnabled=false;
        receiverFilter.TextChanged+=(_,_)=>RefreshLibraryReceivers();
        ActivateByKey(libraryReceivers,()=>listen.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));
        RefreshLibraryReceivers();
        return DeskPage(receiverFilter,libraryReceivers,libraryHint,Horizontal(listen,pin,Click("Refresh",async()=>await RefreshAsync())));
    }
    void RefreshLibraryReceivers()
    {
        var selection=Selected<ReceiverEntry>(libraryReceivers);
        var rows=entries.Where(r=>Matches(receiverFilter.Text,r.Name,r.Place,r.Protocol,r.Address))
            .OrderByDescending(r=>pinnedReceivers.Contains(RouteKey(r.Address)))
            .Select(r=>DeskRow((pinnedReceivers.Contains(RouteKey(r.Address))?"★ ":"")+r.Name,r.Protocol+" · "+r.Place,r)).ToArray();
        libraryReceivers.ItemsSource=rows;
        if(selection is not null)libraryReceivers.SelectedItem=rows.FirstOrDefault(x=>Equals(x.Tag,selection));
        libraryHint.Text=$"{rows.Length} receivers · favorites first";
    }

    Control MakeSchedule()
    {
        var update=ButtonFor("Update");
        var import=ButtonFor("Import");
        var nowOnly=new CheckBox{Content="Scheduled now",IsChecked=true,FontSize=12};
        var listen=ButtonFor("Listen here");
        var change=ButtonFor("Switch receiver");
        AutomationProperties.SetName(onAirList,"Published shortwave schedule; reception not verified");
        ReceiverEntry? suggested=null,failed=null;
        Broadcast? failedListing=null;
        void UpdateSelection()
        {
            var entry=Selected<Broadcast>(onAirList);
            var here=ActiveTarget();
            var ranking=entry is null?null:ReceiverSuggestions.For(entry,entries,pinnedReceivers,scheduleHfcc);
            suggested=new[]{ranking?.Receiver,ranking?.Alternate}.FirstOrDefault(x=>x is not null&&!SameRoute(here,x)&&
                (!Equals(entry,failedListing)||!SameRoute(failed,x)));
            change.Content=Equals(entry,failedListing)?"Try alternative":"Switch receiver";
            listen.IsEnabled=entry is not null&&here is not null;
            change.IsEnabled=suggested is not null;
            routeSummary.Text=entry is null?"Pick a listing to see its receiver options.":string.Join("\n",new[]{
                here is null?"Choose a receiver.":"Listen here: "+here.Name,
                suggested is null?"":(Equals(entry,failedListing)?"Alternative: ":"Switch to: ")+suggested.Name}.Where(x=>x.Length>0));
        }
        void Rebuild()
        {
            var time=DateTimeOffset.UtcNow;
            var rows=broadcasts.Where(b=>(nowOnly.IsChecked!=true||b.IsOn(time))&&Matches(scheduleFilter.Text,b.Name,b.Target,Number(b.Khz)))
                .Take(700).Select(b=>DeskRow(b.Name,$"{Number(b.Khz)} kHz · {ReceiverSuggestions.Mode(b)} · {b.Hours} UTC",b)).ToArray();
            onAirList.ItemsSource=rows;UpdateSelection();
            onAirStatus.Text=broadcasts.Count==0?"Update to load the public EiBi schedule.":$"{rows.Length} listings · signal unchecked";
        }
        async Task Listen(bool replace)
        {
            if(Selected<Broadcast>(onAirList) is not { } entry)return;
            var target=replace?suggested:ActiveTarget();
            if(target is null)return;
            await ListenAt(target,new QuickDial(entry.Khz,ReceiverSuggestions.Mode(entry)));
            if(!active&&notice.Contains("busy",StringComparison.OrdinalIgnoreCase))
            {failed=target;failedListing=entry;UpdateSelection();}
        }
        scheduleFilter.TextChanged+=(_,_)=>Rebuild();
        nowOnly.IsCheckedChanged+=(_,_)=>Rebuild();
        onAirList.SelectionChanged+=(_,_)=>UpdateSelection();
        onAirList.GotFocus+=(_,_)=>UpdateSelection();
        listen.Click+=async(_,_)=>await Listen(false);
        change.Click+=async(_,_)=>await Listen(true);
        ActivateByKey(onAirList,()=>listen.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));
        update.Click+=async(_,_)=>{
            if(updatingSchedule)return;
            updatingSchedule=true;update.IsEnabled=false;
            try
            {
                var season=Discovery.Season(DateTime.UtcNow);
                onAirStatus.Text="Updating published schedules…";
                var raw=await Discovery.Fetch($"http://www.eibispace.de/dx/sked-{season}.csv",latin1:true);
                var fresh=Discovery.ParseSchedule(raw);
                if(fresh.Count==0)throw new IOException("No usable listings were published.");
                broadcasts=fresh;Rebuild();
                try{scheduleHfcc=Hfcc.Read(await Hfcc.Fetch(season),season);UpdateSelection();}
                catch(Exception ex) when(ex is HttpRequestException or IOException or FormatException or OperationCanceledException){}
            }
            catch(Exception ex) when(ex is HttpRequestException or IOException or FormatException or OperationCanceledException)
            {onAirStatus.Text=broadcasts.Count>0?"Schedule update failed · showing previous listings.":"Schedule unavailable · try again later.";}
            finally{updatingSchedule=false;update.IsEnabled=true;}
        };
        import.Click+=async(_,_)=>{
            try
            {
                var items=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Import an EiBi schedule",
                    AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("EiBi CSV"){Patterns=["*.csv","*.txt"]}]});
                if(items.Count!=1)return;
                await using var source=await items[0].OpenReadAsync();
                using var buffer=new MemoryStream();
                byte[] bytes=new byte[16384];int read;
                while((read=await source.ReadAsync(bytes.AsMemory()))>0)
                {
                    if(buffer.Length+read>3_000_000)throw new IOException("Schedule file is too large.");
                    buffer.Write(bytes,0,read);
                }
                string contents=Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('﻿');
                if(contents.Contains('�'))contents=Encoding.Latin1.GetString(buffer.ToArray());
                var fresh=Discovery.ParseSchedule(contents);
                if(fresh.Count==0)throw new IOException("No usable EiBi schedule rows.");
                broadcasts=fresh;Rebuild();onAirStatus.Text+=" · imported";
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException){onAirStatus.Text="Could not import this schedule.";}
        };
        Rebuild();
        var lookup=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto"),ColumnSpacing=5};
        lookup.Children.Add(scheduleFilter);Place(lookup,update,0,1);Place(lookup,import,0,2);
        var filters=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*"),ColumnSpacing=5};
        filters.Children.Add(nowOnly);Place(filters,onAirStatus,0,1);
        onAirList.MinHeight=55;onAirList.MaxHeight=270;
        return new ScrollViewer{
            Content=DeskPage(lookup,filters,onAirList,routeSummary,Horizontal(listen,change)),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
        };
    }
    Control MakeLogbook()
    {
        var log=Click("Log catch",()=>{
            AddCatch(new(DateTimeOffset.UtcNow,hz/1000,Mode,ActiveTarget()?.Name??ProtocolName,logNote.Text?.Trim()??""));
            logNote.Text="";ShowSession("Catch saved to Logbook.");
        });
        logList.SelectionChanged+=(_,_)=>UpdateLogAction();
        logAction.Click+=(_,_)=>OpenCatch();
        ActivateByKey(logList,OpenCatch);
        RefreshCatches();
        return DeskPage(logNote,logList,Horizontal(log,logAction,animatePanels));
    }
    void UpdateLogAction()
    {
        var item=Selected<LogEntry>(logList);
        logAction.Content=item?.Wav is null?"Tune to catch":"Play WAV";
        logAction.IsEnabled=item is not null;
    }
    void OpenCatch()
    {
        if(Selected<LogEntry>(logList) is not { } item)return;
        if(item.Wav is null){SetDial(item.Khz,item.Mode);return;}
        if(Path.GetFileName(item.Wav)!=item.Wav||Path.GetExtension(item.Wav)!=".wav")return;
        var path=Path.Combine(AirchecksFolder,item.Wav);
        if(!File.Exists(path)){ShowSession("The saved Aircheck is not available.");return;}
        try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
        catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {ShowSession("Could not open the recording in the system audio player.");}
    }
    void RefreshCatches()
    {
        logList.ItemsSource=catches.Select(x=>DeskRow(x.Note.Length==0?"Reception report":x.Note,
            $"{x.Utc:MM-dd HH:mm}Z · {Number(x.Khz)} kHz {x.Mode}"+(x.Wav is null?"":" · WAV"),x)).ToArray();
        UpdateLogAction();
    }
    void AddCatch(LogEntry entry)
    {
        catches.Insert(0,entry);
        if(catches.Count>1000)catches.RemoveAt(catches.Count-1);
        SaveWorkbench();RefreshCatches();
    }

    static string Number(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    string DialSummary()=>Number(hz/1000)+" kHz · "+Mode;
    void SetDial(double khz,string newMode)
    {
        if(busy)return;
        settingDial=true;
        try
        {
            frequency.Text=Number(khz);
            modes.SelectedItem=newMode;
            if(modes.SelectedIndex<0)modes.SelectedIndex=0;
            Tune();
        }
        finally{settingDial=false;}
    }
    void ToggleScan()
    {
        if(scanRunning){StopScan();return;}
        if(!active||stars.Count==0||wav is not null){ShowSession("Start a receiver and stop any recording before scanning favorites.");return;}
        scanRunning=true;scanIndex=0;scanPresets.Content="Stop scan";scanClock.Start();AdvanceScan();
    }
    void AdvanceScan()
    {
        if(!active||busy||stars.Count==0){StopScan();return;}
        var item=stars[scanIndex++%stars.Count];SetDial(item.Khz,item.Mode);
    }
    void StopScan(){scanRunning=false;scanClock.Stop();scanPresets.Content="Scan favorites";}
    static string RouteKey(string route)=>route.TrimEnd('/');
    static bool SameRoute(ReceiverEntry? a,ReceiverEntry b)=>a is not null&&
        a.Protocol==b.Protocol&&RouteKey(a.Address).Equals(RouteKey(b.Address),StringComparison.OrdinalIgnoreCase);
    ReceiverEntry? SelectedTarget()
    {
        if(!ValidRoute(address.Text,ProtocolName,out var uri))return null;
        if(receivers.SelectedItem is ReceiverEntry selected&&selected.Protocol==ProtocolName&&
           ValidRoute(selected.Address,selected.Protocol,out var known)&&known==uri)return selected;
        return new ReceiverEntry(uri.Authority,uri.AbsoluteUri,ProtocolName,"Manual receiver");
    }
    ReceiverEntry? ActiveTarget()
    {
        if(!active||attemptedRoute is not { } current)return SelectedTarget();
        var usable=entries.FirstOrDefault(r=>r.Protocol==current.Protocol&&ValidRoute(r.Address,r.Protocol,out var address)&&address==current.Address);
        return usable??new ReceiverEntry(current.Address.Authority,current.Address.AbsoluteUri,current.Protocol,"Manual receiver");
    }
    async Task ListenAt(ReceiverEntry target,QuickDial? tune)
    {
        if(busy||closingRequested)return;
        StopScan();
        if(active&&SameRoute(ActiveTarget(),target))
        {
            if(tune is not null)SetDial(tune.Khz,tune.Mode);
            return;
        }
        if(wav is not null){ShowSession("Stop recording before switching receiver.");return;}
        if(active)await StopWithStatusAsync("Switching receiver…");
        if(closingRequested)return;
        receivers.SelectedItem=entries.FirstOrDefault(r=>SameRoute(r,target));
        protocol.SelectedItem=target.Protocol;
        address.Text=target.Address;
        if(tune is not null)SetDial(tune.Khz,tune.Mode);
        transition=StartAsync();
        await transition;
    }
    void ToggleRecording()
    {
        if(wav is not null){FinishRecording();return;}
        if(!active||busy)return;
        StopScan();
        try
        {
            Directory.CreateDirectory(AirchecksFolder);
            var name="undercroft-"+DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff'Z'",CultureInfo.InvariantCulture)+".wav";
            var writer=new WaveFileWriter(Path.Combine(AirchecksFolder,name),new WaveFormat(12000,16,1));
            lock(sessionGate){recordingDetails=new(DateTimeOffset.UtcNow,hz/1000,Mode,ActiveTarget()?.Name??ProtocolName,logNote.Text?.Trim()??"",name);wav=writer;}
            UpdateRecordButton();ShowSession("Recording WAV · "+name);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){ShowSession("Could not start the WAV recording.");}
    }
    void WriteRecording(byte[] sample)
    {
        if(wav is null||recordingFailure is not null)return;
        // Prevent runaway RIFF recordings and keep room to finalize the header.
        if(wav.Length+sample.Length>512L*1024*1024){recordingFailure="Recording stopped at the 512 MiB limit.";return;}
        try{wav.Write(sample,0,sample.Length);}
        catch(IOException){recordingFailure="The WAV recording stopped because writing failed.";}
    }
    void FinishRecording()
    {
        WaveFileWriter? writer; LogEntry? metadata;
        lock(sessionGate){writer=wav;wav=null;metadata=recordingDetails;recordingDetails=null;recordingFailure=null;}
        if(writer is not null)
        {
            try{writer.Dispose();if(metadata is not null){AddCatch(metadata);ShowSession("Aircheck saved to Logbook.");}}
            catch(IOException){ShowSession("Could not finalize the WAV recording.");}
        }
        UpdateRecordButton();
    }
    void UpdateRecordButton()
    {
        recordWav.IsEnabled=active||wav is not null;
        recordWav.Content=wav is null?"Record WAV":"Stop recording";
    }
    sealed record WorkbenchPrefs(List<Preset>? Favorites,List<string>? Pinned,List<LogEntry>? Catches,bool Animate=true);
    void LoadWorkbench()
    {
        try
        {
            if(!File.Exists(DeskFile)||new FileInfo(DeskFile).Length>1_000_000)return;
            var prefs=JsonSerializer.Deserialize<WorkbenchPrefs>(File.ReadAllText(DeskFile));
            if(prefs is null)return;
            stars=prefs.Favorites?.Where(x=>x is not null&&x.Name is not null&&x.Mode is not null&&x.Khz is >=1 and <=6_000_000).Take(256).ToList()??stars;
            if(prefs.Pinned is not null)pinnedReceivers.UnionWith(prefs.Pinned.Where(s=>s is not null&&s.Length<1024).Take(256));
            catches=prefs.Catches?.Where(x=>x is not null&&x.Note is not null&&x.Mode is not null&&x.Khz is >=1 and <=6_000_000).Take(1000).ToList()??[];
            animatePanels.IsChecked=prefs.Animate;
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){}
    }
    void SaveWorkbench()
    {
        try
        {
            Directory.CreateDirectory(ProfileFolder);
            File.WriteAllText(DeskFile+".tmp",JsonSerializer.Serialize(new WorkbenchPrefs(stars,pinnedReceivers.ToList(),catches,animatePanels.IsChecked==true)));
            File.Move(DeskFile+".tmp",DeskFile,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){ShowSession("Could not save the Station Library.");}
    }
}
