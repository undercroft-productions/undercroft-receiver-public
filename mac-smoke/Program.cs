using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

static class MacUiSmoke
{
    public static void Main()
    {
        AppBuilder.Configure<MacApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
        var window=new RadioWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var nodes=window.GetVisualDescendants().OfType<Control>().ToArray();
        var face=nodes.OfType<DialFace>().Single();
        var scope=nodes.OfType<TuningDisplay>().Single();
        if(face.Bounds.Width<750 || scope.Bounds.Height<100) throw new Exception("Faceplate or waterfall layout collapsed.");
        var dial=nodes.OfType<TextBox>().Single(t=>t.FontSize==29);
        var tune=nodes.OfType<Button>().Single(t=>Equals(t.Content,"Tune"));
        dial.Text="9.395 MHz";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(dial.Text!="9395") throw new Exception("MHz input failed.");
        dial.Text="NaN";
        tune.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if(!nodes.OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Enter 10–30000 kHz")==true)) throw new Exception("Invalid dial input accepted.");
        face.State=2; face.PushLevel(-55);face.Advance();
        scope.Active=true; scope.Push(Enumerable.Range(0,1024).Select(i=>(byte)(i%256)).ToArray());scope.Advance();
        using var frame=window.CaptureRenderedFrame() ?? throw new Exception("Faceplate did not render.");
        Console.WriteLine("PASS: headless faceplate, station controls, input validation and sample waterfall frame.");
        Environment.Exit(0); // Do not persist smoke-test preferences.
    }
}
