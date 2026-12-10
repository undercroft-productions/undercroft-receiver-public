using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

partial class ConsoleWindow {
 internal static readonly Color Surface=Color.FromArgb(18,23,26);
 internal static readonly Color ControlInk=Color.FromArgb(27,34,39);
 internal static readonly Color Active=Color.FromArgb(151,240,171);
 internal static readonly Color DialWell=Color.FromArgb(4,13,11);
 internal static readonly Color MeterBlue=Color.FromArgb(117,219,255);
 internal static readonly Color ScopeInk=Color.FromArgb(7,14,24);
 static readonly Color SelectedGlass=Color.FromArgb(19,47,37);

 static readonly Font SmallUi=new("Segoe UI",9);
 static readonly Font BoldUi=new("Segoe UI Semibold",10);
 static readonly Font ReadoutUi=new("Segoe UI Semibold",12);
 static readonly Font CardMeta=new("Segoe UI",8.75f);
 static readonly Font CardTitle=new("Segoe UI Semibold",10.25f);
 static readonly Font RowFreq=new("Consolas",11.25f);
 static readonly Font HeaderCaps=new("Segoe UI Semibold",9f);
 static readonly Font FrequencyFont=new("Segoe UI Semibold",36,FontStyle.Regular);
 static readonly Font[] DialFonts=new[]{FrequencyFont,new Font("Segoe UI Semibold",30),new Font("Segoe UI Semibold",26),new Font("Segoe UI Semibold",22)};

