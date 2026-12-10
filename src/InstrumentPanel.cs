using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

partial class ConsoleWindow {
 static readonly Font NameplateType=new("Georgia",27,FontStyle.Bold);
 static readonly Font NameplateSmall=new("Georgia",21,FontStyle.Bold);
 static readonly Font PlateType=new("Bahnschrift SemiCondensed",10,FontStyle.Bold);
 static readonly Font DialMono=new("Consolas",35,FontStyle.Bold);
 static readonly Font[] InstrumentDigits={DialMono,new("Consolas",30,FontStyle.Bold),new("Consolas",26,FontStyle.Bold),new("Consolas",22,FontStyle.Bold),new("Consolas",18,FontStyle.Bold),new("Consolas",15,FontStyle.Bold),new("Consolas",12,FontStyle.Bold),new("Consolas",10,FontStyle.Bold)};
 sealed class InstrumentGlass : Panel {public InstrumentGlass(){DoubleBuffered=true;ResizeRedraw=true;}}
 readonly Button listeningSetupsButton=ButtonFor("Setups");
 readonly TuningWheel tuningWheel=new(),audioWheel=new();
 readonly Panel audioRail=new InstrumentGlass();
 readonly Panel masthead=new InstrumentGlass(), tuneDeck=new InstrumentGlass(),sourceDeck=new InstrumentGlass(),memoryDeck=new InstrumentGlass(),monitorDeck=new InstrumentGlass(),footerDeck=new InstrumentGlass();
 TableLayoutPanel? chassis,tuningSplit;
 bool fittingInstrument;
 int? layoutTestDpi;
 const int SourcePickerY=29, SourcePickerH=35;
 const int SourceStatusY=68, SourceStatusH=19;
 const int SourceCaptionY=91, SourceCaptionH=16;
 const int SourceInputY=110, SourceInputH=34;
 const int DeckActionsY=150, DeckActionsH=35;
 static readonly int[] ChassisRows={122,202,55,0,57};
 // The main controls reflow only when the bay settles, never on a slide tick.
 int DockedConsoleWidth=>chassis is null?0:Math.Max(0,chassis.ClientSize.Width-chassis.Padding.Horizontal-nominalBayWidth);
 int SettledControlWidth=>chassis is null?0:settledControlsWide?
  Math.Max(0,chassis.ClientSize.Width-chassis.Padding.Horizontal):DockedConsoleWidth;
 int SourceRowWidth=>Math.Min(sourceDeck.ClientSize.Width,
  Math.Max(0,SettledControlWidth-(int)(tuningSplit?.ColumnStyles[0].Width??0)-sourceDeck.Margin.Horizontal));
 Rectangle SourceCaptionBounds=>new(Px(13),Px(SourceCaptionY),Math.Max(1,SourceRowWidth-Px(26)),Px(SourceCaptionH));
 string SourceCaption=>custom.Visible?"MANUAL ADDRESS":profile.Visible?"RECEIVER PROFILE":"SPECTRUM VIEW   /   BANDWIDTH AND ZOOM";
 readonly Dictionary<Panel,(Action arrange,Control[] children)> instruments=new();

