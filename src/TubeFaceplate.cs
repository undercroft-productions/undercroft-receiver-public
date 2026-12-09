using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 static readonly Color LegendGreen=Color.FromArgb(143,214,148);
 static LinearGradientBrush PolishedMetal(Rectangle r,bool lit=true){
  return new LinearGradientBrush(r,Color.Silver,Color.Gray,LinearGradientMode.Vertical){
   InterpolationColors=new ColorBlend{
    Positions=new[]{0f,.10f,.33f,.50f,.73f,.91f,1f},
    Colors=lit?new[]{Color.FromArgb(220,227,226),Color.FromArgb(143,150,151),Color.FromArgb(58,64,65),Color.FromArgb(21,25,27),Color.FromArgb(77,85,87),Color.FromArgb(170,177,173),Color.FromArgb(60,66,65)}:
     new[]{Color.FromArgb(76,84,85),Color.FromArgb(56,63,65),Color.FromArgb(41,46,48),Color.FromArgb(22,25,27),Color.FromArgb(34,39,40),Color.FromArgb(66,73,73),Color.FromArgb(40,45,45)}
   }};
 }
 Rectangle TubeWindow{
  get{
   // Keep the window away from the wordmark and above the weather/settings row.
   int free=SignalWindow.Left-Px(414);
   if(free<Px(100))return new Rectangle(masthead.ClientSize.Width-Px(172),Px(55),Px(145),Px(36));
   int width=Math.Min(Px(192),free);
   return new Rectangle(SignalWindow.Left-Px(15)-width,Px(15),width,Px(46));
  }
 }
 void DrawTubeWindow(Graphics g,Rectangle bay,bool live){
  if(bay.IsEmpty)return;
  var state=g.Save();
  try{
   g.SmoothingMode=SmoothingMode.AntiAlias;
   var recess=Rectangle.Inflate(bay,Px(3),Px(3));
   using(var lip=Round(recess,Px(5)))
   using(var steel=PolishedMetal(recess))g.FillPath(steel,lip);
   using var window=Round(bay,Px(3));
   using(var backing=new SolidBrush(Color.FromArgb(2,8,5)))g.FillPath(backing,window);
   g.SetClip(window,CombineMode.Intersect);
   EllipseGlow(g,new Rectangle(bay.X,bay.Y+bay.Height/3,bay.Width,bay.Height),Color.FromArgb(27,157,48),live?106:64);
   int slot=bay.Width/4;
   for(int i=0;i<4;i++){
    var body=new Rectangle(bay.Left+i*slot+Px(5),bay.Top+Px(4),slot-Px(10),bay.Height-Px(8));
    if(body.Width<Px(9))continue;
    var socket=new Rectangle(body.X-Px(1),body.Bottom-Px(7),body.Width+Px(2),Px(7));
    Rounded(g,socket,Color.FromArgb(30,45,33),Px(2));
    using var bulb=Round(body,Px(6));
    using(var glass=new LinearGradientBrush(body,Color.FromArgb(46,75,58),Color.FromArgb(7,18,12),LinearGradientMode.Horizontal){
     InterpolationColors=new ColorBlend{Positions=new[]{0f,.16f,.46f,.73f,1f},Colors=new[]{
      Color.FromArgb(58,90,73),Color.FromArgb(22,48,33),Color.FromArgb(6,14,9),Color.FromArgb(26,50,34),Color.FromArgb(68,93,79)}}})
     g.FillPath(glass,bulb);
    var tubeState=g.Save();
    g.SetClip(bulb,CombineMode.Intersect);
    EllipseGlow(g,new Rectangle(body.X-Px(1),body.Y+Px(9),body.Width+Px(2),body.Height),Color.FromArgb(55,255,59),live?224:153);
    int x=body.Left+body.Width/2;
    Line(g,Color.FromArgb(128,130,168,144),body.Left+Px(4),body.Top+Px(4),body.Left+Px(4),body.Bottom-Px(8));
    Line(g,Color.FromArgb(118,116,148,125),body.Right-Px(4),body.Top+Px(6),body.Right-Px(4),body.Bottom-Px(7));
    using(var cage=new Pen(Color.FromArgb(174,174,220,150))){
     g.DrawRectangle(cage,x-Px(4),body.Y+Px(8),Px(8),body.Height-Px(15));
     for(int y=body.Y+Px(11);y<body.Bottom-Px(7);y+=Px(4))g.DrawLine(cage,x-Px(4),y,x+Px(4),y);
    }
    using(var filament=new Pen(Color.FromArgb(240,196,255,117),Math.Max(1,1.1f*DeviceDpi/96)))
     g.DrawLines(filament,new[]{new Point(x-Px(3),body.Bottom-Px(6)),new Point(x,body.Y+Px(12)),new Point(x+Px(3),body.Bottom-Px(6))});
    g.Restore(tubeState);
    using var edge=new Pen(Color.FromArgb(128,124,167,137));g.DrawPath(edge,bulb);
   }
   using var sheen=new LinearGradientBrush(bay,Color.FromArgb(64,186,217,203),Color.Transparent,LinearGradientMode.Vertical);
   g.FillRectangle(sheen,bay.X,bay.Y,bay.Width,Math.Max(1,bay.Height/3));
  }finally{g.Restore(state);}
 }
}