 static GraphicsPath Round(Rectangle r,float radius){
  var p=new GraphicsPath();
  if(r.Width<=0||r.Height<=0)return p;
  radius=Math.Min(radius,Math.Min(r.Width,r.Height)/2f);
  var d=radius*2;
  p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
  p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();
  return p;
 }
 internal static void Rounded(Graphics g,Rectangle r,Color color,int radius=7){
  if(r.Width<2||r.Height<2)return;
  var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
  using var b=new SolidBrush(color);using var p=Round(r,radius);g.FillPath(b,p);g.SmoothingMode=old;
 }
 static void Line(Graphics g,Color c,int x,int y,int x2,int y2){using var p=new Pen(c);g.DrawLine(p,x,y,x2,y2);}
 static void Type(Graphics g,string text,Font f,Rectangle r,Color color,TextFormatFlags flags=0){
  if(r.Width>0&&r.Height>0)TextRenderer.DrawText(g,text,f,r,color,flags|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
 }
 static void MakeList(ListBox list,Action<DrawItemEventArgs> content){
  list.BorderStyle=BorderStyle.None;list.DrawMode=DrawMode.OwnerDrawFixed;
  void MeasureRow(){
   int scaled(int n)=>(int)Math.Ceiling(n*list.DeviceDpi/96d);
   list.ItemHeight=scaled(22)+MeasureUiText(list,CardTitle)+MeasureUiText(list,CardMeta);
  }
  list.HandleCreated+=(_,_)=>{UseDarkChrome(list);MeasureRow();};
  list.DpiChangedAfterParent+=(_,_)=>MeasureRow();
  list.BackColor=Surface;list.ForeColor=Paper;list.HorizontalScrollbar=false;
  list.GotFocus+=(_,_)=>list.Invalidate();
  list.LostFocus+=(_,_)=>list.Invalidate();
  list.DrawItem+=(_,e)=>{
   if(e.Index<0||e.Index>=list.Items.Count)return;
   content(e);
   if(list.Focused&&(e.State&DrawItemState.Focus)!=0){
    var r=Rectangle.Inflate(e.Bounds,-3,-3);
    if(r.Width>0&&r.Height>0)ControlPaint.DrawFocusRectangle(e.Graphics,r,
     SystemInformation.HighContrast?RowInk(e):MeterBlue,RowFill(e));
   }
  };
 }
 static int MeasureUiText(Control c,Font f){using var g=c.CreateGraphics();return TextRenderer.MeasureText(g,"Ag",f,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Height;}
 static bool RowSelected(DrawItemEventArgs e)=>(e.State&DrawItemState.Selected)!=0;
 static Color RowInk(DrawItemEventArgs e)=>SystemInformation.HighContrast?
  (RowSelected(e)?SystemColors.HighlightText:SystemColors.WindowText):Paper;
 static Color RowFill(DrawItemEventArgs e)=>SystemInformation.HighContrast?
  (RowSelected(e)?SystemColors.Highlight:SystemColors.Window):RowSelected(e)?SelectedGlass:Surface;
 static Rectangle StartCard(DrawItemEventArgs e){
  var r=e.Bounds;
  using(var bg=new SolidBrush(SystemInformation.HighContrast?SystemColors.Window:Surface))e.Graphics.FillRectangle(bg,r);
  var item=new Rectangle(r.X+2,r.Y+2,Math.Max(0,r.Width-7),Math.Max(0,r.Height-4));
  if(SystemInformation.HighContrast){
   using var fill=new SolidBrush(RowFill(e));e.Graphics.FillRectangle(fill,item);return item;
  }
  if(RowSelected(e)){
   Rounded(e.Graphics,item,SelectedGlass,10);
   if(item.Width>12&&item.Height>12){
    using var trim=new Pen(Color.FromArgb(79,123,155,134));
    using var outline=Round(Rectangle.Inflate(item,-1,-1),9);
    e.Graphics.DrawPath(trim,outline);
   }
   Rounded(e.Graphics,new Rectangle(item.X+3,item.Y+9,3,Math.Max(4,item.Height-18)),Active,2);
  }else Line(e.Graphics,Color.FromArgb(49,65,71),item.X+9,item.Bottom,item.Right-5,item.Bottom);
  return item;
 }
 static void CardText(DrawItemEventArgs e,Rectangle r,string top,string bottom,int shift=0){
  var g=e.Graphics;
  int px(int v)=>(int)Math.Ceiling(v*g.DpiY/96d);
  int h1=TextRenderer.MeasureText(g,"Ag",CardTitle,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Height;
  int h2=TextRenderer.MeasureText(g,"Ag",CardMeta,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Height;
  int y=r.Y+Math.Max(px(3),(r.Height-h1-h2-px(2))/2);
  Type(g,top,CardTitle,new Rectangle(r.X+px(12)+shift,y,r.Width-px(23)-shift,h1),RowInk(e),TextFormatFlags.VerticalCenter);
  Type(g,bottom,CardMeta,new Rectangle(r.X+px(12)+shift,y+h1+px(2),r.Width-px(23)-shift,h2),SystemInformation.HighContrast?RowInk(e):Dim,TextFormatFlags.VerticalCenter);
 }
 readonly ToolTip details=new(){InitialDelay=400,AutoPopDelay=12000,ReshowDelay=150,ShowAlways=true};
 void DescribeRows(ListBox list,Func<int,string?> lookup){
  int last=-1;
  list.MouseMove+=(_,e)=>{int i=list.IndexFromPoint(e.Location);if(i==last)return;last=i;details.SetToolTip(list,i<0?null:lookup(i));};
  list.MouseLeave+=(_,_)=>last=-1;
 }
 void DesignLists(){
  MakeList(receiverList,e=>{
   if(e.Index>=visibleReceivers.Count)return;var row=visibleReceivers[e.Index];var item=StartCard(e);
   string detail=row.Protocol+"  ·  "+row.Place;
   if(nearby.Checked&&double.IsFinite(row.Distance))detail=row.Protocol+$"  ·  {row.Distance:0} mi  ·  "+row.Place;
   CardText(e,item,(IsPinned(row)?"★ ":"")+row.Name,detail);
  });
  MakeList(scheduleList,e=>{
   if(e.Index>=visibleBroadcasts.Count)return;var row=visibleBroadcasts[e.Index];var item=StartCard(e);var g=e.Graphics;
   int freqWidth=(int)Math.Ceiling(75*g.DpiX/96d);
   Type(g,Format(row.Khz),RowFreq,new Rectangle(item.X+9,item.Y,freqWidth,item.Height),SystemInformation.HighContrast?RowInk(e):Brass,TextFormatFlags.VerticalCenter);
   var time=ListingAt(row);
   string mode=ReceiverSuggestions.Mode(row),language=row.Language switch{"E"=>"English","S"=>"Spanish","P"=>"Portuguese","M"=>"Mandarin","F"=>"French",_=>row.Language};
   var show=time.State==ListingState.ScheduledNow?Programme(row)?.Title:null;
   var title=show is null?row.Name:show+" · "+row.Name;
   CardText(e,item,title,$"{time.Label} · {mode} · {language}",freqWidth);
  });
  MakeList(logList,e=>{
   if(e.Index>=entries.Count)return;var row=entries[e.Index];var item=StartCard(e);
   string name=string.IsNullOrWhiteSpace(row.Note)?"Reception report":row.Note;
   CardText(e,item,name,$"{row.Utc:MM-dd HH:mm}Z  ·  {Format(row.Khz)} {row.Mode}"+(row.Wav is null?"":"  ·  WAV"));
  });
  MakeList(memoryList,e=>{
   if(e.Index>=visibleMemories.Count)return;var row=visibleMemories[e.Index];var item=StartCard(e);
   bool favorite=presets.Any(x=>x.Khz==row.Khz&&x.Mode==row.Mode);
   CardText(e,item,(favorite?"★ ":"")+row.Name,$"{Format(row.Khz)} kHz · {row.Mode} · {PresetSchedule(row)}");
  });
  DescribeRows(receiverList,i=>i<visibleReceivers.Count?$"{visibleReceivers[i].Name}\n{visibleReceivers[i].Place} · {visibleReceivers[i].Protocol}":null);
  DescribeRows(memoryList,i=>i<visibleMemories.Count?$"{visibleMemories[i].Name}\n{Format(visibleMemories[i].Khz)} kHz · {visibleMemories[i].Mode} · {visibleMemories[i].Bank}\n{PresetSchedule(visibleMemories[i])}\n{visibleMemories[i].Note}":null);
  DescribeRows(scheduleList,i=>i<visibleBroadcasts.Count?$"{visibleBroadcasts[i].Name} · {Format(visibleBroadcasts[i].Khz)} kHz\n{ListingAt(visibleBroadcasts[i]).Label} · {visibleBroadcasts[i].Hours} UTC · {visibleBroadcasts[i].Language} · {visibleBroadcasts[i].Target}\nReception and station identity are not confirmed by this schedule.":null);
  DescribeRows(logList,i=>i<entries.Count?entries[i].Note:null);
 }
 static void DesignCombo(ComboBox c){
  c.DrawMode=DrawMode.OwnerDrawFixed;c.IntegralHeight=false;c.DropDownHeight=280;
  void Fit(){c.ItemHeight=MeasureUiText(c,SmallUi)+(int)Math.Ceiling(8*c.DeviceDpi/96d);}
  c.HandleCreated+=(_,_)=>{UseDarkChrome(c);Fit();};
  c.DpiChangedAfterParent+=(_,_)=>Fit();
  c.DropDown+=(_,_)=>{
   using var g=c.CreateGraphics();
   int longest=c.Items.Cast<object>().Select(x=>TextRenderer.MeasureText(g,c.GetItemText(x)??"",SmallUi).Width).DefaultIfEmpty(0).Max();
   c.DropDownWidth=Math.Max(c.Width,Math.Min(Screen.FromControl(c).WorkingArea.Width-16,longest+SystemInformation.VerticalScrollBarWidth+28));
  };
  c.DrawItem+=(_,e)=>{
   var on=(e.State&DrawItemState.Selected)!=0;
   bool contrast=SystemInformation.HighContrast;
   var fill=contrast?(on?SystemColors.Highlight:SystemColors.Window):(on?SelectedGlass:ControlInk);
   var ink=contrast?(on?SystemColors.HighlightText:SystemColors.WindowText):(on?Active:Paper);
   using var b=new SolidBrush(fill);e.Graphics.FillRectangle(b,e.Bounds);
   if(e.Index<0||e.Index>=c.Items.Count)return;
   var r=e.Bounds;r.Inflate(-6,-1);
   Type(e.Graphics,c.GetItemText(c.Items[e.Index])??"",SmallUi,r,ink,TextFormatFlags.VerticalCenter);
   if(contrast&&(e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
  };
 }
 void UpdateBadge(){
  bool live=radio?.IsConnected==true&&!busy;
  masthead.Invalidate();
  monitorDeck.Invalidate();
  if(link is ConsoleButton cb){cb.Primary=radio is null&&!busy;cb.StopAction=radio is not null&&!busy;}
 }
 protected override void OnHandleCreated(EventArgs e){
  base.OnHandleCreated(e);
  if(OperatingSystem.IsWindows()){
   int enabled=1;
   _=DwmSetWindowAttribute(Handle,20,ref enabled,sizeof(int));
  }
 }
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);

 static void UseDarkChrome(Control c){ if(OperatingSystem.IsWindows())_ = SetWindowTheme(c.Handle,SystemInformation.HighContrast?null:"DarkMode_Explorer",null); }
 [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]static extern int SetWindowTheme(IntPtr hwnd,string? appName,string? idList);

 static int ComboCapWidth(int dpi)=>(int)Math.Round(24*dpi/96d);
 // Draw into the closed selector's buffer, not over native pixels after WM_PAINT.
 static void PaintGlassComboCap(Graphics g,Size bounds,int dpi,bool enabled,bool accent,bool expanded){
  int n(int x)=>(int)Math.Round(x*dpi/96d);
  int w=ComboCapWidth(dpi),x=bounds.Width-w,y=bounds.Height/2;
  if(x<1||bounds.Height<8)return;
  var r=new Rectangle(x,1,w,bounds.Height-2);
  using(var glass=new LinearGradientBrush(r,accent?Color.FromArgb(34,67,85):Color.FromArgb(40,54,61),DialWell,LinearGradientMode.Vertical))g.FillRectangle(glass,r);
  Line(g,Color.FromArgb(45,62,68),x,4,x,bounds.Height-5);
  using(var rim=new Pen(accent?Color.FromArgb(77,143,172):Color.FromArgb(62,78,85)))
   g.DrawRectangle(rim,0,0,bounds.Width-1,bounds.Height-1);
  var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
  using var arrow=new Pen(!enabled?Dim:accent?MeterBlue:Active,Math.Max(1f,1.45f*dpi/96f)){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
  int cx=x+w/2;
  int slope=expanded?-1:1;
  g.DrawLines(arrow,new[]{new Point(cx-n(4),y-slope*n(2)),new Point(cx,y+slope*n(2)),new Point(cx+n(4),y-slope*n(2))});
  g.SmoothingMode=old;
 }

 sealed class ConsoleButton : Button {
  bool over,pressed, primary,selected,stopAction;
  [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public bool StopAction{get=>stopAction;set{if(stopAction==value)return;stopAction=value;Invalidate();}}
  [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public bool Selected{get=>selected;set{selected=value;Invalidate();}}
  [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public bool Primary{get=>primary;set{primary=value;Invalidate();}}
  public ConsoleButton(){
   SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
   FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
   Cursor=Cursors.Hand;
  }
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;pressed=false;Invalidate();}
  protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left;Invalidate();}
  protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
  protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
  protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
  protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;g.Clear(Parent?.BackColor??Ink);
   if(Width<4||Height<4)return;
   var r=new Rectangle(0,0,Width-1,Height-1);
   float radius=Math.Min(r.Height*.36f,9f*DeviceDpi/96f);
   var top=!Enabled?Surface:Primary?(pressed?Color.FromArgb(111,179,128):over?Color.FromArgb(211,255,223):Color.FromArgb(180,248,193)):
    Selected?Color.FromArgb(34,67,52):pressed?Color.FromArgb(16,22,25):over?Color.FromArgb(57,72,79):Color.FromArgb(44,57,64);
   var bottom=!Enabled?PanelInk:Primary?(pressed?Color.FromArgb(187,237,193):Color.FromArgb(113,202,136)):
    Selected?Color.FromArgb(15,40,31):pressed?ControlInk:over?Color.FromArgb(25,34,39):Color.FromArgb(21,28,33);
   if(Enabled&&StopAction){
    top=pressed?Color.FromArgb(95,42,34):over?Color.FromArgb(159,70,48):Color.FromArgb(126,59,44);
    bottom=pressed?Color.FromArgb(120,47,37):Color.FromArgb(77,27,23);
   }
   var fg=!Enabled?Dim:StopAction?Color.FromArgb(255,226,203):Primary?Ink:Selected?Active:ForeColor;
   var old=g.SmoothingMode;
   g.SmoothingMode=SmoothingMode.AntiAlias;
   using var shape=Round(r,radius);
   using(var metal=PolishedMetal(r,Enabled))g.FillPath(metal,shape);
   int bevel=Math.Max(1,(int)Math.Round(2*DeviceDpi/96d));
   var cap=Rectangle.Inflate(r,-bevel,-bevel);
   if(pressed)cap.Y++;
   if(cap.Width>1&&cap.Height>1){
    using var inset=Round(cap,Math.Max(1,radius-bevel));
    using var glass=new LinearGradientBrush(cap,top,bottom,LinearGradientMode.Vertical);
    if(Enabled&&!Primary&&!StopAction&&!Selected){
     glass.InterpolationColors=new ColorBlend{Positions=new[]{0f,.48f,.52f,1f},Colors=new[]{
      over?Color.FromArgb(68,78,78):Color.FromArgb(47,54,54),Color.FromArgb(22,28,28),
      Color.FromArgb(14,19,19),Color.FromArgb(24,30,29)}};
    }
    g.FillPath(glass,inset);
   }
   if(Enabled&&!pressed&&(Selected||StopAction)){
    var saved=g.Save();
    try{
     g.SetClip(shape,CombineMode.Intersect);
     EllipseGlow(g,new Rectangle(r.X+r.Width/10,r.Y-r.Height/3,r.Width*4/5,r.Height),StopAction?Color.FromArgb(255,135,92):Active,45);
    }finally{g.Restore(saved);}
   }
   if(r.Width>8&&r.Height>8){
    var rimColor=!Enabled?Color.FromArgb(35,49,55):Primary?Color.FromArgb(179,241,193):
     StopAction?Color.FromArgb(190,102,73):Selected?Color.FromArgb(98,181,129):over?Color.FromArgb(192,209,207):Color.FromArgb(89,99,98);
    using(var rim=new Pen(rimColor))g.DrawPath(rim,shape);
    if(Enabled&&!pressed){
     var inner=Rectangle.Inflate(r,-2,-2);using var reflection=Round(inner,Math.Max(1,radius-2));
     var reflectionCap=new Rectangle(inner.X,inner.Y,inner.Width,Math.Max(2,inner.Height/2));
     var saved=g.Save();
     try{
      g.SetClip(reflectionCap,CombineMode.Intersect);
      using var sheen=new Pen(Color.FromArgb(Primary?103:25,221,245,252));g.DrawPath(sheen,reflection);
     }finally{g.Restore(saved);}
    }
    if(Focused&&ShowFocusCues){
     using var pen=new Pen(Primary?Ink:MeterBlue);
     using var path=Round(Rectangle.Inflate(r,-3,-3),Math.Max(1,radius-3));
     g.DrawPath(pen,path);
    }
   }
   g.SmoothingMode=old;
   Type(g,Text,Font,r,fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
  }
 }
}
