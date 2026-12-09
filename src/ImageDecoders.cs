using System.Buffers.Binary;

namespace Undercroft.Images;

// Receives the app's 12 kHz, signed 16-bit, mono demodulated audio. Never transmits.
internal sealed class AudioTones
{
    public const int Rate=12000;
    readonly Action<float> output;
    float prior,level,hz;
    double crossing=-100;
    long tick;
    public AudioTones(Action<float> consume)=>output=consume;
    public void Push(ReadOnlySpan<byte> pcm)
    {
        for(int i=0;i+1<pcm.Length;i+=2)
        {
            float sample=BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            level+=(Math.Abs(sample)-level)*.035f;
            if((sample>=0)!=(prior>=0)&&sample!=prior)
            {
                double next=tick-1+Math.Abs(prior)/(Math.Abs(prior)+Math.Abs(sample));
                double half=next-crossing;
                if(half is >=1.8 and <=7.2&&level>42)
                {
                    hz=(float)(Rate/(2*half));
                }
                crossing=next;
            }
            output(level<42||tick-crossing>16?0:hz);
            prior=sample;tick++;
        }
    }
}

internal static class ToneColor
{
    public static byte Grey(double frequency)=>frequency<=0?(byte)0:(byte)Math.Clamp((int)Math.Round((frequency-1500)*255/800),0,255);
    public static int Rgb(int red,int green,int blue)=>unchecked((int)0xff000000)|red<<16|green<<8|blue;
    public static int Gray(double f){int value=Grey(f);return Rgb(value,value,value);}
    public static int YCbCr(byte y,byte cb,byte cr)
    {
        int clip(double v)=>Math.Clamp((int)Math.Round(v),0,255);
        return Rgb(clip(y+1.402*(cr-128)),clip(y-.344136*(cb-128)-.714136*(cr-128)),clip(y+1.772*(cb-128)));
    }
}

internal sealed class FaxImage
{
    public const int Width=1810,MaxHeight=1900;
    const int SamplesPerLine=AudioTones.Rate/2;
    readonly float[] samples=new float[SamplesPerLine];
    readonly Action<int,int[]> row;
    readonly Action complete;
    int pos,lines,usable;
    public FaxImage(Action<int,int[]> row,Action complete){this.row=row;this.complete=complete;}
    public void Push(float tone)
    {
        if(lines>=MaxHeight)return;
        samples[pos++]=tone;
        if(tone is >=1420 and <=2380)usable++;
        if(pos<SamplesPerLine)return;
        if(lines==0&&usable<SamplesPerLine/5){pos=usable=0;return;}
        var pixels=new int[Width];
        for(int x=0;x<Width;x++)
        {
            int i=(int)((x+.5)*SamplesPerLine/Width);
            pixels[x]=ToneColor.Gray(samples[i]);
        }
        row(lines++,pixels);pos=usable=0;
        if(lines==MaxHeight)complete();
    }
}

internal sealed class SstvImage
{
    const int Limit=24576;
    readonly float[] ring=new float[Limit];
    readonly Action<string> status;
    readonly Action<int,int,string> startImage;
    readonly Action<int,int[]> row;
    readonly Action endImage;
    enum Mode { None,Martin1,Robot36,Pd120 }
    readonly record struct Timing(int Width,int Height,double Sync,double Duration);
    Mode active;
    long total,runStart,visStart,unknownSince=-1;
    int lastTone,phase,line;
    double nextLine;
    byte[]? pendingY,pendingCr,pendingCb;

