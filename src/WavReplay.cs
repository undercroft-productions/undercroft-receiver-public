using System.Buffers.Binary;

namespace Undercroft.Images;

// The local-file path feeds the same 12 kHz mono PCM used by live receiver audio.
// Fixed-size chunks are read on demand, never copying the full recording into memory.
internal static class WavReplay {
 const int MaximumSeconds=20*60;
 const long MaximumFileBytes=512L*1024*1024;
 const int ChunkLimit=512;
 public static void Play(string path,double skipSeconds,Func<byte[],bool> consume,CancellationToken token){
  using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,64*1024,FileOptions.SequentialScan);
  Play(source,skipSeconds,consume,token);
 }
 internal static void Play(Stream source,double skipSeconds,Func<byte[],bool> consume,CancellationToken token){
  if(!source.CanSeek||source.Length<12||source.Length>MaximumFileBytes)
   throw new InvalidDataException("Choose a standard WAV under 512 MiB.");
  if(!double.IsFinite(skipSeconds)||skipSeconds<0||skipSeconds>MaximumSeconds)
   throw new InvalidDataException("The start offset is outside the replay limit.");
  Span<byte> header=stackalloc byte[12];
  source.ReadExactly(header);
  if(!header[..4].SequenceEqual("RIFF"u8)||!header[8..12].SequenceEqual("WAVE"u8))
   throw new InvalidDataException("This is not a standard RIFF WAV file.");
  long end=8L+BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]);
  if(end>source.Length||end<12)throw new InvalidDataException("The WAV header is truncated.");
  int rate=0,bits=0,channels=0,format=0,stride=0;
  long dataStart=-1,dataLength=0;
  Span<byte> chunk=stackalloc byte[8];
  Span<byte> fmt=stackalloc byte[40];
  for(int i=0;source.Position+8<=end&&(rate==0||dataStart<0);i++){
   token.ThrowIfCancellationRequested();
   if(i>=ChunkLimit)throw new InvalidDataException("The WAV has too many header chunks.");
   source.ReadExactly(chunk);
   long length=BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]),start=source.Position;
   long next=start+length+(length&1);
   if(next>end)throw new InvalidDataException("A WAV chunk is truncated.");
   if(chunk[..4].SequenceEqual("fmt "u8)&&rate==0){
    if(length<16)throw new InvalidDataException("The WAV audio format is missing.");
    int size=(int)Math.Min(fmt.Length,length);
    source.ReadExactly(fmt[..size]);
    format=BinaryPrimitives.ReadUInt16LittleEndian(fmt);
    channels=BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
    uint sampleRate=BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
    stride=BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]);
    bits=BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
    if(format==0xfffe&&size>=40&&BinaryPrimitives.ReadUInt16LittleEndian(fmt[16..])>=22&&
       fmt[26..40].SequenceEqual(new byte[]{0,0,0,0,16,0,128,0,0,170,0,56,155,113})){
     format=BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]);
    }
    if(channels is not (1 or 2)||sampleRate is <8000 or >96000||
       !((format==1&&bits is (8 or 16 or 24 or 32))||(format==3&&bits==32))||
       stride!=channels*(bits/8))
     throw new InvalidDataException("Use mono or stereo PCM WAV (8–96 kHz) or 32-bit float WAV.");
    rate=(int)sampleRate;
   }else if(chunk[..4].SequenceEqual("data"u8)&&dataStart<0){
    dataStart=start;dataLength=length;
   }
   source.Position=next;
  }
  if(rate==0||dataStart<0||dataLength<stride||dataLength%stride!=0)
   throw new InvalidDataException("The WAV has no complete audio frames.");
  long allFrames=dataLength/stride;
  long first=(long)(skipSeconds*rate);
  if(first>=allFrames)throw new InvalidDataException("The start time is past the end of the WAV.");
  long frames=allFrames-first;
  if(frames>MaximumSeconds*(long)rate)
   throw new InvalidDataException("Replay supports up to 20 minutes from the selected start time.");
  source.Position=dataStart+first*stride;

  int sampleBytes=bits/8;
  int pageFrames=4096;
  byte[] page=new byte[pageFrames*stride],pcm=new byte[2400];
  long remaining=frames;
  int pageOffset=0,pageBytes=0;
  double ReadFrame(){
   if(pageOffset>=pageBytes){
    token.ThrowIfCancellationRequested();
    int count=(int)Math.Min(pageFrames,remaining);
    if(count==0)return 0;
    pageBytes=count*stride;
    source.ReadExactly(page.AsSpan(0,pageBytes));
    remaining-=count;pageOffset=0;
   }
   double sample=ReadSample(page.AsSpan(pageOffset,sampleBytes),format,bits);
   if(channels==2)sample=(sample+ReadSample(page.AsSpan(pageOffset+sampleBytes,sampleBytes),format,bits))*.5;
   pageOffset+=stride;
   return sample;
  }

  long input=0,samples=(frames*AudioTones.Rate+rate-1)/rate;
  double lo=ReadFrame(),hi=frames>1?ReadFrame():lo;
  int at=0;
  for(long i=0;i<samples;i++){
   long position=i*rate;
   long wanted=position/AudioTones.Rate;
   while(input<wanted){input++;lo=hi;hi=input+1<frames?ReadFrame():lo;}
   double mix=(position%AudioTones.Rate)/(double)AudioTones.Rate;
   var signed=(short)Math.Clamp(Math.Round(lo+(hi-lo)*mix),short.MinValue,short.MaxValue);
   BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(at),signed);at+=2;
   if(at==pcm.Length){
    token.ThrowIfCancellationRequested();
    if(!consume(pcm))return;
    at=0;
   }
  }
  if(at>0){token.ThrowIfCancellationRequested();consume(pcm[..at]);}
 }
 static double ReadSample(ReadOnlySpan<byte> sample,int format,int bits){
  if(format==3){
   float f=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(sample));
   return float.IsFinite(f)?Math.Clamp(f,-1,1)*32768d:0;
  }
  return bits switch{
   8=>(sample[0]-128)*256,
   16=>BinaryPrimitives.ReadInt16LittleEndian(sample),
   24=>((sample[0]<<8|sample[1]<<16|sample[2]<<24)>>8)/256d,
   _=>BinaryPrimitives.ReadInt32LittleEndian(sample)/65536d
  };
 }
}
