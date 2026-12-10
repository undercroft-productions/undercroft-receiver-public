using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

static class Glass
{
    public static IBrush Ink(string color) => new SolidColorBrush(Color.Parse(color));
    public static Pen Pen(string color,double thickness=1)=>new(Ink(color),thickness);
    public static IBrush Fade(string top,string bottom)=>new LinearGradientBrush {
        StartPoint = new RelativePoint(0,0,RelativeUnit.Relative), EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
        GradientStops=new GradientStops { new(Color.Parse(top),0),new(Color.Parse(bottom),1) }
    };
    public static FormattedText Label(string value,double size,IBrush brush,string font=RadioWindow.BodyFont,bool bold=false)
        => new(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(new FontFamily(font),FontStyle.Normal,bold?FontWeight.DemiBold:FontWeight.Normal),size,brush);
    public static void Text(DrawingContext c,string value,double x,double y,double size,IBrush brush,string font=RadioWindow.BodyFont,bool bold=false)
        => c.DrawText(Label(value,size,brush,font,bold),new Point(x,y));
}
sealed class DialFace : Control
{
    static readonly IBrush dark = Glass.Fade("#29373D","#080E12"), silver=Glass.Fade("#BDCCD5","#34414B"),
        meter=Glass.Fade("#88DBFF","#1D6198"), green=Glass.Ink("#A4FBA9"), dim=Glass.Ink("#839399"),
        auburn=Glass.Fade("#AA4730","#4D0F0D"), standby=Glass.Fade("#382322","#251213"),
        glass=Glass.Fade("#142F24","#07130D"), onTube=Glass.Fade("#173421","#74F77F"),
        offTube=Glass.Fade("#101B15","#325F40"), dialInk=Glass.Ink("#102B40");
    static readonly Pen rim = new(silver,1.4), tick = Glass.Pen("#123D55"), needle = Glass.Pen("#F0FDFF",1.5);
    static readonly IPen onFilament=Glass.Pen("#B2FFD1"), offFilament=Glass.Pen("#52795C");
    double shown=-120, level=-120;
    int state;
    public int State { get => state; set { state=value; InvalidateVisual(); } }
    public void PushLevel(double val) { if(double.IsFinite(val)) Volatile.Write(ref level,Math.Clamp(val,-120,-30)); }
    public void Advance()
    {
        double target=Volatile.Read(ref level);
        if(Math.Abs(target-shown)<0.1) return;
        shown += (target-shown)*(target>shown?0.64:0.25);
        InvalidateVisual();
    }
    public override void Render(DrawingContext c)
    {
        var frame = new Rect(1,1,Math.Max(1,Bounds.Width-2),Math.Max(1,Bounds.Height-2));
        c.DrawRectangle(dark,rim,frame,12,12);
        c.DrawLine(Glass.Pen("#697981"),new Point(18,10),new Point(Bounds.Width-18,10));
        double meterX = Bounds.Width-295-Math.Clamp(Bounds.Width-640,181,375);
        const int titleX = 21;
        var title = Glass.Label("Undercroft Receiver",29,green,RadioWindow.TitleFont,true);
        if (title.Width > meterX-titleX-14)
            title = Glass.Label("Undercroft Receiver",29*Math.Clamp((meterX-titleX-14)/title.Width,0.5,1),green,RadioWindow.TitleFont,true);
        c.DrawText(title,new Point(titleX,28));
        Glass.Text(c,"SHORTWAVE TUNER   /   "+RadioWindow.PlatformTitle.ToUpperInvariant(),23,73,11,dim);
        double right=Bounds.Width-20;
        c.DrawRectangle(State==2?auburn:standby,Glass.Pen(State==2?"#FF885B":"#694740"),
            new Rect(right-109,26,104,31),6,6,State==2?new BoxShadows(new BoxShadow { Blur=15, Color=Color.Parse("#A8D04A27") }):default);
        Glass.Text(c,"O N   A I R",right-91,31,13,Glass.Ink(State==2?"#FFF2D9":"#9C7068"),bold:true);
        Glass.Text(c,State==2?"●  RECEIVING":State==1?"●  CONNECTING":"●  STANDBY",right-108,73,11,State==2?green:dim);
        double g=right-128;
        c.DrawRectangle(glass,rim,new Rect(g-132,17,132,79),7,7);
        for(int i=0;i<4;i++)
        {
            var tube=new Rect(g-124+i*30,24,24,61);
            c.DrawRectangle(State==2?onTube:offTube,Glass.Pen("#5C846D",0.7),tube,8,8,
                State==2?new BoxShadows(new BoxShadow{Blur=12,Color=Color.Parse("#6945FA65")}):default);
            c.DrawRectangle(null,Glass.Pen("#836BE2A8"),new Rect(tube.X+4,tube.Y+6,16,41),6,6);
            c.DrawLine(State==2?onFilament:offFilament,new Point(tube.X+12,tube.Y+12),new Point(tube.X+12,tube.Bottom-9));
            for(int line=0;line<6;line++) c.DrawLine(State==2?onFilament:offFilament,
                new Point(tube.X+5,tube.Y+26+line*3),new Point(tube.Right-5,tube.Y+26+line*3));
        }
        double w=Math.Clamp(Bounds.Width-640,181,375), x=g-147-w;
        c.DrawRectangle(meter,Glass.Pen("#90D8FA"),new Rect(x,17,w,79),7,7,
            new BoxShadows(new BoxShadow { Blur=13, Color=Color.Parse("#673097D3") }));
        double mx=x+w/2, scale=(w-35)/2;
        Point Mark(double ratio,double inset=0) {
            double n=ratio*2-1;
            return new Point(mx+n*(scale-inset),38+20*n*n+inset);
        }
        Point last=Mark(0);
        for(int i=0;i<=24;i++)
        {
            double ratio=i/24.0; var p=Mark(ratio);
            if(i>0)c.DrawLine(tick,last,p);
            c.DrawLine(tick,p,Mark(ratio,i%6==0?6:3));
            if(i%6==0) Glass.Text(c,(-120+i*90/24).ToString(CultureInfo.InvariantCulture),p.X-10,p.Y-15,9,dialInk,RadioWindow.DialFont);
            last=p;
        }
        c.DrawLine(needle,new Point(mx,89),Mark(Math.Clamp((shown+120)/90,0,1),1));
        Glass.Text(c,"RF SIGNAL  /  dBm",mx-45,73,10,dialInk,RadioWindow.BodyFont,true);
    }
}
sealed class TuningDisplay : Control
{
    const int ImageWidth=512, ImageRows=220;
    static readonly IBrush Canvas=Glass.Ink("#070E18"), Scope=Glass.Fade("#101E30","#081322"),
        Blue=Glass.Ink("#7CD8FF"), Dim=Glass.Ink("#9EAFBD");
    static readonly Pen Line=Glass.Pen("#244059"), Trace=Glass.Pen("#67CFFF",1.45);
    readonly object gate=new();
    readonly uint[] pixels=new uint[ImageWidth*ImageRows], visible=new uint[ImageWidth*ImageRows];
    readonly uint[] palette=Enumerable.Range(0,256).Select(Map).ToArray();
    readonly WriteableBitmap image=new(new PixelSize(ImageWidth,ImageRows),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Opaque);
    byte[]? latest, trace;
    int head, count;
    bool dirty;
    long beatTicks;
    double hz=9395000;
    int zoom=10;
    double center=9395000,configuredSpan=0;
    bool active, audioOnly, pulsing;
    string? lossPending, lossReason;
    string noticeTitle="Choose a receiver",noticeDetail="Select a receiver in Library.";
    public bool Active { get=>active; set { active=value; InvalidateVisual(); } }
    internal bool IsAudioOnly => audioOnly;
    static uint Map(int b)
    {
        double t=Math.Clamp((b-103)/116.0,0,1);
        uint r=(uint)(8+238*Math.Pow(t,3)),g=(uint)(18+226*Math.Pow(t,1.6)),bl=(uint)(33+214*Math.Sqrt(t));
        return 0xFF000000 | r<<16 | g<<8 | bl;
    }
    public void SetNotice(string title,string detail)
    {
        if(noticeTitle==title&&noticeDetail==detail)return;
        noticeTitle=title;noticeDetail=detail;
        Avalonia.Automation.AutomationProperties.SetName(this,title+". "+detail);
        InvalidateVisual();
    }
    public void SetDial(double f,int z,bool clear,double? centerHz=null,double? spanHz=null)
    {
        hz=f; zoom=z;center=centerHz??f;configuredSpan=spanHz??0; if(clear) ClearSpectra();
        InvalidateVisual();
    }
    public void Reset()
    {
        Active=false;
        audioOnly=pulsing=false; lossReason=null; Interlocked.Exchange(ref beatTicks,0);
        lock(gate) { lossPending=null; ClearSpectra(); }
    }
    public void LoseSpectrum(string reason)
    {
        lock(gate) { count=head=0; latest=null; lossPending=reason; dirty=true; }
    }
    void ClearSpectra() { lock(gate) { count=head=0; trace=latest=null; dirty=true; } }
    public void Beat(byte[] pcm) { if(pcm.Length>0) Interlocked.Exchange(ref beatTicks,Environment.TickCount64); }
    public void Push(byte[] samples)
    {
        if(samples.Length<16) return;
        lock(gate)
        {
            head=(head+ImageRows-1)%ImageRows;
            for(int x=0;x<ImageWidth;x++) pixels[head*ImageWidth+x]=palette[samples[x*samples.Length/ImageWidth]];
            count=Math.Min(count+1,ImageRows); latest=samples; lossPending=null; dirty=true;
        }
    }
    public unsafe void Advance()
    {
        bool changed = false;
        lock(gate)
        {
            if(dirty)
            {
                trace=latest; lossReason=lossPending; audioOnly=lossReason is not null;
                for(int y=0;y<count;y++) Array.Copy(pixels,((head+y)%ImageRows)*ImageWidth,visible,y*ImageWidth,ImageWidth);
                Array.Fill(visible,0xFF070E18U,count*ImageWidth,(ImageRows-count)*ImageWidth);
                using var data=image.Lock();
                for(int y=0;y<ImageRows;y++)
                    visible.AsSpan(y*ImageWidth,ImageWidth).CopyTo(new Span<uint>((void*)(data.Address+y*data.RowBytes),ImageWidth));
                dirty=false; changed=true;
            }
        }
        bool now = Active && audioOnly && Environment.TickCount64-Interlocked.Read(ref beatTicks)<180;
        if(pulsing!=now) { pulsing=now; changed=true; }
        if(changed) InvalidateVisual();
    }
    public override void Render(DrawingContext c)
    {
        double w=Bounds.Width,h=Bounds.Height;
        if(w<10||h<10) return;
        c.DrawRectangle(Canvas,Line,new Rect(0.5,0.5,w-1,h-1),10,10);
        if(audioOnly||!Active||trace is not { Length:>0 })
        {
            double cx=w/2;
            var title=Glass.Label(Active&&audioOnly?"LIVE AUDIO":noticeTitle,15,Blue,bold:true);
            var detail=Glass.Label(Active&&audioOnly?(lossReason??"This receiver does not supply a waterfall."):noticeDetail,12,Dim);
            foreach(var line in new[]{title,detail})
            {
                line.MaxTextWidth=Math.Max(1,w-20);
                line.Trimming=TextTrimming.CharacterEllipsis;
                line.MaxLineCount=1;
            }
            double textHeight=title.Height+6+detail.Height;
            double antennaHeight=Active && audioOnly && h>=textHeight+80 ? 71:0;
            double top=Math.Max(3,(h-textHeight-antennaHeight)/2);
            using var clip=c.PushClip(new Rect(1,1,Math.Max(1,w-2),Math.Max(1,h-2)));
            if(antennaHeight>0)
            {
                using var pulse = c.PushOpacity(pulsing?1:0.36);
                double cy=top+31;
                for(int i=1;i<=3;i++) c.DrawEllipse(null,Trace,new Point(cx,cy),10*i,10*i);
                c.DrawLine(Trace,new Point(cx,cy),new Point(cx,cy+38));
                c.DrawLine(Trace,new Point(cx-13,cy+38),new Point(cx+13,cy+38));
            }
            double textTop=top+antennaHeight;
            c.DrawText(title,new Point(Math.Max(10,cx-title.Width/2),textTop));
            c.DrawText(detail,new Point(Math.Max(10,cx-detail.Width/2),textTop+title.Height+6));
            return;
        }
        double row=Math.Min(126,h*0.38);
        c.DrawRectangle(Scope,null,new Rect(1,1,w-2,row));
        c.DrawImage(image,new Rect(0,0,ImageWidth,ImageRows),new Rect(1,row,w-2,h-row-1));
        var span=configuredSpan>0?configuredSpan:30_000_000/Math.Pow(2,zoom);
        var carrier=Math.Clamp(w*((hz-center)/span+.5),1,w-1);
        c.DrawLine(Trace,new Point(carrier,23),new Point(carrier,h-1));
        for(int i=0;i<=4;i++)
        {
            double x=10+(w-20)*i/4;
            if(i is >0 and <4 && i!=2) c.DrawLine(Line,new Point(x,24),new Point(x,row));
            string label=((center+(i-2)*span/4)/1000).ToString("0.0",CultureInfo.InvariantCulture);
            Glass.Text(c,label,Math.Clamp(x-21,8,w-58),6,10,Dim,RadioWindow.DialFont);
        }
        if(trace is not { Length:>0 } data) return;
        var path=new StreamGeometry();
        using(var geo=path.Open())
        {
            for(int i=0;i<ImageWidth;i++)
            {
                var point=new Point(1+(w-2)*i/(ImageWidth-1),row-5-Math.Clamp((data[i*data.Length/ImageWidth]-105)/85.0,0,1)*(row-31));
                if(i==0) geo.BeginFigure(point,false); else geo.LineTo(point);
            }
            geo.EndFigure(false);
        }
        c.DrawGeometry(null,Trace,path);
    }
}
