using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 sealed record RfSample(double Db,long Timestamp);
 sealed class RfSampleSlot {
  internal RfSample? Latest;
  internal void Write(double value){
   if(double.IsFinite(value))Volatile.Write(ref Latest,new RfSample(value,Environment.TickCount64));
  }
 }
 readonly System.Windows.Forms.Timer rfMeterClock=new(){Interval=30};
 RfSampleSlot? rfSlot;
 RadioSession? rfOwner;
 long rfLastFrame;
 double rfNeedleDb=-120;
 double rfReadoutDb=double.NaN;
 bool rfRelative;

 void InitializeRfMeter(){
  rfMeterClock.Tick+=(_,_)=>UpdateRfMeter();
  Disposed+=(_,_)=>rfMeterClock.Dispose();
 }
 void ObserveRfMeter(RadioSession source){
  var slot=new RfSampleSlot();
  rfOwner=source;rfSlot=slot;rfRelative=source.IsWeb;
  rfReadoutDb=signal=double.NaN;rfNeedleDb=-120;rfLastFrame=Environment.TickCount64;
  source.Level+=slot.Write;
  rfMeterClock.Start();
 }
 static double MoveRfNeedle(double previous,double target,double elapsedMs){
  if(Math.Abs(target-previous)<.1)return target;
  return target+(previous-target)*Math.Exp(-Math.Clamp(elapsedMs,0,150)/(target>previous?43:150));
 }
 void UpdateRfMeter(){
  if(!ReferenceEquals(radio,rfOwner)||rfOwner is null){
   rfMeterClock.Stop();rfSlot=null;rfOwner=null;rfRelative=false;
   rfReadoutDb=signal=double.NaN;rfNeedleDb=-120;
   masthead.Invalidate(SignalWindow);
   return;
  }
  long now=Environment.TickCount64;
  var sample=rfSlot is null?null:Volatile.Read(ref rfSlot.Latest);
  var current=sample is not null&&now-sample.Timestamp<=2000?sample.Db:double.NaN;
  if(!rfRelative)signal=current;
  double target=double.IsFinite(current)?Math.Clamp(current,-120,-40):-120;
  double next=MoveRfNeedle(rfNeedleDb,target,now-rfLastFrame);
  bool repaint=!Math.Round(current).Equals(Math.Round(rfReadoutDb))||Math.Abs(next-rfNeedleDb)>.01;
  rfLastFrame=now;rfReadoutDb=current;rfNeedleDb=next;
  if(repaint&&rfOwner.IsConnected&&!busy)masthead.Invalidate(SignalWindow);
 }
 static void VerifyRfMeterMotion(){
  if(MoveRfNeedle(-90,-50,110)<-54||MoveRfNeedle(-50,-90,110)<-75
     ||MoveRfNeedle(-90,-50,0)!=-90||MoveRfNeedle(-50,-50,30)!=-50)
   throw new InvalidOperationException("RF meter attack/release is outside its expected response.");
 }
 void DrawSignalMeter(Graphics g,Rectangle r,bool live){
  if(r.Width<Px(120)||r.Height<Px(50))return;
  var state=g.Save();
  try{
   g.SmoothingMode=SmoothingMode.AntiAlias;
   RectGlow(g,r,Color.FromArgb(34,168,255),7,7);
   var bezel=Rectangle.Inflate(r,Px(5),Px(5));
   using var bezelShape=Round(bezel,Px(8));
   using var steel=new LinearGradientBrush(bezel,Color.FromArgb(134,158,166),Color.FromArgb(55,82,99),LinearGradientMode.Vertical){
    InterpolationColors=new ColorBlend{Positions=new[]{0f,.06f,.3f,.91f,1f},Colors=new[]{Color.FromArgb(184,201,209),Color.FromArgb(55,73,87),Color.FromArgb(17,24,30),Color.FromArgb(11,17,23),Color.FromArgb(76,111,130)}}};
   g.FillPath(steel,bezelShape);
   using var outerLine=new Pen(Color.FromArgb(124,4,7,10));g.DrawPath(outerLine,bezelShape);
   using var glassShape=Round(r,Px(5));
   using var face=new LinearGradientBrush(r,Color.FromArgb(29,74,114),Color.FromArgb(10,25,42),LinearGradientMode.Vertical){
    InterpolationColors=new ColorBlend{Positions=new[]{0f,.11f,.58f,.88f,1f},Colors=live?
     new[]{Color.FromArgb(29,105,171),Color.FromArgb(89,190,243),Color.FromArgb(39,139,206),Color.FromArgb(7,48,91),Color.FromArgb(8,30,52)}:
     new[]{Color.FromArgb(21,57,86),Color.FromArgb(46,100,143),Color.FromArgb(32,76,111),Color.FromArgb(11,33,53),Color.FromArgb(8,24,42)}}};
   g.FillPath(face,glassShape);
   using var lip=new Pen(Color.FromArgb(91,170,227,252));g.DrawPath(lip,glassShape);
   g.SetClip(glassShape,CombineMode.Intersect);
   var bloom=new Rectangle(r.Left+r.Width/10,r.Top-Px(7),r.Width*4/5,r.Height+Px(3));
   EllipseGlow(g,bloom,Color.FromArgb(104,212,255),live?84:41);
   float cx=r.Left+r.Width*.5f,cy=r.Bottom-Px(8);
   float xRadius=r.Width*.48f,yRadius=r.Height*.63f;
   PointF Arc(double position,float radial=0){
    double angle=(position-.5)*1.96;
    float scale=1+radial/r.Height;
    return new(cx+(float)Math.Sin(angle)*xRadius*scale,cy-(float)Math.Cos(angle)*yRadius*scale);
   }
   var inkColor=Color.FromArgb(3,29,51);
   using var ink=new Pen(inkColor,Math.Max(1,Px(1)));
   using var fine=new Pen(Color.FromArgb(175,5,48,75));
   var points=Enumerable.Range(0,49).Select(i=>Arc(i/48d)).ToArray();
   g.DrawLines(ink,points);
   g.DrawLines(fine,Enumerable.Range(0,49).Select(i=>Arc(i/48d,-Px(4))).ToArray());
   for(int i=0;i<=40;i++){
    double p=i/40d;bool major=i%10==0;
    var foot=Arc(p);var top=Arc(p,Px(major?11:i%5==0?8:5));
    g.DrawLine(major?ink:fine,foot,top);
    if(major)Type(g,(-120+i*2).ToString(),SmallUi,new Rectangle((int)top.X-Px(20),(int)top.Y-Px(15),Px(40),Px(16)),inkColor,TextFormatFlags.HorizontalCenter);
   }
   PointF needle=Arc(SignalPosition(live?rfNeedleDb:double.NaN),-Px(2));
   using var shadow=new Pen(Color.FromArgb(151,1,11,22),Px(3));
   using var pointer=new Pen(Color.FromArgb(255,245,225),Math.Max(1,Px(1)));
   g.DrawLine(shadow,cx+Px(1),cy+Px(1),needle.X+Px(1),needle.Y+Px(1));
   g.DrawLine(pointer,cx,cy,needle.X,needle.Y);
   using var collar=new SolidBrush(Color.FromArgb(10,23,38));
   g.FillEllipse(collar,cx-Px(7),cy-Px(7),Px(14),Px(14));
   using var hub=new SolidBrush(Color.FromArgb(157,196,211));
   g.FillEllipse(hub,cx-Px(2),cy-Px(2),Px(4),Px(4));
   var reflection=new Rectangle(r.X+Px(2),r.Y+Px(2),r.Width-Px(4),Px(13));
   using(var glare=new LinearGradientBrush(reflection,Color.FromArgb(90,230,248,255),Color.FromArgb(0,200,240,255),LinearGradientMode.Vertical))g.FillRectangle(glare,reflection);
   bool relative=live&&rfRelative&&ReferenceEquals(radio,rfOwner);
   var label=new Rectangle(r.X+Px(3),r.Bottom-Px(19),r.Width-Px(9),Px(16));
   string reading=live&&ReferenceEquals(radio,rfOwner)&&double.IsFinite(rfReadoutDb)?
    $"RF  {rfReadoutDb:0} {(relative?"dB REL":"dBm")}":"RF   —";
   Type(g,reading,SmallUi,label,Color.FromArgb(206,239,255),TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
  }finally{g.Restore(state);}
 }
}
