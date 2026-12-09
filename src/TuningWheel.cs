using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 sealed class TuningWheel : Control {
  int dragX,wheelRemainder;
  float angle=-33;
  bool drag,hover;
  internal event Action<int>? Stepped;
  public TuningWheel(){
   SetStyle(ControlStyles.Selectable|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
   TabStop=true;Cursor=Cursors.Hand;BackColor=PanelInk;
   AccessibleName="Tuning wheel";AccessibleDescription="Drag left or right, use the mouse wheel, or press arrow keys to tune.";
  }
  internal void RaiseTestKey(KeyEventArgs key)=>OnKeyDown(key);
  internal void SetPosition(int percent){angle=-134+Math.Clamp(percent,0,100)*2.68f;Invalidate();}
  void Turn(int count){
   if(!Enabled||count==0)return;
   angle=(angle+count*12)%360;Stepped?.Invoke(count);Invalidate();
  }
  protected override bool IsInputKey(Keys key)=>(key&Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down||base.IsInputKey(key);
  protected override void OnKeyDown(KeyEventArgs e){
   if(e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down){
    Turn((e.KeyCode is Keys.Left or Keys.Down?-1:1)*(e.Shift?10:1));e.Handled=true;e.SuppressKeyPress=true;
   }
   base.OnKeyDown(e);
  }
  protected override void OnMouseDown(MouseEventArgs e){
   base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;Focus();Capture=true;drag=true;dragX=e.X;Invalidate();
  }
  protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left){drag=false;Capture=false;Invalidate();}}
  protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture){drag=false;Invalidate();}}
  protected override void OnMouseMove(MouseEventArgs e){
   base.OnMouseMove(e);if(!drag)return;
   int step=Math.Max(5,8*DeviceDpi/96),delta=(e.X-dragX)/step;
   if(delta!=0){dragX+=delta*step;Turn(Math.Clamp(delta,-24,24));}
  }
  protected override void OnMouseWheel(MouseEventArgs e){
   base.OnMouseWheel(e);wheelRemainder+=e.Delta;
   int notches=wheelRemainder/120;wheelRemainder%=120;Turn(notches);
  }
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
  protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
  protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
  protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;g.Clear(BackColor);
   int px(int v)=>Math.Max(1,(int)Math.Round(v*DeviceDpi/96.0));
   int d=Math.Min(Width,Height)-2*px(3);if(d<px(39))return;
   g.SmoothingMode=SmoothingMode.AntiAlias;
   var r=new Rectangle((Width-d)/2,(Height-d)/2,d,d);
   using var shadow=new SolidBrush(Color.FromArgb(225,6,8,9));g.FillEllipse(shadow,r.X-px(1),r.Y+px(2),d+px(2),d);
   using(var ring=new LinearGradientBrush(r,Color.LightGray,Color.Gray,LinearGradientMode.Vertical){
    InterpolationColors=new ColorBlend{Positions=new[]{0f,.14f,.35f,.54f,.80f,1f},Colors=new[]{
     Color.FromArgb(241,245,245),Color.FromArgb(108,121,126),Color.FromArgb(187,200,203),
     Color.FromArgb(53,64,69),Color.FromArgb(32,39,42),Color.FromArgb(127,146,150)}}})g.FillEllipse(ring,r);
   var knurl=Rectangle.Inflate(r,-px(3),-px(3));
   using var grip=new SolidBrush(Color.FromArgb(16,23,26));g.FillEllipse(grip,knurl);
   float cx=r.X+d/2f,cy=r.Y+d/2f,outer=d/2f-px(4);
   PointF Point(double a,float radius)=>new(cx+(float)Math.Cos(a)*radius,cy+(float)Math.Sin(a)*radius);
   using var cut=new Pen(Color.FromArgb(172,185,186),Math.Max(1,px(1)));
   using var dark=new Pen(Color.FromArgb(5,10,13),Math.Max(1,px(1)));
   for(int i=0;i<46;i++){
    var a=i*Math.PI/23+angle*Math.PI/180;
    g.DrawLine(i%3==0?cut:dark,Point(a,outer-px(4)),Point(a,outer));
   }
   var cap=Rectangle.Inflate(r,-px(9),-px(9));
   using(var face=new LinearGradientBrush(cap,Color.FromArgb(45,54,59),Color.FromArgb(10,16,19),LinearGradientMode.ForwardDiagonal))
    g.FillEllipse(face,cap);
   using(var bezel=new Pen(Color.FromArgb(108,124,130)))g.DrawEllipse(bezel,cap);
   // Individual fine rings give the cap a machined finish.
   using var rings=new Pen(Color.FromArgb(38,163,183,189));
   for(int i=px(2);i<cap.Width/2-px(4);i+=px(2))g.DrawEllipse(rings,Rectangle.Inflate(cap,-i,-i));
   using var mark=new Pen(Enabled?Active:Dim,px(2)){StartCap=LineCap.Round,EndCap=LineCap.Round};
   var needleAngle=angle*Math.PI/180;
   g.DrawLine(mark,Point(needleAngle,outer-px(15)),Point(needleAngle,outer-px(6)));
   if(hover||Focused){
    using var focus=new Pen(Color.FromArgb(Focused?200:100,MeterBlue),px(1));
    g.DrawEllipse(focus,Rectangle.Inflate(r,px(2),px(2)));
   }
  }
 }
}
