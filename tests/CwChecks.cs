using System.Buffers.Binary;
using NAudio.Wave;
using Undercroft.Cw;
using Undercroft.Images;

internal static class CwChecks {
 public static void Verify(){
  const string sample="CQ CQ DE RAVEN 73?";
  foreach(var (actual,hint) in new[]{(10,11),(15,18),(18,18),(23,20),(30,30)}){
   var detector=new CwDecoder(600,hint);
   var rnd=new Random(91);
   int index=0;
   CwDecoder.Practice(sample,600,actual,bytes=>{
    for(int j=0;j<bytes.Length;j+=2,index++){
     short raw=BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(j));
     var interference=Math.Sin(index*2*Math.PI*900/12000)*5700;
     short mixed=(short)(raw+interference+rnd.Next(-2300,2301));
     BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(j),mixed);
    }
    for(int p=0;p<bytes.Length;p+=222)detector.Push(bytes.AsSpan(p,Math.Min(222,bytes.Length-p)));
    return true;
   },default);
   detector.Finish();
   if(detector.Transcript!=sample||Math.Abs(detector.Wpm-actual)>6)
    throw new InvalidOperationException($"CW decode failed at {actual} WPM: {detector.Transcript} ({detector.Wpm} WPM)");
  }
  using var stream=new MemoryStream();
  using(var writer=new WaveFileWriter(new IgnoreDisposeStream(stream),new WaveFormat(12000,16,1)))
   CwDecoder.Practice(sample,650,18,bytes=>{writer.Write(bytes,0,bytes.Length);return true;},default);
  stream.Position=0;
  var replay=new CwDecoder(650,18);
  WavReplay.Play(stream,0,bytes=>{replay.Push(bytes);return true;},default);
  replay.Finish();
  if(replay.Transcript!=sample)throw new InvalidOperationException("CW WAV replay did not recover the sample.");
  var wrong=new CwDecoder(600,18);
  CwDecoder.Practice(sample,900,18,bytes=>{wrong.Push(bytes);return true;},default);
  wrong.Finish();
  if(wrong.Transcript.Length!=0)throw new InvalidOperationException("CW false decode away from the selected audio pitch.");
  Console.WriteLine("PASS: CW decoder recovers five speeds with noise and competing tone, WAV replay, and wrong-pitch rejection.");
 }
 private sealed class IgnoreDisposeStream(Stream original): Stream {
  public override bool CanRead=>original.CanRead;
  public override bool CanSeek=>original.CanSeek;
  public override bool CanWrite=>original.CanWrite;
  public override long Length=>original.Length;
  public override long Position{get=>original.Position;set=>original.Position=value;}
  public override void Flush()=>original.Flush();
  public override int Read(byte[] buffer,int offset,int count)=>original.Read(buffer,offset,count);
  public override long Seek(long offset,SeekOrigin origin)=>original.Seek(offset,origin);
  public override void SetLength(long len)=>original.SetLength(len);
  public override void Write(byte[] buffer,int offset,int count)=>original.Write(buffer,offset,count);
 }
}
