using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Logging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

internal sealed class ReceiverApp : Application
{
	[STAThread]
	public static void Main(string[] args)
	{
		AppBuilder.Configure<ReceiverApp>().UsePlatformDetect().LogToTrace(LogEventLevel.Warning)
			.StartWithClassicDesktopLifetime(args);
	}

	public override void Initialize()
	{
		base.RequestedThemeVariant = ThemeVariant.Dark;
		base.Styles.Add(new FluentTheme());
		LinuxChromeTheme.Apply(this);
	}

	public override void OnFrameworkInitializationCompleted()
	{
		if (base.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime classicDesktopStyleApplicationLifetime)
		{
			classicDesktopStyleApplicationLifetime.MainWindow = new RadioWindow();
		}
		base.OnFrameworkInitializationCompleted();
	}
}
