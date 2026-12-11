using System.Buffers.Binary;
using System.Text;

namespace Undercroft.Cw;

// Receive-only audio detector. It sees demodulated PCM, never RF or transmitter controls.
internal sealed class CwDecoder(int toneHz, int speedHint) {
 public const int Rate=12000;
 const int Window=240, Hop=60, HopMs=5;
 public static readonly int[] Pitches=Enumerable.Range(0,15).Select(i=>350+i*50).ToArray();
 static readonly double[] Hann=Enumerable.Range(0,Window).Select(i=>.5-.5*Math.Cos(2*Math.PI*i/(Window-1))).ToArray();
 static readonly Dictionary<string,char> Alphabet=new[]{
  ".-","-...","-.-.","-..",".","..-.","--.","....","..",".---","-.-",".-..","--","-.","---",
  ".--.","--.-",".-.","...","-","..-","...-",".--","-..-","-.--","--..",
  "-----",".----","..---","...--","....-",".....","-....","--...","---..","----.",
  ".-.-.-","--..--","..--..","-..-.","-...-",".-.-.","-....-",".--.-."
 }.Zip("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,?/=+-@").ToDictionary(x=>x.First,x=>x.Second);
 readonly double[] ring=new double[Window], frame=new double[Window];
 readonly StringBuilder text=new(), marks=new();
 readonly double target=Coefficient(toneHz), below=Coefficient(Math.Max(120,toneHz-160)), above=Coefficient(toneHz+160);
 static readonly double[] Scan=Pitches.Select(Coefficient).ToArray();
 int at, count, ticks, streak, run;
 bool on, lastCandidate, wordPending;
 double dotMs=1200d/Math.Clamp(speedHint,8,35);
 public double[] Levels {get;}=new double[Pitches.Length];
 public int Version {get;private set;}
 public int Wpm=>(int)Math.Round(1200/dotMs);
 public bool KeyDown=>on;
 public string Transcript=>text.ToString();
 public void Push(ReadOnlySpan<byte> pcm) {
  for(int i=0;i+1<pcm.Length;i+=2) {
   ring[at]=BinaryPrimitives.ReadInt16LittleEndian(pcm[i..])/32768d;
   at=(at+1)%Window;
   if(++count<Window||count%Hop!=0)continue;
   for(int j=0;j<Window;j++)frame[j]=ring[(at+j)%Window]*Hann[j];
   double level=Power(target);
   double nearby=Math.Max(Power(below),Power(above));
   // Hysteresis and a guard against broad-band noise. A separate CW tone is rejected.
   bool candidate=level>(on?.000085:.00018) && level>(on?2.4:3.5)*nearby;
   if(ticks++%10==0)for(int j=0;j<Scan.Length;j++)Levels[j]=Math.Clamp((10*Math.Log10(Math.Max(Power(Scan[j]),1e-8))+60)/50,0,1);
   if(candidate==lastCandidate)streak++;
   else{lastCandidate=candidate;streak=1;}
   if(streak==(candidate?4:3)&&candidate!=on){
    int ms=Math.Max(0,(run-1+(on?1:-1))*HopMs);
    if(on)Mark(ms);
    else Gap(ms);
    on=candidate;run=1;
   }
   run++;
   if(!on)Gap(Math.Max(0,(run-2)*HopMs));
  }
 }
 void Mark(int ms){
  if(ms<dotMs*.40)return;
  if(marks.Length<9){
   if(ms>dotMs*5.1)marks.Append('!');
   else {
    bool dash=ms>=dotMs*1.78;
    marks.Append(dash?'-':'.');
    double measured=Math.Max(20,ms-8)/(dash?3d:1d);
    if(measured>dotMs*.60&&measured<dotMs*1.55)dotMs=Math.Clamp(dotMs*.82+measured*.18,33,165);
   }
  }
 }
 void Gap(int ms){
  if(marks.Length>0&&ms>=dotMs*1.85)Emit();
  if(text.Length>0&&ms>=dotMs*4.65)wordPending=true;
 }
 void Emit(){
  if(marks.Length==0)return;
  if(wordPending&&text.Length>0)text.Append(' ');
  wordPending=false;
  text.Append(Alphabet.TryGetValue(marks.ToString(),out char c)?c:'?');
  if(text.Length>8000)text.Remove(0,1000);
  marks.Clear();Version++;
 }
 public void Finish(){if(on)Mark(run*HopMs);Emit();on=false;run=0;}
 double Power(double coeff){
  double a=0,b=0;
  foreach(double value in frame){double c=value+coeff*a-b;b=a;a=c;}
  return Math.Max(0,a*a+b*b-coeff*a*b)/(Window*Window*.0625);
 }
 static double Coefficient(int hz)=>2*Math.Cos(2*Math.PI*hz/Rate);

 public static bool Practice(string phrase,int hz,int wpm,Func<byte[],bool> consume,CancellationToken token){
  int dot=Rate*1200/Math.Clamp(wpm,8,35)/1000, used=0;
  byte[] pcm=new byte[2400];
  bool Write(int units,bool key){
   int length=units*dot;
   for(int i=0;i<length;i++){
    double ramp=Math.Min(1,Math.Min(i,length-1-i)/60d);
    short sample=key?(short)(Math.Sin(i*2*Math.PI*hz/Rate)*ramp*8200):(short)0;
    BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(used),sample);used+=2;
    if(used==pcm.Length){token.ThrowIfCancellationRequested();if(!consume(pcm))return false;used=0;}
   }
   return true;
  }
  if(!Write(4,false))return false;
  for(int i=0;i<phrase.Length;i++){
   if(phrase[i]==' ')continue;
   var code=Alphabet.First(x=>x.Value==phrase[i]).Key;
   for(int j=0;j<code.Length;j++){
    if(j>0&&!Write(1,false))return false;
    if(!Write(code[j]=='-'?3:1,true))return false;
   }
   if(!Write(i+1<phrase.Length&&phrase[i+1]==' '?7:3,false))return false;
  }
  return Write(5,false)&&(used==0||consume(pcm[..used]));
 }
}
