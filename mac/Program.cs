using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

sealed class ReceiverApp : Application
{
    [STAThread] public static void Main(string[] args) => AppBuilder.Configure<ReceiverApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    public override void Initialize() { RequestedThemeVariant = ThemeVariant.Dark; Styles.Add(new FluentTheme()); }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new RadioWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