    public SstvImage(Action<string> status,Action<int,int,string> startImage,Action<int,int[]> row,Action endImage)
    {this.status=status;this.startImage=startImage;this.row=row;this.endImage=endImage;}
    static double Samples(double ms)=>ms*(AudioTones.Rate/1000d);
    static int Category(float hz)
    {
        if(hz is >=1815 and <=1985)return 1900;
        if(hz is >=1144 and <=1256)return 1200;
        return 0;
    }
    float At(long index)=>index>=0&&index<total&&total-index<=Limit?ring[index%Limit]:0;
    double Average(double index,int span)
    {
        long center=(long)Math.Round(index);
        int count=0;double sum=0;
        for(long i=center-span;i<=center+span;i++){float f=At(i);if(f>0){sum+=f;count++;}}
        return count>0?sum/count:0;
    }
    public void Push(float f)
    {
        long now=total;
        ring[total++%Limit]=f;
        if(active!=Mode.None){ContinueImage();return;}
        if(phase==3)
        {
            if(now>=visStart+Samples(302))ReadVis();
            return;
        }
        int tone=Category(f);
        if(tone==0)
        {
            if(unknownSince<0)unknownSince=now;
            if(now-unknownSince>Samples(5)){phase=lastTone=0;runStart=now;}
            return;
        }
        unknownSince=-1;
        if(tone==lastTone)return;
        double run=now-runStart;
        if(phase==0&&lastTone==1900&&tone==1200&&run>=Samples(210))phase=1;
        else if(phase==1&&lastTone==1200&&tone==1900&&run>=Samples(5)&&run<=Samples(22))phase=2;
        else if(phase==2&&lastTone==1900&&tone==1200&&run>=Samples(220)){visStart=now;phase=3;}
        else phase=0;
        lastTone=tone;runStart=now;
    }
    void ReadVis()
    {
        phase=0;
        lastTone=0;
        runStart=total;
        double sample(int slot)=>Average(visStart+Samples((slot+.5)*30),12);
        if(!Near(sample(0),1200,66)||!Near(sample(9),1200,66))return;
        int code=0,ones=0;
        for(int i=0;i<8;i++)
        {
            double f=sample(i+1);
            if(Near(f,1100,65)){if(i<7)code|=1<<i;ones++;}
            else if(!Near(f,1300,65))return;
        }
        if(ones%2!=0)return;
        active=code switch{44=>Mode.Martin1,8=>Mode.Robot36,95=>Mode.Pd120,_=>Mode.None};
        if(active==Mode.None){status($"SSTV VIS {code} is not supported yet. Waiting for another picture.");return;}
        var spec=Spec(active);
        line=0;pendingY=pendingCr=pendingCb=null;nextLine=visStart+Samples(300);
        string name=active switch{Mode.Martin1=>"Martin M1",Mode.Robot36=>"Robot 36",_=>"PD120"};
        startImage(spec.Width,spec.Height,name);
    }
    static bool Near(double value,int target,int tolerance)=>Math.Abs(value-target)<=tolerance;
    static Timing Spec(Mode mode)=>mode switch
    {
        Mode.Martin1=>new(320,256,4.862,446.446),
        Mode.Robot36=>new(320,240,9,150),
        Mode.Pd120=>new(640,496,20,508.48),
        _=>default
    };
    double Align(double expected,double sync)
    {
        double target=expected+Samples(sync);
        int margin=(int)Samples(5);
        long first=(long)Math.Round(target)-margin,last=(long)Math.Round(target)+margin;
        int need=Math.Max(12,(int)(Samples(sync)*.55));
        double best=double.PositiveInfinity,adjusted=expected;
        for(long t=first;t<=last;t++)
        {
            if(!Near(At(t-2),1200,112)||At(t+3)<1380||At(t+8)<1380)continue;
            if(!Near(At(t-need),1200,112)||!Near(At(t-need/2),1200,112))continue;
            double diff=Math.Abs(t-target);
            if(diff<best){best=diff;adjusted=t-Samples(sync);}
        }
        return adjusted;
    }
    byte[] Channel(double start,double startMs,double durationMs,int width)
    {
        var data=new byte[width];
        int radius=(int)Math.Max(0,Math.Floor(Samples(durationMs/width)*.18));
        for(int x=0;x<width;x++)
            data[x]=ToneColor.Grey(Average(start+Samples(startMs+(x+.5)*durationMs/width),radius));
        return data;
    }
    void ContinueImage()
    {
        var spec=Spec(active);
        if(total<nextLine+Samples(spec.Duration+8))return;
        double origin=Align(nextLine,spec.Sync);
        nextLine=origin+Samples(spec.Duration);
        if(active==Mode.Martin1)
        {
            var green=Channel(origin,5.434,146.432,320);
            var blue=Channel(origin,152.438,146.432,320);
            var red=Channel(origin,299.442,146.432,320);
            var rgb=new int[320];for(int x=0;x<rgb.Length;x++)rgb[x]=ToneColor.Rgb(red[x],green[x],blue[x]);
            row(line++,rgb);
        }
        else if(active==Mode.Pd120)
        {
            var top=Channel(origin,22.08,121.6,640);
            var cr=Channel(origin,143.68,121.6,640);
            var cb=Channel(origin,265.28,121.6,640);
            var bottom=Channel(origin,386.88,121.6,640);
            EmitYcc(top,cb,cr);
            EmitYcc(bottom,cb,cr);
        }
        else
        {
            var luma=Channel(origin,12,88,320);
            var chroma=Channel(origin,106,44,320);
            double separator=Average(origin+Samples(102.25),7);
            bool red=separator>1400&&separator<1850||separator==0&&pendingY is null;
            if(red)
            {
                if(pendingY is not null)EmitYcc(pendingY,pendingCb,pendingCr);
                pendingY=luma;pendingCr=chroma;
            }
            else
            {
                pendingCb=chroma;
                if(pendingY is not null){EmitYcc(pendingY,pendingCb,pendingCr);pendingY=null;}
                EmitYcc(luma,pendingCb,pendingCr);
            }
        }
        if(line<spec.Height)return;
        active=Mode.None;phase=lastTone=0;runStart=total;
        endImage();
    }
    void EmitYcc(byte[] y,byte[]? cb,byte[]? cr)
    {
        if(line>=Spec(active).Height)return;
        var pixels=new int[y.Length];
        for(int x=0;x<y.Length;x++)pixels[x]=ToneColor.YCbCr(y[x],cb?[x]??128,cr?[x]??128);
        row(line++,pixels);
    }
}
