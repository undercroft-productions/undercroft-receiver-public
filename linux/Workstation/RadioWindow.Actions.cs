using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

partial class RadioWindow
{
    private Control BuildActionBar(Button focus, Button freeze)
    {
        var setups = Click("Setups", (Func<Task>)ShowListeningSetupsAsync);
        var zoomOut = Click("−", () => Zoom(-1));
        var zoomIn = Click("+", () => Zoom(1));
        ToolTip.SetTip(zoomOut, "Zoom out");
        ToolTip.SetTip(zoomIn, "Zoom in");
        AutomationProperties.SetName(zoomOut, "Zoom out");
        AutomationProperties.SetName(zoomIn, "Zoom in");
        zoomOut.Width = zoomIn.Width = 33;
        volume.Width = 106;
        volume.VerticalAlignment = VerticalAlignment.Center;
        mute.Width = 65;
        recordWav.Width = 110;
        focus.Width = 113;
        freeze.Width = 112;
        focus.Background = DeskOff;

        var audio = Group("AUDIO", volume, mute, recordWav);
        var desks = Group("DESKS", libraryButton, cwButton, imagesButton, setups);
        var visual = Group("VIEW", zoomOut, zoomIn, focus, freeze);
        var bar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 16, RowSpacing = 7,
            Children = { audio, desks, visual }
        };
        int last = -1;
        void Arrange(double width)
        {
            if (width <= 0) return;
            // Reflow complete groups, never individual buttons. This also keeps tab stops predictable.
            int mode = width >= 1010 ? 2 : width >= 675 ? 1 : 0;
            if (mode == last) return;
            last = mode;
            bar.RowDefinitions = new RowDefinitions(mode == 0 ? "Auto,Auto,Auto" : "Auto,Auto");
            Grid.SetRow(audio,0); Grid.SetColumn(audio,0);
            Grid.SetRow(desks,mode==2?0:1); Grid.SetColumn(desks,mode==2?1:0);
            Grid.SetColumnSpan(desks,mode==2?1:3);
            desks.HorizontalAlignment = mode==2 ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            Grid.SetRow(visual,mode==0?2:0); Grid.SetColumn(visual,mode==0?0:2);
            Grid.SetColumnSpan(visual,mode==0?3:1);
            visual.HorizontalAlignment = mode==0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            int order = 0;
            foreach(var block in mode==1 ? new[]{audio,visual,desks} : new[]{audio,desks,visual})
                foreach(var control in ((StackPanel)((StackPanel)block.Child!).Children[1]).Children)
                    if(control is Avalonia.Input.InputElement input)input.TabIndex=order++;
        }
        Arrange(1190);
        bar.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        return bar;

        static Border Group(string name, params Control[] controls)
        {
            var row = new StackPanel { Orientation=Orientation.Horizontal, Spacing=5, MinHeight=46 };
            foreach(var control in controls)
            {
                if(control is Button button)
                {
                    button.Height=30;
                    button.VerticalAlignment=VerticalAlignment.Center;
                    button.Padding=new Thickness(8,3);
                    button.HorizontalContentAlignment=HorizontalAlignment.Center;
                    button.VerticalContentAlignment=VerticalAlignment.Center;
                }
                row.Children.Add(control);
            }
            var caption = new TextBlock { Text=name, FontSize=10, Foreground=Dim, FontWeight=Avalonia.Media.FontWeight.SemiBold };
            return new Border
            {
                Padding = new Thickness(9,4),
                Background = Ink("#101A20"),
                BorderBrush = Ink("#263A43"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new StackPanel { Spacing=2, Children={caption,row} }
            };
        }
    }
}
