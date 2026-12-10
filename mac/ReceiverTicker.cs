using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

sealed class ReceiverTicker : Control
{
    static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#B8C8CE"));
    static readonly IBrush FocusInk = new SolidColorBrush(Color.Parse("#A3F5A8"));
    static readonly Typeface Face = new(new FontFamily(RadioWindow.BodyFont));
    const double Gap=45, Speed=27;
    string message="";
    FormattedText? natural, clipped;
    double offset, clipWidth;
    long startAt, lastFrame;
    public ReceiverTicker()
    {
        Focusable=true;
        ClipToBounds=true;
        Height=23;
        AutomationProperties.SetName(this,"Receiver details");
        ToolTip.SetShowDelay(this,750);
    }
    internal event Action? DetailsRequested;
    protected override AutomationPeer OnCreateAutomationPeer()=>new TickerPeer(this);
    sealed class TickerPeer(ReceiverTicker owner):ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore()=>AutomationControlType.Text;
        protected override string GetClassNameCore()=>nameof(ReceiverTicker);
        protected override bool IsControlElementCore()=>true;
        protected override bool IsContentElementCore()=>true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(e.Key is Key.Enter or Key.Space)
        {
            e.Handled=true;
            DetailsRequested?.Invoke();
        }
    }
    internal string Message => message;
    internal double Offset => offset;
    internal bool Overflows => (natural?.WidthIncludingTrailingWhitespace ?? 0) > Bounds.Width-10;
    internal bool Motion { get; private set; } = true;
    internal void SetMotion(bool enabled)
    {
        if(Motion==enabled) return;
        Motion=enabled; Restart(Environment.TickCount64); InvalidateVisual();
    }
    internal void SetMessage(string value)
    {
        if(value==message) return;
        message=value;
        natural=clipped=null;
        Restart(Environment.TickCount64);
        ToolTip.SetTip(this,message);
        AutomationProperties.SetHelpText(this,message+" Press Enter for complete details.");
        InvalidateVisual();
    }
    void Restart(long now) { offset=0; startAt=now+1450; lastFrame=now; }
    internal void Advance(long now,bool windowActive)
    {
        if(!Motion || !Overflows || !IsVisible || Bounds.Width<10)
        {
            if(offset!=0) { Restart(now); InvalidateVisual(); }
            return;
        }
        if(!windowActive || IsPointerOver || IsFocused)
        {
            lastFrame=now;
            return;
        }
        if(now<startAt) { lastFrame=now; return; }
        offset+=Math.Clamp(now-lastFrame,0,100)*Speed/1000;
        lastFrame=now;
        if(offset>=(natural?.WidthIncludingTrailingWhitespace ?? 0)+Gap) Restart(now);
        InvalidateVisual();
    }
    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
    FormattedText Format() => new(message,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Face,12,Ink)
    { MaxLineCount=1 };
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent,null,new Rect(Bounds.Size));
        var width=Bounds.Width-10;
        if(width<=0 || message.Length==0) return;
        natural ??= Format();
        if(clipWidth!=width||clipped is null)
        {
            var newWidth=clipWidth!=width;
            clipWidth=width;
            clipped=Format(); clipped.MaxTextWidth=width; clipped.Trimming=TextTrimming.CharacterEllipsis;
            if(newWidth) Restart(Environment.TickCount64);
        }
        var y=Math.Max(0,(Bounds.Height-natural.Height)/2);
        using(context.PushClip(new Rect(5,0,width,Bounds.Height)))
        {
            if(!Motion || !Overflows || offset<=0) context.DrawText(clipped,new Point(5,y));
            else
            {
                context.DrawText(natural,new Point(5-offset,y));
                var next=5-offset+natural.WidthIncludingTrailingWhitespace+Gap;
                if(next<width+5) context.DrawText(natural,new Point(next,y));
            }
        }
        if(IsFocused) context.DrawRectangle(new Pen(FocusInk,1),new Rect(0.5,0.5,Bounds.Width-1,Bounds.Height-1));
    }
}
