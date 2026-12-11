using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

sealed class TuningDisplay : Control
{
    const int ImageWidth = 512, ImageRows = 220;
    const uint Black = 0xFF06101D;
    static readonly IBrush Canvas = Glass.Ink("#081219"), Well = Glass.Ink("#06101D"),
        Scope = Glass.Fade("#0C2232","#081721"), QuietFill = Glass.Fade("#37185B79","#08185B79"),
        Blue = Glass.Ink("#A2E7FF"), Mint = Glass.Ink("#A5F4BF"), Dim = Glass.Ink("#8CAAB8");
    static readonly Pen Rim = Glass.Pen("#466577"), Edge = Glass.Pen("#1A3040"),
        Grid = Glass.Pen("#1D3A4A"), HistoryGrid = Glass.Pen("#58365E73"),
        Trace = Glass.Pen("#79E0FF",1.25), TraceHalo = Glass.Pen("#2748BBE8",3.4),
        DialCursor = Glass.Pen("#9BEAB6"), CursorHalo = Glass.Pen("#309BEAB6",4.4);
    static readonly uint[] Palette = Enumerable.Range(0,256).Select(Map).ToArray();
    readonly object gate = new();
    readonly uint[] pixels = new uint[ImageWidth*ImageRows], visible = new uint[ImageWidth*ImageRows];
    readonly long[] arrived = new long[ImageRows], history = new long[ImageRows];
    readonly WriteableBitmap image = new(new PixelSize(ImageWidth,ImageRows),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Opaque);
    byte[]? latest, trace;
    int head, count, historyCount;
    bool dirty, frozen;
    long beatTicks;
    double hz = 9395000, center = 9395000, configuredSpan;
    int zoom = 10;
    bool active, audioOnly, pulsing;
    string? lossPending, lossReason;
    string noticeTitle = "Choose a receiver", noticeDetail = "Select a receiver in Library.";
    public bool Active { get => active; set { active = value; InvalidateVisual(); } }
    internal bool IsAudioOnly => audioOnly;
    public bool Frozen
    {
        get => frozen;
        set { frozen=value; InvalidateVisual(); }
    }
    static uint Map(int sample)
    {
        // Input is receiver-normalized intensity. The scale is relative, not a calibrated RF level.
        ReadOnlySpan<int> stops = [0,103,118,139,162,190,221,255];
        ReadOnlySpan<uint> colors = [0x06101D,0x0A1B2F,0x0C3152,0x17527F,0x297EAB,0x46B7DC,0x9CF0F9,0xECFFF2];
        int segment = 1;
        while(segment < stops.Length-1 && sample > stops[segment])segment++;
        int lo = stops[segment-1], hi = stops[segment];
        double f = (sample-lo)/(double)(hi-lo);
        uint a = colors[segment-1], b = colors[segment];
        uint Chan(int shift) => (uint)Math.Round(((a>>shift)&255)*(1-f) + ((b>>shift)&255)*f);
        return 0xFF000000 | Chan(16)<<16 | Chan(8)<<8 | Chan(0);
    }
    public void SetNotice(string title,string detail)
    {
        if (noticeTitle==title && noticeDetail==detail) return;
        noticeTitle=title; noticeDetail=detail;
        AutomationProperties.SetName(this,title+". "+detail);
        InvalidateVisual();
    }
    public void SetDial(double f,int z,bool clear,double? centerHz=null,double? spanHz=null)
    {
        hz=f; zoom=z; center=centerHz??f; configuredSpan=spanHz??0;
        if(clear) { frozen=false; ClearSpectra(); }
        InvalidateVisual();
    }
    public void Reset()
    {
        Active=false;
        frozen=audioOnly=pulsing=false; lossReason=null; Interlocked.Exchange(ref beatTicks,0);
        lock(gate) { lossPending=null; ClearSpectra(); }
    }
    public void LoseSpectrum(string reason)
    {
        lock(gate) { count=head=0; latest=null; lossPending=reason; dirty=true; }
    }
    void ClearSpectra() { lock(gate) { count=head=historyCount=0; trace=latest=null; dirty=true; } }
    public void Beat(byte[] pcm) { if(pcm.Length>0)Interlocked.Exchange(ref beatTicks,Environment.TickCount64); }
    public void Push(byte[] samples)
    {
        if(samples.Length<16) return;
        lock(gate)
        {
            head=(head+ImageRows-1)%ImageRows;
            for(int x=0;x<ImageWidth;x++) pixels[head*ImageWidth+x]=Palette[samples[x*samples.Length/ImageWidth]];
            arrived[head]=Environment.TickCount64;
            count=Math.Min(count+1,ImageRows); latest=samples; lossPending=null; dirty=true;
        }
    }
    public unsafe void Advance()
    {
        bool changed=false;
        lock(gate)
        {
            if(dirty && (!frozen || lossPending is not null))
            {
                if(lossPending is not null) frozen=false;
                trace=latest; lossReason=lossPending; audioOnly=lossReason is not null; historyCount=count;
                for(int y=0;y<count;y++)
                {
                    int row=(head+y)%ImageRows;
                    Array.Copy(pixels,row*ImageWidth,visible,y*ImageWidth,ImageWidth);
                    history[y]=arrived[row];
                }
                Array.Fill(visible,Black,count*ImageWidth,(ImageRows-count)*ImageWidth);
                using var data=image.Lock();
                for(int y=0;y<ImageRows;y++)
                    visible.AsSpan(y*ImageWidth,ImageWidth).CopyTo(new Span<uint>((void*)(data.Address+y*data.RowBytes),ImageWidth));
                dirty=false; changed=true;
            }
        }
        bool now=Active && audioOnly && Environment.TickCount64-Interlocked.Read(ref beatTicks)<180;
        if(pulsing!=now) { pulsing=now; changed=true; }
        if(changed) InvalidateVisual();
    }
    public override void Render(DrawingContext c)
    {
        double w=Bounds.Width,h=Bounds.Height;
        if(w<20||h<20)return;
        c.DrawRectangle(Canvas,Rim,new Rect(.5,.5,w-1,h-1),10,10);
        c.DrawRectangle(null,Edge,new Rect(4.5,4.5,w-9,h-9),8,8);
        if (w>370 && h>140)
        {
            Glass.Text(c,"SPECTRUM GLASS",16,13,12,Mint,"monospace",true);
            var state=Glass.Label(frozen?"FROZEN":Active?"RECEIVING":"STANDBY",10,frozen?Blue:Dim,"monospace");
            c.DrawText(state,new Point(w-16-state.Width,14));
        }
        if(audioOnly || !Active || trace is not { Length:>0 } data)
        {
            Empty(c,w,h); return;
        }
        double left=14,right=w-14,top=h>140?59:30, bottom=h-14;
        if (bottom-top<25) return;
        double split=top+Math.Min(120,(bottom-top)*.35);
        var scope=new Rect(left,top,right-left,split-top);
        var water=new Rect(left,split,right-left,bottom-split);
        c.DrawRectangle(Scope,null,scope);
        c.DrawRectangle(Well,null,water);
        // Only rows that arrived on this receiver are painted. No idle animation masquerades as RF.
        int rows=historyCount;
        if(rows>0)c.DrawImage(image,new Rect(0,0,ImageWidth,rows),new Rect(left,split,right-left,water.Height*rows/ImageRows));
        double span=configuredSpan>0?configuredSpan:30_000_000/Math.Pow(2,zoom);
        int intervals=w>=820?8:w>=470?6:4;
        var spanLabel=Glass.Label((span/1000).ToString("0.#",CultureInfo.InvariantCulture)+" kHz SPAN",10,Dim,"monospace");
        if(w>530 && h>140)c.DrawText(spanLabel,new Point((w-spanLabel.Width)/2,14));
        for(int i=0;i<=intervals*5;i++)
        {
            bool major=i%5==0;
            double f=i/(double)(intervals*5),x=left+(right-left)*f;
            c.DrawLine(Grid,new Point(x,top-(major?6:3)),new Point(x,top));
            if(!major)continue;
            c.DrawLine(Grid,new Point(x,top),new Point(x,split));
            c.DrawLine(HistoryGrid,new Point(x,split),new Point(x,bottom));
            string k=((center+(f-.5)*span)/1000).ToString("0.#",CultureInfo.InvariantCulture);
            var label=Glass.Label(k,10,Dim,"monospace");
            c.DrawText(label,new Point(Math.Clamp(x-label.Width/2,left,right-label.Width),top-22));
        }
        for(int i=1;i<4;i++)
        {
            double y=top+(split-top)*i/4;
            c.DrawLine(Grid,new Point(left,y),new Point(right,y));
        }
        var outline=new StreamGeometry();
        var fill=new StreamGeometry();
        using(var stroke=outline.Open())
        using(var area=fill.Open())
        {
            area.BeginFigure(new Point(left,split),true);
            for(int i=0;i<ImageWidth;i++)
            {
                double x=left+(right-left)*i/(ImageWidth-1);
                double y=split-4-Math.Clamp((data[i*data.Length/ImageWidth]-100)/106.0,0,1)*(split-top-9);
                var p=new Point(x,y);
                if(i==0)stroke.BeginFigure(p,false);else stroke.LineTo(p);
                area.LineTo(p);
            }
            stroke.EndFigure(false);
            area.LineTo(new Point(right,split));area.EndFigure(true);
        }
        using(c.PushClip(scope))
        {
            c.DrawGeometry(QuietFill,null,fill);
            c.DrawGeometry(null,TraceHalo,outline);c.DrawGeometry(null,Trace,outline);
        }
        c.DrawLine(Rim,new Point(left,split),new Point(right,split));
        double carrier=left+(right-left)*Math.Clamp((hz-center)/span+.5,0,1);
        c.DrawLine(CursorHalo,new Point(carrier,top),new Point(carrier,bottom));
        c.DrawLine(DialCursor,new Point(carrier,top-6),new Point(carrier,bottom));
        c.DrawLine(DialCursor,new Point(carrier-4,top-6),new Point(carrier+4,top-6));
        if(rows>0 && water.Height>72)
        {
            Glass.Text(c,frozen?"HELD":"NOW",left+9,split+6,9,Blue,"monospace");
            long previous=0; double previousY=split+18;
            for(int y=1;y<rows;y++)
            {
                long sec=(history[0]-history[y])/1000;
                double dy=split+water.Height*y/ImageRows;
                if(sec<2 || sec==previous || dy-previousY<30 || dy+15>bottom)continue;
                c.DrawLine(Grid,new Point(left,dy),new Point(left+6,dy));
                Glass.Text(c,"−"+sec.ToString(CultureInfo.InvariantCulture)+" s",left+9,dy-5,9,Dim,"monospace");
                previous=sec;previousY=dy;
            }
        }
    }
    void Empty(DrawingContext c,double w,double h)
    {
        double cx=w/2;
        var title=Glass.Label(Active&&audioOnly?"LIVE AUDIO":noticeTitle,15,Blue,bold:true);
        var detail=Glass.Label(Active&&audioOnly?(lossReason??"This receiver does not supply a waterfall."):noticeDetail,12,Dim);
        foreach(var f in new[]{title,detail})
        { f.MaxTextWidth=Math.Max(1,w-28); f.Trimming=TextTrimming.CharacterEllipsis; f.MaxLineCount=1; }
        double textHeight=title.Height+6+detail.Height;
        double antenna=Active&&audioOnly&&h>=textHeight+100?71:0;
        double top=Math.Max(3,(h-textHeight-antenna)/2);
        using var clip=c.PushClip(new Rect(2,2,w-4,h-4));
        if(antenna>0)
        {
            using var pulse=c.PushOpacity(pulsing?1:.36);
            double cy=top+31;
            for(int i=1;i<=3;i++)c.DrawEllipse(null,Trace,new Point(cx,cy),10*i,10*i);
            c.DrawLine(Trace,new Point(cx,cy),new Point(cx,cy+38));
            c.DrawLine(Trace,new Point(cx-13,cy+38),new Point(cx+13,cy+38));
        }
        double y=top+antenna;
        c.DrawText(title,new Point(Math.Max(14,cx-title.Width/2),y));
        c.DrawText(detail,new Point(Math.Max(14,cx-detail.Width/2),y+title.Height+6));
    }
}
