using System.Buffers.Binary;

// An audio envelope, not an RF power measurement. The UI samples it independently.
sealed class AudioActivity {
 double value;
 long last=long.MinValue;
 public void Observe(ReadOnlySpan<byte> pcm,long now){
  double power=0;
  int n=0;
  for(int i=0;i+1<pcm.Length;i+=8){
   double sample=BinaryPrimitives.ReadInt16LittleEndian(pcm[i..])/32768.0;
   power+=sample*sample;n++;
  }
  if(n==0)return;
  Volatile.Write(ref value,Math.Clamp(Math.Sqrt(power/n)*4,0,1));
  Volatile.Write(ref last,now);
 }
 public double Read(long now){
  long at=Volatile.Read(ref last);
  return at==long.MinValue||now<at||now-at>240?0:Volatile.Read(ref value);
 }
}