 void BuildInstrument(Button go){
  var layout=new ReceiverChassis{Dock=DockStyle.Fill,ColumnCount=2,RowCount=5,Padding=new Padding(22,10,22,8),BackColor=Ink};
  chassis=layout;
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,352));
  foreach(var h in ChassisRows.Take(3))layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,57));
  Controls.Add(layout);

  masthead.Dock=DockStyle.Fill;masthead.Margin=Padding.Empty;
  masthead.BackColor=PanelInk;
  masthead.AccessibleName="Undercroft Receiver, local weather, and RF signal meter";
  deskSettingsButton.AutoSize=false;deskSettingsButton.MinimumSize=Size.Empty;deskSettingsButton.Font=SmallUi;
  deskSettingsButton.Click+=(_,_)=>ShowDeskSettings();details.SetToolTip(deskSettingsButton,"Settings (Ctrl+,)");
  listeningSetupsButton.AutoSize=false;listeningSetupsButton.MinimumSize=Size.Empty;listeningSetupsButton.Font=SmallUi;
  listeningSetupsButton.AccessibleName="Saved listening setups";
  listeningSetupsButton.Click+=(_,_)=>ShowListeningSetups();details.SetToolTip(listeningSetupsButton,"Saved listening setups (Ctrl+Shift+L)");
  weatherReadout.BackColor=Color.Transparent;weatherReadout.ForeColor=MeterBlue;
  weatherReadout.Font=BoldUi;weatherReadout.TextAlign=ContentAlignment.MiddleLeft;
  masthead.Controls.Add(weatherReadout);masthead.Controls.Add(deskSettingsButton);masthead.Controls.Add(listeningSetupsButton);
  masthead.Paint+=(_,e)=>DrawMasthead(e.Graphics);
  InitializeRfMeter();
  masthead.Resize+=(_,_)=>{FitMasthead();masthead.Invalidate();};
  layout.Controls.Add(masthead,0,0);layout.SetColumnSpan(masthead,2);

  Style(receiver,265,"Favorite receivers");receiver.DropDownWidth=420;
  receiver.FormattingEnabled=true;
  receiver.Format+=(_,e)=>{if(e.ListItem is ReceiverEntry rx)e.Value=ShortReceiverName(rx);};
  Style(custom,220,"Receiver URL");custom.Text=Addresses[0];custom.Font=SmallUi;custom.BorderStyle=BorderStyle.FixedSingle;
  custom.TextChanged+=(_,_)=>details.SetToolTip(custom,
   ReceiverCapabilities.TryAddress(Protocol,custom.Text,out var endpoint)?endpoint.AbsoluteUri:"Receiver base address (no credentials or query parameters).");
  Style(mode,83,"Demodulation mode");mode.Items.AddRange(new object[]{"AM","USB","LSB","CW","NFM","WFM"});
  Style(favorites,230,"Frequency favorites");
  Style(dial,220,"Frequency in kHz");dial.ForeColor=Active;dial.BackColor=DialWell;
  dial.BorderStyle=BorderStyle.None;dial.Multiline=false;dial.AutoSize=false;dial.Font=DialMono;
  InitWorkspace();
  BuildSignalDesk();
  libraryBay.Margin=new Padding(10,0,3,4);Controls.Add(libraryBay);libraryBay.BringToFront();

  var decks=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,8),BackColor=PanelInk};
  tuningSplit=decks;
  decks.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,300));decks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  decks.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  tuneDeck.Margin=new Padding(0,0,3,0);sourceDeck.Margin=new Padding(3,0,0,0);
  decks.Controls.Add(tuneDeck,0,0);decks.Controls.Add(sourceDeck,1,0);layout.Controls.Add(decks,0,1);

  var ab=ButtonFor("A/B",SwapDial);
  var less=ButtonFor("−",()=>Nudge(-1));
  var more=ButtonFor("+",()=>Nudge(1));
  var prior=ButtonFor("Previous RX",async()=>await SwapReceiver());
  var info=ButtonFor("Info",ShowReceiverInfo);info.AccessibleName="Full receiver information";
  var zoomOut=ButtonFor("−",()=>Zoom(-1));zoomOut.AccessibleName="Zoom out";
  var zoomIn=ButtonFor("+",()=>Zoom(1));zoomIn.AccessibleName="Zoom in";
  var mute=ButtonFor("Mute",()=>{if(volume.Value>0){lastVolume=volume.Value;volume.Value=0;}else volume.Value=lastVolume;});
  var tapes=ButtonFor("Airchecks",OpenTapes);
  less.AccessibleName="Tune down";more.AccessibleName="Tune up";
  foreach(var b in new[]{less,more,zoomOut,zoomIn})details.SetToolTip(b,b.AccessibleName);

  details.SetToolTip(tuningWheel,"Tuning: drag left/right or scroll. Arrow keys when focused.");
  tuningWheel.Stepped+=steps=>Tune(tuned+steps*(activeMode=="AM"?1:0.1),false);
  Install(tuneDeck,()=>{
   int w=tuneDeck.ClientSize.Width;
   Set(dial,Px(22),Px(33),Math.Max(1,w-Px(164)),Px(49));FitDigits();
   Set(tuningWheel,w-Px(84),Px(24),Px(72),Px(72));
   RowOf(tuneDeck,DeckActionsY,DeckActionsH,(go,62),(mode,0),(ab,41),(less,33),(more,33));
  },dial,go,mode,ab,less,more,tuningWheel);
  tuneDeck.Paint+=(_,e)=>{
   var g=e.Graphics;DrawPlate(g,tuneDeck,"01","FREQUENCY  /  MODE");
   var r=new Rectangle(Px(12),Px(29),tuneDeck.Width-Px(97),Px(56));
   if(r.Width>Px(22)){
    EllipseGlow(g,Rectangle.Inflate(r,Px(28),Px(17)),Color.FromArgb(61,153,75),57);
    RectGlow(g,r,Active,5,8);
    Rounded(g,r,DialWell,Px(5));
    EllipseGlow(g,new Rectangle(r.X+Px(2),r.Y+Px(5),Math.Min(r.Width-Px(4),Px(310)),r.Height-Px(10)),Active,34);
    using var edge=Round(r,Px(8));
    using var pen=new Pen(Color.FromArgb(104,Active));g.DrawPath(pen,edge);
    Line(g,Color.FromArgb(78,Active),r.Left+Px(8),r.Top+Px(2),r.Right-Px(8),r.Top+Px(2));
   }
   Plate(g,"kHz",ReadoutUi,new Rectangle(tuneDeck.Width-Px(138),Px(31),Px(40),Px(52)),Active);
   DrawCalibration(g,tuneDeck.Width);
  };
  dial.TextChanged+=(_,_)=>FitDigits();

  receiverStatus.Font=SmallUi;receiverStatus.BackColor=PanelInk;
  receiverStatus.DetailsRequested+=ShowReceiverInfo;
  Activated+=(_,_)=>receiverStatus.RefreshMotion();
  Deactivate+=(_,_)=>receiverStatus.RefreshMotion();
  Resize+=(_,_)=>receiverStatus.RefreshMotion();
  foreach(var resizeCombo in new[]{receiver,favorites,profile,bandwidth})
   resizeCombo.DropDownClosed+=(_,_)=>BeginInvoke(()=>{if(!IsDisposed&&!drawerTimer.Enabled&&deskLayoutDeferred)CommitSettledDeskLayout();});
  Install(sourceDeck,()=>{
   RowWithin(sourceDeck,SourceRowWidth,SourcePickerY,SourcePickerH,(receiver,0));
   RowWithin(sourceDeck,SourceRowWidth,SourceStatusY,SourceStatusH,(receiverStatus,0));
   RowWithin(sourceDeck,SourceRowWidth,DeckActionsY,DeckActionsH,(link,130),(prior,92),(info,54));
   if(custom.Visible)RowWithin(sourceDeck,SourceRowWidth,SourceInputY,SourceInputH,(custom,0));
   else if(profile.Visible)RowWithin(sourceDeck,SourceRowWidth,SourceInputY,SourceInputH,(profile,0));
   else RowWithin(sourceDeck,SourceRowWidth,SourceInputY,SourceInputH,(bandwidth,0),(zoomOut,39),(zoomIn,39));
  },receiver,receiverStatus,link,prior,info,custom,profile,bandwidth,zoomOut,zoomIn);
  // Profile and URL use their own line; spectrum view controls stay usable in a second position.
  void RouteChanged(){
   bool variable=custom.Visible||profile.Visible;
   foreach(Control c in new Control[]{bandwidth,zoomOut,zoomIn}){
    var dest=variable?memoryDeck:sourceDeck;
    if(c.Parent!=dest){c.Parent=dest;c.TabIndex=5;}
   }
   FitInstrument();sourceDeck.Invalidate();memoryDeck.Invalidate();
  }
  sourceDeck.Paint+=(_,e)=>{
   var g=e.Graphics;DrawPlate(g,sourceDeck,"02","RECEIVER  /  INPUT");
   Plate(g,SourceCaption,HeaderCaps,SourceCaptionBounds,Active);
  };
  memoryDeck.Margin=new Padding(0,0,0,8);
  layout.Controls.Add(memoryDeck,0,2);
  Install(memoryDeck,()=>{
   if(bandwidth.Parent==memoryDeck)RowWithin(memoryDeck,SettledControlWidth,8,34,(favorites,0),(save,93),(remove,78),(scanButton,116),(bandwidth,settledControlsWide?123:97),(zoomOut,34),(zoomIn,34));
   else RowWithin(memoryDeck,SettledControlWidth,8,34,(favorites,0),(save,105),(remove,82),(scanButton,126));
  },favorites,save,remove,scanButton);
  memoryDeck.Paint+=(_,e)=>DrawInset(e.Graphics,memoryDeck);

  spectrum.Dock=DockStyle.Fill;spectrum.Margin=new Padding(0,0,0,7);layout.Controls.Add(spectrum,0,3);
  monitorDeck.Margin=new Padding(0,0,0,4);layout.Controls.Add(monitorDeck,0,4);
  volume.Visible=false;monitorDeck.Controls.Add(volume);
  audioWheel.AccessibleName="Audio volume dial";
  audioWheel.AccessibleDescription="Drag left or right, scroll, or use the arrow keys to adjust volume.";
  details.SetToolTip(audioWheel,"Volume: drag left/right or scroll. Arrow keys when focused.");
  audioWheel.Stepped+=steps=>volume.Value=Math.Clamp(volume.Value+steps*4,0,100);
  volume.ValueChanged+=(_,_)=>{audioWheel.SetPosition(volume.Value);audioRail.Invalidate();};
  audioRail.BackColor=PanelInk;
  audioRail.Controls.Add(audioWheel);
  audioRail.Paint+=(_,e)=>{
   Plate(e.Graphics,"VOLUME",SmallUi,new Rectangle(Px(53),Px(6),Px(53),Px(17)),LegendGreen);
   Plate(e.Graphics,$"{volume.Value:00}",PlateType,new Rectangle(Px(54),Px(24),Px(46),Px(17)),Active);
  };
  Install(monitorDeck,()=>{
   RowOf(monitorDeck,9,34,(audioRail,110),(mute,54),(rec,104),(tapes,74),(deskLibrary,82),(deskMorse,82),(deskImages,82));
   Set(audioRail,audioRail.Left,Px(1),Px(110),Px(51));
   Set(audioWheel,0,Px(1),Px(49),Px(49));
  },audioRail,mute,rec,tapes,deskLibrary,deskMorse,deskImages);
  monitorDeck.Paint+=(_,e)=>DrawMonitor(e.Graphics);

  footerDeck.BackColor=Ink;footerDeck.Dock=DockStyle.Bottom;footerDeck.Height=Px(40);
  footerDeck.AccessibleName="Connection status and settings";
  footerDeck.Paint+=(_,e)=>DrawFooter(e.Graphics);
  status.TextChanged+=(_,_)=>{footerDeck.AccessibleDescription=status.Text;footerDeck.Invalidate();};
  clock.TextChanged+=(_,_)=>footerDeck.Invalidate();
  Controls.Add(footerDeck);
  ClientSizeChanged+=(_,_)=>FitInstrument();
  layout.SizeChanged+=(_,_)=>FitInstrument();
  layout.DpiChangedAfterParent+=(_,_)=>FitInstrument();
  Shown+=(_,_)=>RouteChanged();
  custom.VisibleChanged+=(_,_)=>RouteChanged();
  profile.VisibleChanged+=(_,_)=>RouteChanged();
  DpiChanged+=(_,_)=>BeginInvoke(()=>{RouteChanged();masthead.Invalidate();});
  audioWheel.SetPosition(volume.Value);
 }

 void Install(Panel panel,Action arrange,params Control[] children){
  panel.BackColor=PanelInk;panel.Dock=DockStyle.Fill;
  foreach(var c in children){c.Margin=Padding.Empty;c.Dock=DockStyle.None;if(c is Button b){b.AutoSize=false;b.MinimumSize=Size.Empty;b.Padding=Padding.Empty;}panel.Controls.Add(c);}
  instruments[panel]=(arrange,children);
  panel.SizeChanged+=(_,_)=>{arrange();panel.Invalidate();};
 }
 void FitInstrument(){
  if(chassis is null||fittingInstrument)return;
  fittingInstrument=true;
  try{
   chassis.SuspendLayout();
   try{
    var padding=new Padding(Px(22),Px(10),Px(22),Px(8));
    if(chassis.Padding!=padding)chassis.Padding=padding;
    int target=Math.Clamp((int)(chassis.ClientSize.Width*.285),Px(350),Px(560));
    nominalBayWidth=target;
    if(tuningSplit is not null){
     int tuneWidth=Math.Max(Px(280),(int)Math.Round((chassis.ClientSize.Width-padding.Horizontal-target)*.47));
     if(tuningSplit.ColumnStyles[0].Width!=tuneWidth)tuningSplit.ColumnStyles[0].Width=tuneWidth;
    }
    for(int i=0;i<ChassisRows.Length;i++){
     if(ChassisRows[i]==0)continue;
     float want=Px(ChassisRows[i]);
     if(chassis.RowStyles[i].Height!=want)chassis.RowStyles[i].Height=want;
    }
    LayoutDeskWidth();
   }finally{chassis.ResumeLayout(true);}
   PlaceDeskFaces();
   foreach(var (arrange,_) in instruments.Values)arrange();
   int fh=Px(40);
   if(footerDeck.Height!=fh)footerDeck.Height=fh;
   FitMasthead();
   footerDeck.Invalidate();
   foreach(var fit in fitLibraryPages)fit();
  }finally{fittingInstrument=false;}
 }
 static void Set(Control c,int x,int y,int w,int h){
  if(w<=0||h<=0)return;
  if(c is ComboBox box){int natural=box.PreferredHeight;y+=Math.Max(0,(h-natural)/2);h=natural;}
  else if(c is TextBox input&&input.AutoSize){int natural=input.PreferredHeight;y+=Math.Max(0,(h-natural)/2);h=natural;}
  var next=new Rectangle(x,y,w,h);
  var old=c.Bounds;
  if(old==next)return;
  c.Bounds=next;
  if(c is ComboBox&&c.Visible&&!next.Contains(old))c.Parent?.Invalidate(old);
 }
 void RowOf(Panel p,int top,int height,params (Control item,int width)[] items)=>RowWithin(p,p.ClientSize.Width,top,height,items);
 void RowWithin(Panel p,int rowWidth,int top,int height,params (Control item,int width)[] items){
  int x=Px(12),gap=Px(6),h=Px(height),y=Px(top);
  int free=(Math.Min(rowWidth,p.ClientSize.Width)-2*x-gap*(items.Length-1)-items.Where(v=>v.width!=0).Sum(v=>Px(v.width)))/Math.Max(1,items.Count(v=>v.width==0));
  foreach(var (item,width) in items){
   if(item.Parent!=p)continue;
   int w=width==0?Math.Max(1,free):Px(width);
   Set(item,x,y,w,h);x+=w+gap;
  }
 }
 void FitDigits(){
  if(dial.ClientSize.Width<1||dial.ClientSize.Height<1)return;
  using var g=dial.CreateGraphics();
  const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
  string value=dial.Text.Length>0?dial.Text:"00000";
  var fitted=InstrumentDigits.FirstOrDefault(f=>{
   var m=TextRenderer.MeasureText(g,value,f,Size.Empty,flags);
   return m.Width<=dial.ClientSize.Width-Px(7)&&m.Height<=dial.ClientSize.Height;
  })??InstrumentDigits[^1];
  if(!ReferenceEquals(fitted,dial.Font))dial.Font=fitted;
 }

 const TextFormatFlags PlateFlags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
 static bool Fits(Graphics g,string value,Font font,Rectangle r){
  var size=TextRenderer.MeasureText(g,value,font,Size.Empty,PlateFlags);
  return r.Left>=0&&r.Top>=0&&r.Width>=size.Width&&r.Height>=size.Height;
 }
 static void Plate(Graphics g,string value,Font font,Rectangle r,Color ink)=>Type(g,value,font,r,ink,TextFormatFlags.VerticalCenter);
 Rectangle SignalWindow {
  get {
   int w=masthead.ClientSize.Width;
   int width=Math.Clamp((int)(w*.30),Px(210),Px(420));
   return new Rectangle(w-Px(205)-width,Px(14),width,Px(84));
  }
 }
 Rectangle MastTitle=>new(Px(75),Px(15),Math.Max(1,Math.Min(SignalWindow.Left,TubeWindow.Left)-Px(87)),Px(44));
 const string MastTitleText="Undercroft Receiver";
 void FitMasthead(){
  int x=Px(77),buttonX=Math.Max(Px(195),SignalWindow.Left-Px(111));
  Set(deskSettingsButton,buttonX,Px(69),Px(96),Px(30));
  int setupsX=buttonX-Px(89);
  Set(listeningSetupsButton,setupsX,Px(69),Px(80),Px(30));
  Set(weatherReadout,x,Px(64),Math.Max(1,setupsX-x-Px(9)),Px(38));
 }
 Font MastFont(Graphics g)=>Fits(g,MastTitleText,NameplateType,MastTitle)?NameplateType:NameplateSmall;
 void DrawMasthead(Graphics g){
  int w=masthead.Width,h=masthead.Height;
  if(w<Px(400)||h<Px(40))return;
  GlassFace(g,new Rectangle(1,0,w-2,h-Px(5)),true,Px(9));
  EllipseGlow(g,new Rectangle(Px(27),-Px(13),Math.Min(Px(550),SignalWindow.Left-Px(25)),Px(129)),Color.FromArgb(56,161,104),55);
  if(Icon is not null)g.DrawIcon(Icon,new Rectangle(Px(17),Px(24),Px(45),Px(45)));
  var mastColor=Color.FromArgb(155,247,151);
  var title=MastTitle;
  Plate(g,MastTitleText,MastFont(g),new Rectangle(title.X+1,title.Y+1,title.Width,title.Height),Color.FromArgb(28,97,55));
  Plate(g,MastTitleText,MastFont(g),title,mastColor);
  Plate(g,"U R - 0 1   /   S H O R T W A V E   T U N E R",SmallUi,new Rectangle(Px(77),Px(103),Math.Max(1,SignalWindow.Left-Px(95)),Px(15)),LegendGreen);
  bool live=radio?.IsConnected==true&&!busy;
  DrawTubeWindow(g,TubeWindow,live);
  var plaque=new Rectangle(w-Px(172),Px(18),Px(145),Px(31));
  DrawOnAirPlaque(g,plaque,live);
  bool compact=TubeWindow.Left>=SignalWindow.Right;
  var badge=new Rectangle(plaque.X,Px(compact?96:64),plaque.Width,Px(compact?21:27));
  Rounded(g,badge,Color.FromArgb(12,21,20),Px(9));
  var lamp=new Rectangle(badge.X+Px(10),badge.Y+(badge.Height-Px(7))/2,Px(7),Px(7));
  if(live)EllipseGlow(g,Rectangle.Inflate(lamp,Px(8),Px(8)),Active,155);
  using var led=new SolidBrush(live?Active:busy?Brass:Dim);
  g.FillEllipse(led,lamp);
  Plate(g,busy?(disconnecting?"STOPPING":"CONNECTING"):live?"RECEIVING":"STANDBY",PlateType,new Rectangle(badge.X+Px(27),badge.Y,badge.Width-Px(31),badge.Height),live?Active:Paper);
  DrawSignalMeter(g,SignalWindow,live);
 }
 static double SignalPosition(double dbm)=>double.IsFinite(dbm)?Math.Clamp((dbm+120)/80,0,1):0;
 void RectGlow(Graphics g,Rectangle r,Color color,int radius,int reach){
  for(int spread=reach;spread>=2;spread-=2)
   Rounded(g,Rectangle.Inflate(r,Px(spread),Px(spread)),Color.FromArgb(5+(reach-spread)*2,color),Px(radius+spread));
 }
 static void EllipseGlow(Graphics g,Rectangle r,Color color,int strength){
  if(r.Width<2||r.Height<2)return;
  using var path=new GraphicsPath();path.AddEllipse(r);
  using var glow=new PathGradientBrush(path){CenterColor=Color.FromArgb(strength,color),SurroundColors=new[]{Color.FromArgb(0,color)}};
  g.FillEllipse(glow,r);
 }
 void DrawOnAirPlaque(Graphics g,Rectangle r,bool live){
  if(r.Width<16||r.Height<10)return;
  var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
  if(live){
   RectGlow(g,r,Color.FromArgb(255,74,35),5,14);
   EllipseGlow(g,Rectangle.Inflate(r,Px(23),Px(13)),Color.FromArgb(255,97,43),205);
  }
  Rounded(g,Rectangle.Inflate(r,Px(3),Px(3)),Color.FromArgb(79,34,25),Px(7));
  using var outline=Round(r,Px(5));
  using var glass=new LinearGradientBrush(r,live?Color.FromArgb(198,58,35):Color.FromArgb(68,34,28),live?Color.FromArgb(98,18,16):Color.FromArgb(29,15,15),LinearGradientMode.Vertical);
  g.FillPath(glass,outline);
  using var rim=new Pen(live?Color.FromArgb(166,255,168,110):Color.FromArgb(125,135,87,68));g.DrawPath(rim,outline);
  var shine=new Rectangle(r.X+Px(2),r.Y+Px(2),r.Width-Px(4),r.Height/2);
  using(var reflect=new LinearGradientBrush(shine,Color.FromArgb(live?118:35,255,201,152),Color.FromArgb(0,255,186,125),LinearGradientMode.Vertical)){
   using var lens=Round(shine,Px(3));g.FillPath(reflect,lens);
  }
  g.SmoothingMode=old;
  Type(g,"O N  A I R",PlateType,r,live?Color.FromArgb(255,241,211):Color.FromArgb(192,142,128),
   TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
 }
 void DrawCalibration(Graphics g,int width){
  int x=Px(13),end=width-Px(14),y=Px(115);
  if(end-x<Px(166))return;
  Line(g,Rule,x,y,end,y);
  for(int i=0;i<=18;i++){
   int t=x+(end-x)*i/18;
   Line(g,i==9?Brass:Rule,t,y,t,y+Px(i%3==0?6:3));
  }
  Plate(g,"PRECISION DIAL  /  HF",SmallUi,new Rectangle(x,Px(122),end-x,Px(12)),Active);
 }
 void DrawInset(Graphics g,Panel p){
  GlassFace(g,new Rectangle(0,0,p.Width-1,p.Height-1),false,Px(12));
 }
 static void GlassFace(Graphics g,Rectangle r,bool full,int radius){
  if(r.Width<5||r.Height<5)return;
  var state=g.Save();
  try{
   g.SmoothingMode=SmoothingMode.AntiAlias;
   using var edge=Round(r,radius);
   using var glass=new LinearGradientBrush(r,PanelInk,PanelInk,LinearGradientMode.Vertical){
    InterpolationColors=new ColorBlend{Positions=new[]{0f,.26f,.68f,1f},
     Colors=full?new[]{Color.FromArgb(24,29,30),Color.FromArgb(12,16,17),Color.FromArgb(7,12,12),PanelInk}
                :new[]{Color.FromArgb(22,28,31),Color.FromArgb(20,25,28),PanelInk,PanelInk}}};
   g.FillPath(glass,edge);
   if(full){
    var top=new Rectangle(r.X+radius,r.Y+1,Math.Max(1,r.Width-2*radius),1);
    using var reflection=new LinearGradientBrush(top,Color.Transparent,Color.Transparent,LinearGradientMode.Horizontal){
     InterpolationColors=new ColorBlend{Positions=new[]{0f,.22f,.72f,1f},Colors=new[]{Color.Transparent,Color.FromArgb(76,169,188,194),Color.FromArgb(58,154,180,192),Color.Transparent}}};
    g.FillRectangle(reflection,top);
   }
  }finally{g.Restore(state);}
 }
 sealed class ReceiverChassis : TableLayoutPanel {
  public ReceiverChassis(){DoubleBuffered=true;ResizeRedraw=true;}
  protected override void OnPaint(PaintEventArgs e){
   base.OnPaint(e);
   var g=e.Graphics;
   int margin=Math.Max(5,Padding.Left-4),h=ClientSize.Height-10;
   if(h<3||Width<2*margin+10)return;
   var face=new Rectangle(margin,5,Width-2*margin,h);
   Rounded(g,face,PanelInk,Math.Max(9,margin));
   foreach(int x in new[]{2,Width-margin-2}){
    var r=new Rectangle(x,5,margin,h);
    using var steel=new LinearGradientBrush(r,Color.Gainsboro,Color.Gray,LinearGradientMode.Horizontal){
     InterpolationColors=new ColorBlend{Positions=new[]{0f,.12f,.55f,.81f,1f},Colors=new[]{
      Color.FromArgb(49,58,63),Color.FromArgb(154,166,168),Color.FromArgb(99,110,113),Color.FromArgb(59,70,75),Color.FromArgb(25,31,34)}}};
    using var rail=Round(r,Math.Max(2,margin/5));
    g.FillPath(steel,rail);
    var state=g.Save();g.SetClip(rail,CombineMode.Intersect);
    for(int y=r.Top+2;y<r.Bottom;y+=3)Line(g,Color.FromArgb(y%7==0?53:24,227,239,237),r.Left+1,y,r.Right-1,y);
    g.Restore(state);
    Line(g,Color.FromArgb(157,172,173),r.Left+2,r.Top+4,r.Left+2,r.Bottom-4);
   }
  }
 }
 void DrawPlate(Graphics g,Panel p,string channel,string title){
  DrawInset(g,p);
  Plate(g,channel,PlateType,new Rectangle(Px(13),Px(4),Px(29),Px(23)),Brass);
  Plate(g,title,PlateType,new Rectangle(Px(45),Px(4),Math.Max(1,p.Width-Px(60)),Px(23)),LegendGreen);
 }
 void DrawFooter(Graphics g){
  int h=footerDeck.ClientSize.Height,w=footerDeck.ClientSize.Width;
  if(w<Px(200)||h<Px(20))return;
  Line(g,Color.FromArgb(31,42,47),Px(22),0,w-Px(22),0);
  var statusRect=new Rectangle(Px(22),0,Math.Max(1,w-Px(164)),h-Px(4));
  var timeRect=new Rectangle(w-Px(139),0,Px(114),h-Px(4));
  Plate(g,status.Text,SmallUi,statusRect,fault is null?Dim:Red);
  Type(g,clock.Text,SmallUi,timeRect,Brass,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
 }
 void DrawMonitor(Graphics g){
  DrawInset(g,monitorDeck);
  int w=Math.Min(DockedConsoleWidth,monitorDeck.Width);
  if(w>deskImages.Right+Px(158)){
   Line(g,Rule,w-Px(139),Px(10),w-Px(139),Px(39));
   Type(g,$"{Span/1000:0.#} kHz span",ReadoutUi,new Rectangle(w-Px(126),Px(7),Px(111),Px(36)),MeterBlue,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
  }
 }
 void VerifyInstrument(Action<Control,string> within){
  FitInstrument();
  within(footerDeck,"anchored footer");within(deskSettingsButton,"Settings");within(listeningSetupsButton,"Listening setups");within(weatherReadout,"Weather");
  if(footerDeck.Bottom>ClientSize.Height||chassis is null||chassis.Bottom>footerDeck.Top+1)
   throw new InvalidOperationException("Footer extends past the client area.");
  foreach(var p in new[]{masthead,tuneDeck,sourceDeck,memoryDeck,monitorDeck})within(p,p==masthead?"masthead":"console plate");
  foreach(var p in new[]{tuneDeck,sourceDeck,memoryDeck,monitorDeck}){
   var controls=p.Controls.Cast<Control>().Where(c=>c.Visible).ToArray();
   foreach(var c in controls){
    var name=c.AccessibleName??c.Text;
    within(c,name);
    if(c is Button b){
     using var g=b.CreateGraphics();
     if(!Fits(g,b.Text,b.Font,b.ClientRectangle))throw new InvalidOperationException($"Clipped button text {name}: {b.ClientSize}.");
    }
   }
   for(int i=0;i<controls.Length;i++)for(int j=i+1;j<controls.Length;j++)
    if(controls[i].Bounds.IntersectsWith(controls[j].Bounds))
     throw new InvalidOperationException($"Overlapping controls: {controls[i].Text}, {controls[j].Text}.");
  }
  VerifySourceDeckCaption();
  if(dial.Parent is not null&&Math.Abs(tuneDeck.PointToScreen(new Point(0,Px(DeckActionsY))).Y-sourceDeck.PointToScreen(link.Location).Y)>1)
   throw new InvalidOperationException("Tuning and receiver action rows do not share a baseline.");
  var meter=SignalWindow;
  if(meter.Left<MastTitle.Right||meter.Right>masthead.ClientSize.Width-Px(195)||meter.Bottom>masthead.ClientSize.Height-Px(9))
   throw new InvalidOperationException("Signal meter overlaps the nameplate or the status instruments.");
  var tubeBay=TubeWindow;
  if(!masthead.ClientRectangle.Contains(tubeBay)||tubeBay.IntersectsWith(meter)||tubeBay.IntersectsWith(MastTitle)||
     masthead.Controls.Cast<Control>().Any(c=>c.Visible&&tubeBay.IntersectsWith(c.Bounds)))
   throw new InvalidOperationException("Tube bay overlaps the nameplate or a live control.");
  VerifyRfMeterMotion();
  if(SignalPosition(-160)!=0||SignalPosition(-80)!=.5||SignalPosition(-20)!=1||SignalPosition(double.NaN)!=0)
   throw new InvalidOperationException("Signal meter scale is not clamped.");
  using var head=masthead.CreateGraphics();
  if(!Fits(head,MastTitleText,MastFont(head),MastTitle)||!Fits(head,deskSettingsButton.Text,deskSettingsButton.Font,deskSettingsButton.ClientRectangle)||deskSettingsButton.Right>meter.Left||deskSettingsButton.Bounds.IntersectsWith(weatherReadout.Bounds)||listeningSetupsButton.Bounds.IntersectsWith(weatherReadout.Bounds)||listeningSetupsButton.Right>deskSettingsButton.Left||!Fits(head,listeningSetupsButton.Text,listeningSetupsButton.Font,listeningSetupsButton.ClientRectangle))
   throw new InvalidOperationException($"Clipped masthead in {masthead.ClientSize} at {DeviceDpi} DPI.");
  using var dg=dial.CreateGraphics();
  if(!Fits(dg,"NFM",SmallUi,new Rectangle(0,0,mode.ClientSize.Width-Px(32),mode.ClientSize.Height)))
   throw new InvalidOperationException($"Mode selector text is too narrow: {mode.ClientSize.Width}px at {DeviceDpi} DPI.");
  if(!Fits(dg,dial.Text,dial.Font,dial.ClientRectangle))throw new InvalidOperationException($"Clipped tuning text {dial.Text} at {DeviceDpi} DPI: {dial.ClientSize} / {dial.Font.Size} pt.");
 }
 void VerifySourceDeckCaption(){
  var legend=SourceCaptionBounds;
  if(!sourceDeck.ClientRectangle.Contains(legend)||sourceDeck.Controls.Cast<Control>()
    .Any(c=>c.Visible&&Rectangle.Inflate(legend,0,Px(2)).IntersectsWith(c.Bounds)))
   throw new InvalidOperationException($"Receiver caption overlaps a control: {SourceCaption}, {legend}.");
 }

 void VerifyScaledRowBudgets(){
  if(chassis is null)return;
  try{
   foreach(int dpi in new[]{120,144}){
    layoutTestDpi=dpi;FitInstrument();chassis.PerformLayout();
    VerifySourceDeckCaption();
    var heights=chassis.GetRowHeights();
    if(footerDeck.Bottom>ClientSize.Height||chassis is null||chassis.Bottom>footerDeck.Top+1)
     throw new InvalidOperationException($"DPI {dpi}: bottom-anchored controls exceed the client area.");
    for(int i=0;i<ChassisRows.Length;i++){
     if(ChassisRows[i]>0&&heights[i]+1<Px(ChassisRows[i]))
      throw new InvalidOperationException($"DPI {dpi}: row {i} got {heights[i]}px, expected {Px(ChassisRows[i])}px.");
    }
    foreach(var panel in new[]{tuneDeck,sourceDeck,memoryDeck,monitorDeck})
     foreach(Control c in panel.Controls)
      if(c.Visible&&c.Bottom>panel.ClientSize.Height+1)
       throw new InvalidOperationException($"DPI {dpi}: {c.AccessibleName??c.Text} exceeds its panel height.");
   }
  }finally{layoutTestDpi=null;FitInstrument();}
 }
 void SaveUiPreview(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_UI_PREVIEW") is not {Length:>0} path)return;
  using var canvas=new Bitmap(Width,Height);
  DrawToBitmap(canvas,new Rectangle(Point.Empty,Size));
  canvas.Save(path,ImageFormat.Png);
 }

 // Keep the native popup, selected item, type-ahead, and accessibility object.
 // Only the closed face is drawn by WinForms in a single buffered paint.
 sealed class PanelCombo : ComboBox {
  const ControlStyles ClosedFaceStyles=ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
   ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw;
  bool hover;
  public PanelCombo(){
   DropDownStyle=ComboBoxStyle.DropDownList;
   FlatStyle=FlatStyle.Standard;
   DropDownStyleChanged+=(_,_)=>SyncFace();
   SyncFace();
  }
  void SyncFace(){
   SetStyle(ClosedFaceStyles,DropDownStyle==ComboBoxStyle.DropDownList&&!SystemInformation.HighContrast);
   if(IsHandleCreated)Invalidate(true);
  }
  protected override void OnSystemColorsChanged(EventArgs e){base.OnSystemColorsChanged(e);SyncFace();if(IsHandleCreated)UseDarkChrome(this);}
  protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Invalidate();}
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
  protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
  protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
  protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
  protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
  protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
  protected override void OnDropDown(EventArgs e){base.OnDropDown(e);Invalidate();}
  protected override void OnDropDownClosed(EventArgs e){base.OnDropDownClosed(e);Invalidate();}

  protected override void OnPaint(PaintEventArgs e){
   if(!GetStyle(ControlStyles.UserPaint)){base.OnPaint(e);return;}
   var g=e.Graphics;
   using(var paint=new SolidBrush(Enabled?ControlInk:Surface))g.FillRectangle(paint,ClientRectangle);
   int gap=Math.Max(2,(int)Math.Round(7*DeviceDpi/96d));
   int cap=ComboCapWidth(DeviceDpi);
   var valueArea=new Rectangle(gap,1,Math.Max(0,Width-cap-2*gap),Math.Max(0,Height-2));
   Type(g,SelectedItem is { } item?GetItemText(item)??"":Text,SmallUi,valueArea,Enabled?Paper:Dim,TextFormatFlags.VerticalCenter);
   PaintGlassComboCap(g,ClientSize,DeviceDpi,Enabled,Enabled&&(hover||Focused||DroppedDown),DroppedDown);
  }
  internal void VerifyClosedFace(){
   if(SystemInformation.HighContrast||!Visible||Width<40||Height<9)return;
   using var picture=new Bitmap(Width,Height);
   DrawToBitmap(picture,ClientRectangle);
   var body=picture.GetPixel(3,Height/2);
   var cap=picture.GetPixel(Width-4,4);
   if(body.ToArgb()!=(Enabled?ControlInk:Surface).ToArgb()||cap.R>120||cap.G>135||cap.B>155)
    throw new InvalidOperationException("The closed selector is not using the complete dark face.");
  }
 }
}
