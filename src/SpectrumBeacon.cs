using System.Drawing.Drawing2D;

sealed partial class Spectrum {
 readonly System.Windows.Forms.Timer beaconClock=new(){Interval=42};
 AudioActivity? beaconSource;
 float beaconLevel;
 double beaconPhase;
 bool audioOnly;
 internal void SetAudioActivity(AudioActivity source)=>beaconSource=source;
 void UpdateBeaconTimer(){
  if(AudioOnly&&Visible&&IsHandleCreated&&SystemInformation.IsMenuAnimationEnabled)beaconClock.Start();
  else beaconClock.Stop();
 }
 void AdvanceBeacon(){
  float target=(float)(beaconSource?.Read(Environment.TickCount64)??0);
  float previous=beaconLevel;
  beaconLevel+=(target-beaconLevel)*(target>beaconLevel?.42f:.15f);
  if(beaconLevel<.003f)beaconLevel=0;
  if(beaconLevel==0&&previous==0)return;
  beaconPhase=(beaconPhase+.017+beaconLevel*.020)%1;
  Invalidate(BeaconBounds());
 }
 Rectangle BeaconBounds(){
  float d=DeviceDpi/96f;
  int w=Math.Min((int)(326*d),Math.Max(1,Width-20));
  int h=Math.Min((int)(204*d),Math.Max(1,Height-16));
  return new Rectangle((Width-w)/2,(Height-h)/2,w,h);
 }
 void DrawBeacon(Graphics g){
  var box=BeaconBounds();
  if(box.Width<30||box.Height<26)return;
  var state=g.Save();
  g.SmoothingMode=SmoothingMode.AntiAlias;
  ConsoleWindow.Rounded(g,box,Color.FromArgb(13,25,39),8);
  const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
   TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
  using var title=new Font("Bahnschrift SemiBold",11);
  if(box.Height<100*DeviceDpi/96){
   TextRenderer.DrawText(g,"LIVE AUDIO",title,box,ConsoleWindow.MeterBlue,flags);
   g.Restore(state);return;
  }
  float u=Math.Min(box.Width/326f,box.Height/204f);
  float x=box.Left+box.Width/2f,y=box.Top+box.Height*.38f;
  var blue=ConsoleWindow.MeterBlue;
  for(int i=0;i<3;i++){
   float motion=beaconLevel>.01f?(float)Math.Sin(2*Math.PI*(beaconPhase-i*.12))*beaconLevel:0;
   float r=(25+i*13+motion*4)*u;
   int opacity=(int)(90-i*18+beaconLevel*84+motion*14);
   using var halo=new Pen(Color.FromArgb(opacity/4,blue),Math.Max(2,5*u));
   using var edge=new Pen(Color.FromArgb(opacity,blue),Math.Max(1,1.6f*u));
   foreach(var pen in new[]{halo,edge}){
    g.DrawArc(pen,x-r,y-r,r*2,r*2,145,70);
    g.DrawArc(pen,x-r,y-r,r*2,r*2,-35,70);
   }
  }
  using var mast=new Pen(blue,Math.Max(1.5f,2.6f*u)){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
  g.DrawLines(mast,new[]{new PointF(x-12*u,y+39*u),new PointF(x,y+5*u),new PointF(x+12*u,y+39*u)});
  g.DrawLine(mast,x-15*u,y+39*u,x+15*u,y+39*u);
  g.DrawLine(mast,x-7*u,y+26*u,x+7*u,y+26*u);
  using var dot=new SolidBrush(Color.FromArgb(180+(int)(beaconLevel*75),blue));
  g.FillEllipse(dot,x-4*u,y-4*u,8*u,8*u);
  int labelTop=box.Top+(int)(box.Height*.68f);
  TextRenderer.DrawText(g,"LIVE AUDIO",title,new Rectangle(box.X+6,labelTop,box.Width-12,box.Bottom-labelTop-4),blue,flags);
  g.Restore(state);
 }
}
