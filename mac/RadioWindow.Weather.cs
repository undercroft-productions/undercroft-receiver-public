using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

sealed partial class RadioWindow
{
    sealed record DesktopWeatherPreferences(bool Enabled=false, bool Fahrenheit=true, WeatherPlace? Place=null);
    DesktopWeatherPreferences weatherPreferences=new();
    readonly TextBlock weatherText=new(){FontSize=11, Foreground=Dim, VerticalAlignment=VerticalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis, MaxWidth=135};
    readonly DispatcherTimer weatherTimer=new(){Interval=TimeSpan.FromMinutes(15)};
    CancellationTokenSource? weatherRequest;
    string WeatherFile=>configPath+".weather";

    Control BuildWeather()
    {
        try
        {
            if(new FileInfo(WeatherFile) is {Exists:true,Length: >0 and <=8192})
                weatherPreferences=JsonSerializer.Deserialize<DesktopWeatherPreferences>(File.ReadAllText(WeatherFile))??new();
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {}
        if(weatherPreferences.Place is not { Latitude:>=-90 and <=90, Longitude:>=-180 and <=180, Label.Length:>0 and <=200 })
            weatherPreferences=new(false,weatherPreferences.Fahrenheit);
        AutomationProperties.SetName(weatherText,"Local weather");
        var settings=Click("Weather",ShowWeatherSettingsAsync);
        AutomationProperties.SetName(settings,"Local weather settings");
        ToolTip.SetTip(settings,"Optional weather by city or ZIP code. Off until enabled.");
        weatherTimer.Tick+=(_,_)=>_ = RefreshWeatherAsync();
        Opened+=(_,_)=>ConfigureWeatherRefresh();
        Closed+=(_,_)=>{weatherTimer.Stop();weatherRequest?.Cancel();};
        weatherText.IsVisible=weatherPreferences.Enabled;
        return Horizontal(settings,weatherText);
    }

    void ConfigureWeatherRefresh()
    {
        weatherTimer.Stop();
        weatherRequest?.Cancel();
        weatherRequest=null;
        weatherText.IsVisible=weatherPreferences.Enabled && weatherPreferences.Place is not null;
        if(!weatherText.IsVisible){weatherText.Text="";return;}
        weatherText.Text="Updating weather…";
        _=RefreshWeatherAsync();
        weatherTimer.Start();
    }

    async Task RefreshWeatherAsync()
    {
        if(weatherRequest is not null||!weatherPreferences.Enabled||weatherPreferences.Place is not { } place)return;
        using var request=new CancellationTokenSource();
        weatherRequest=request;
        try
        {
            var reading=await LocalWeather.ReadAsync(place,request.Token);
            if(!ReferenceEquals(weatherRequest,request)||request.IsCancellationRequested)return;
            bool f=weatherPreferences.Fahrenheit;
            string caption=reading.TemperatureText(f)+" · "+reading.Conditions;
            weatherText.Text=caption;
            ToolTip.SetTip(weatherText,string.Join("\n",new[]{place.Label,caption,reading.FeelsLikeText(f),reading.WindText(f),LocalWeather.ForecastCredit}.Where(s=>s is not null)));
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception e) when(e is HttpRequestException or IOException or InvalidDataException or JsonException or TimeoutException or ArgumentException)
        {
            if(ReferenceEquals(weatherRequest,request)&&!request.IsCancellationRequested)
            {
                weatherText.Text="Weather unavailable";
                ToolTip.SetTip(weatherText,"Could not retrieve current conditions for "+place.Label+".");
            }
        }
        finally {if(ReferenceEquals(weatherRequest,request))weatherRequest=null;}
    }

    async Task ShowWeatherSettingsAsync()
    {
        using var lookup=new CancellationTokenSource();
        var results=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,IsVisible=false};
        var query=new TextBox{Watermark="Enter a US ZIP code or city",MaxLength=100};
        var enabled=new CheckBox{Content="Show local weather",IsChecked=weatherPreferences.Enabled};
        var fahrenheit=new CheckBox{Content="Use Fahrenheit",IsChecked=weatherPreferences.Fahrenheit};
        var location=weatherPreferences.Place;
        var hint=new TextBlock{Text=location?.Label??"No location selected.",Foreground=Dim,TextWrapping=TextWrapping.Wrap};
        var attribution=new TextBlock{Text="Forecast: Open-Meteo · US ZIP lookup: Zippopotam.us",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Dim};
        var privacy=new TextBlock{Text="Only the ZIP or city you type is used to look up a place. Forecast requests use rounded coordinates. No device location is requested.",FontSize=11,Foreground=Dim,TextWrapping=TextWrapping.Wrap};
        AutomationProperties.SetName(query,"US ZIP code or city");
        AutomationProperties.SetName(results,"Matching places");
        AutomationProperties.SetLiveSetting(hint,AutomationLiveSetting.Polite);
        var apply=ButtonFor("Apply",true);
        var find=ButtonFor("Find place");
        void AllowApply()=>apply.IsEnabled=enabled.IsChecked!=true||location is not null;
        enabled.IsCheckedChanged+=(_,_)=>AllowApply();
        results.SelectionChanged+=(_,_)=>{
            if(results.SelectedItem is WeatherPlace place){location=place; enabled.IsChecked=true;hint.Text=place.Label;AllowApply();}
        };
        var dialog=new Window{Title="Local weather",Width=475,SizeToContent=SizeToContent.Height,CanResize=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink("#131C22"),Foreground=Ink("#E5EAEE")};
        bool disposed=false;
        dialog.Closed+=(_,_)=>{disposed=true;lookup.Cancel();};
        async Task FindAsync()
        {
            if(!find.IsEnabled||string.IsNullOrWhiteSpace(query.Text))return;
            find.IsEnabled=false;hint.Text="Looking up that place…";
            try
            {
                var matches=await LocalWeather.ResolveAsync(query.Text,lookup.Token);
                if(disposed)return;
                results.ItemsSource=matches;
                results.IsVisible=matches.Count>0;
                results.SelectedIndex=matches.Count==1?0:-1;
                hint.Text=matches.Count switch{0=>"No matching places.",1=>matches[0].Label,_=>"Select the matching place."};
            }
            catch(OperationCanceledException) when(lookup.IsCancellationRequested){}
            catch(ArgumentException e){if(!disposed)hint.Text=e.Message;}
            catch(Exception e) when(e is HttpRequestException or IOException or InvalidDataException or JsonException or TimeoutException)
            {if(!disposed)hint.Text="Location lookup was unavailable. Try again.";}
            finally {if(!disposed)find.IsEnabled=true;}
        }
        find.Click+=async(_,_)=>await FindAsync();
        query.KeyDown+=async(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;await FindAsync();}};
        apply.Click+=(_,_)=>{
            var candidate=new DesktopWeatherPreferences(enabled.IsChecked==true,fahrenheit.IsChecked==true,location);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(WeatherFile))!);
                File.WriteAllText(WeatherFile+".tmp",JsonSerializer.Serialize(candidate));
                File.Move(WeatherFile+".tmp",WeatherFile,true);
                weatherPreferences=candidate;
                ConfigureWeatherRefresh();
                dialog.Close();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){hint.Text="Weather settings could not be saved.";}
        };
        var clear=ButtonFor("Clear location");
        clear.Click+=(_,_)=>{results.ItemsSource=null;results.IsVisible=false;location=null;enabled.IsChecked=false;hint.Text="No location selected.";AllowApply();};
        var close=ButtonFor("Cancel");
        close.Click+=(_,_)=>dialog.Close();
        var search=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=7};
        search.Children.Add(query);Place(search,find,0,1);
        dialog.Content=new StackPanel{Margin=new Thickness(16),Spacing=9,Children={enabled,search,results,hint,fahrenheit,privacy,attribution,Horizontal(clear,close,apply)}};
        AllowApply();
        await dialog.ShowDialog(this);
    }
}
