partial class ConsoleWindow {
 enum DeskPage { Library, Morse, Images }
 readonly Panel libraryBay=new InstrumentGlass();
 readonly System.Windows.Forms.Timer drawerTimer=new(){Interval=15};
 readonly ConsoleButton deskLibrary=new(){Text="Library"},deskMorse=new(){Text="CW Desk"},deskImages=new(){Text="Fax / SSTV"};
 readonly Dictionary<DeskPage,Control> deskFaces=new();
 DeskPage? deskSelection=DeskPage.Library,shownPage=DeskPage.Library,slidingOut;
 double bayProgress=1,slideFrom=1,swapProgress=1;
 long slideStarted;
 int nominalBayWidth;
 bool reserveBay=true,settledControlsWide,deskLayoutDeferred;

 void BuildSignalDesk(){
  libraryBay.Dock=DockStyle.None;libraryBay.BackColor=Ink;libraryBay.AccessibleName="Receiver side bay";
  side.Dock=DockStyle.None;
  libraryBay.Controls.Add(side);deskFaces[DeskPage.Library]=side;
  foreach(var page in Enum.GetValues<DeskPage>()){
   var button=DeskButton(page);
   button.AccessibleName=page switch{
    DeskPage.Library=>"Station Library",DeskPage.Morse=>"CW Morse Desk",_=>"Weatherfax and SSTV"};
   button.Click+=(_,_)=>ToggleDesk(page);
  }
  UpdateDeskButtons();
  drawerTimer.Tick+=(_,_)=>AdvanceDrawer();
  Disposed+=(_,_)=>drawerTimer.Dispose();
 }
 ConsoleButton DeskButton(DeskPage page)=>page switch{DeskPage.Library=>deskLibrary,DeskPage.Morse=>deskMorse,_=>deskImages};
 void UpdateDeskButtons(){
  foreach(var page in Enum.GetValues<DeskPage>()){
   var button=DeskButton(page);
   button.Selected=page==deskSelection;
   var action=button.Selected?"Hide":"Show";
   button.AccessibleDescription=action+" "+button.AccessibleName+". The receiver keeps running.";
   details.SetToolTip(button,button.Selected?"Hide side bay · expand waterfall (Esc)":"Show "+button.AccessibleName);
  }
 }
 Control EnsureDesk(DeskPage page){
  if(deskFaces.TryGetValue(page,out var existing))return existing;
  Control content;
  if(page==DeskPage.Morse){
   var desk=new CwDesk(Tapes,()=>radio is {IsConnected:true,SampleRate:Undercroft.Cw.CwDecoder.Rate});
   Volatile.Write(ref cwDesk,desk);content=desk;
  }else{
   var desk=new ImageDecoderPanel(khz=>ApplyDial(new(khz,"USB")));
   Volatile.Write(ref imageDecoder,desk);content=desk;
  }
  var face=new InstrumentGlass{Visible=false,BackColor=PanelInk,AccessibleName=content.AccessibleName};
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(38)));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  var heading=new Label{Text=page==DeskPage.Morse?"04  /  CW DESK":"04  /  WEATHERFAX + SSTV",
   Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=HeaderCaps,ForeColor=Active,Margin=new Padding(Px(16),0,0,0),
   AccessibleRole=AccessibleRole.StaticText};
  face.DpiChangedAfterParent+=(_,_)=>{layout.RowStyles[0].Height=Px(38);heading.Margin=new Padding(Px(16),0,0,0);};
  content.Dock=DockStyle.Fill;content.Margin=Padding.Empty;
  layout.Controls.Add(heading,0,0);layout.Controls.Add(content,0,1);
  face.Controls.Add(layout);
  libraryBay.Controls.Add(face);deskFaces[page]=face;
  return face;
 }
 void ToggleDesk(DeskPage page)=>SelectDesk(deskSelection==page?null:page);
 void SelectDesk(DeskPage? target,bool? animateForTest=null){
  if(target==deskSelection)return;
  if(target is { } requested)EnsureDesk(requested);
  deskSelection=target;
  UpdateDeskButtons();
  bool animate=animateForTest??(!UiSmoke&&!SystemInformation.HighContrast&&SystemInformation.IsMenuAnimationEnabled);
  slideStarted=Environment.TickCount64;slideFrom=bayProgress;
  slidingOut=animate&&bayProgress>=.999&&target is not null&&shownPage!=target?shownPage:null;
  swapProgress=slidingOut is null?1:0;
  if(target is not null)shownPage=target;
  if(animate&&(slidingOut is not null||bayProgress!=(target is null?0:1))){
   // Release the spectrum once, behind the still-open bay. On opening, reserve its
   // column only after the full-size bay has finished sliding over the spectrum.
   if(target is null)reserveBay=false;
   LayoutDeskWidth();ApplyDeskVisibility();
   drawerTimer.Start();
  }else FinishDrawer();
 }
 void ApplyDeskVisibility(){
  foreach(var (page,face) in deskFaces){
   // Keep the departing surface fully painted until it is out of view.
   face.Visible=page==shownPage||page==slidingOut;
  }
  if(shownPage is { } front)deskFaces[front].BringToFront();
  bool show=shownPage is not null;
  libraryBay.Visible=show;
  if(show)libraryBay.BringToFront();
 }
 void AdvanceDrawer()=>DrawDrawerFrame(Math.Clamp((Environment.TickCount64-slideStarted)/170.0,0,1));
 void DrawDrawerFrame(double fraction){
  if(fraction>=1){FinishDrawer();return;}
  var eased=fraction*fraction*(3-2*fraction);
  double goal=deskSelection is null?0:1;
  bayProgress=slideFrom+(goal-slideFrom)*eased;
  if(slidingOut is not null)swapProgress=eased;
  PlaceDeskFaces();
 }
 void FinishDrawer(){
  drawerTimer.Stop();
  bayProgress=deskSelection is null?0:1;
  shownPage=deskSelection;slidingOut=null;swapProgress=1;
  CommitSettledDeskLayout();ApplyDeskVisibility();
 }
 void CommitSettledDeskLayout(){
  bool wide=deskSelection is null;
  // Don't move the native list's anchor while it is open. The bay can stay
  // overlaid until DropDownClosed and then take its docked width in one pass.
  if(wide!=settledControlsWide&&new[]{receiver,favorites,profile,bandwidth}.Any(c=>c.IsHandleCreated&&c.DroppedDown)){
   deskLayoutDeferred=true;PlaceDeskFaces();return;
  }
  deskLayoutDeferred=false;
  bool reflow=settledControlsWide!=wide;
  settledControlsWide=wide;reserveBay=!wide;
  LayoutDeskWidth();
  if(reflow){
   instruments[sourceDeck].arrange();instruments[memoryDeck].arrange();
  }
 }
 void LayoutDeskWidth(){
  if(chassis is null)return;
  int reserve=reserveBay?nominalBayWidth:0;
  if(chassis.ColumnStyles[1].Width!=reserve)chassis.ColumnStyles[1].Width=reserve;
  PlaceDeskFaces();
 }
 void PlaceDeskFaces(){
  if(chassis is null)return;
  var gap=libraryBay.Margin;
  int full=Math.Max(0,nominalBayWidth-gap.Horizontal);
  int visible=(int)Math.Round(full*bayProgress);
  int right=chassis.Right-chassis.Padding.Right-gap.Right;
  int top=chassis.Top+chassis.Padding.Top+(int)chassis.RowStyles[0].Height+gap.Top;
  int h=Math.Max(0,chassis.Bottom-chassis.Padding.Bottom-gap.Bottom-top);
  // The clip moves, not the workbench controls' sizes or the live waterfall layout.
  // For a tool change, the two full-size panel surfaces share the same clip.
  var clip=new Rectangle(right-visible,top,visible,h);
  if(libraryBay.Bounds!=clip)libraryBay.Bounds=clip;
  foreach(var (page,face) in deskFaces){
   if(page!=shownPage&&page!=slidingOut)continue;
   int x=slidingOut is null?0:page==slidingOut?-(int)Math.Round(swapProgress*full):(int)Math.Round((1-swapProgress)*full);
   var area=new Rectangle(x,0,full,h);
   if(face.Bounds!=area)face.Bounds=area;
  }
 }
 protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
  if(keyData==Keys.Escape&&deskSelection is { } active&&
      (libraryBay.ContainsFocus||DeskButton(active).Focused)&&!DeskComboExpanded(libraryBay)){
   DeskButton(active).Focus();SelectDesk(null);return true;
  }
  return base.ProcessCmdKey(ref msg,keyData);
 }
 static bool DeskComboExpanded(Control c)=>c is ComboBox {DroppedDown:true}||c.Controls.Cast<Control>().Any(DeskComboExpanded);
 internal static ComboBox NewDeskCombo(int width){
  var c=new PanelCombo();Style(c,width,"");
  c.Margin=new Padding(3,4,4,3);
  return c;
 }
 internal static void StyleDeskTrack(TrackBar bar)=>UseDarkChrome(bar);
 internal static void StyleDeskInput(NumericUpDown field,string label){
  field.AccessibleName=label;field.BackColor=ControlInk;field.ForeColor=Paper;field.BorderStyle=BorderStyle.FixedSingle;
  field.Margin=new Padding(3,4,4,2);
  field.HandleCreated+=(_,_)=>UseDarkChrome(field);
 }
 internal static Button NewDeskButton()=>new ConsoleButton();
 internal static void StyleDeskButton(Button b,string label){
  b.Text=label;b.AutoSize=true;b.MinimumSize=new Size(0,28);b.Margin=new Padding(2,2,3,2);
  b.Padding=new Padding(4,0,4,0);b.ForeColor=Paper;b.Font=SmallUi;
 }
 internal static FlowLayoutPanel DeskRow()=>new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,WrapContents=true,Margin=Padding.Empty,BackColor=PanelInk};
 internal static void LayoutDeskStatus(Label label){
  label.Dock=DockStyle.Fill;label.AutoSize=false;label.Height=39;label.Margin=new Padding(3,3,3,2);
  label.TextAlign=ContentAlignment.MiddleLeft;label.AutoEllipsis=true;label.ForeColor=Brass;
 }
 internal void VerifySignalDesk(){
  var state=WindowState;var original=state==FormWindowState.Normal?Size:RestoreBounds.Size;int page=side.SelectedIndex;var station=CurrentReceiver();double frequency=tuned;string modeBefore=activeMode;
  try{
   WindowState=FormWindowState.Normal;Size=MinimumSize;PerformLayout();
   SelectDesk(DeskPage.Library);
   var width=spectrum.Width;
   var connectLocation=link.PointToScreen(Point.Empty);
   var dialLocation=dial.PointToScreen(Point.Empty);
   var bars=new[]{receiver, (Control)receiverStatus, favorites, bandwidth};
   Rectangle[] BarBounds()=>bars.Select(c=>c.RectangleToScreen(c.ClientRectangle)).ToArray();
   var docked=BarBounds();
   ((PanelCombo)receiver).VerifyClosedFace();
   deskLibrary.PerformClick();
   if(libraryBay.Visible||spectrum.Width<=width||chassis!.GetColumnWidths()[1]!=0)
    throw new InvalidOperationException("Tucking the library did not expand the waterfall.");
   var expanded=BarBounds();
   ((PanelCombo)receiver).VerifyClosedFace();
   if(link.PointToScreen(Point.Empty)!=connectLocation||dial.PointToScreen(Point.Empty)!=dialLocation||
      expanded[0].Width<=docked[0].Width||expanded[2].Width<=docked[2].Width)
    throw new InvalidOperationException("Tucking must expand the selectors without moving the dial or Start.");

   deskMorse.PerformClick();
   var cw=cwDesk??throw new InvalidOperationException("CW Desk missing.");
   cw.VerifyPreview();
   if(!cw.Visible||side.Visible||!spectrum.Visible||cw.FindForm()!=this||spectrum.Width!=width||!BarBounds().SequenceEqual(docked))
    throw new InvalidOperationException("CW Desk must open inside the console without covering the waterfall.");
   deskImages.PerformClick();
   var image=imageDecoder??throw new InvalidOperationException("Image Desk missing.");
   if(!image.Visible||cw.Visible)throw new InvalidOperationException("Desk tabs did not switch.");
   image.VerifyLayout();
   image.ServicePreviewCheck(Environment.GetEnvironmentVariable("UNDERCROFT_UI_PREVIEW"));
   deskImages.PerformClick();
   if(image.Visible||libraryBay.Visible)throw new InvalidOperationException("Image Desk toggle did not tuck the bay.");
   deskLibrary.PerformClick();
   if(!side.Visible||side.SelectedIndex!=page||CurrentReceiver()!=station||tuned!=frequency||activeMode!=modeBefore)
    throw new InvalidOperationException("Toggling the bay disturbed the receiver or library selection.");
   deskMorse.PerformClick();
   if(!ReferenceEquals(cw,cwDesk)||!cw.Visible)throw new InvalidOperationException("CW Desk was rebuilt on reopen.");
   SelectDesk(null,animateForTest:true);
   var wide=spectrum.Bounds;
   var cwBounds=deskFaces[DeskPage.Morse].ClientSize;
   var startBay=libraryBay.Width;
   DrawDrawerFrame(.25);int earlyBay=libraryBay.Width;
   DrawDrawerFrame(.75);int lateBay=libraryBay.Width;
   if(wide.Width<=width||spectrum.Bounds!=wide||!libraryBay.Visible||lateBay>=earlyBay||earlyBay>=startBay||
      deskFaces[DeskPage.Morse].ClientSize!=cwBounds||!BarBounds().SequenceEqual(docked))
    throw new InvalidOperationException("Closing must reveal the waterfall without resizing live controls between frames.");
   SelectDesk(DeskPage.Morse,animateForTest:true);DrawDrawerFrame(.5);
   if(spectrum.Bounds!=wide||libraryBay.Width<=lateBay||deskFaces[DeskPage.Morse].ClientSize!=cwBounds)
    throw new InvalidOperationException("Reopening mid-slide did not reverse without resizing the face.");
   DrawDrawerFrame(1);
   if(spectrum.Width!=width||!BarBounds().SequenceEqual(docked))throw new InvalidOperationException("Reversal did not restore docked layout.");
   SelectDesk(null,animateForTest:true);DrawDrawerFrame(.5);
   if(!BarBounds().SequenceEqual(docked))throw new InvalidOperationException("Selectors resized before the bay finished closing.");
   DrawDrawerFrame(1);
   if(!BarBounds().SequenceEqual(expanded))throw new InvalidOperationException("Selectors did not grow at the end of the slide.");
   SelectDesk(DeskPage.Morse,animateForTest:true);DrawDrawerFrame(.5);
   if(!BarBounds().SequenceEqual(expanded))throw new InvalidOperationException("Opening resized selectors before settling.");
   DrawDrawerFrame(1);
   if(!BarBounds().SequenceEqual(docked))throw new InvalidOperationException("Selectors did not return to their docked width.");
   SelectDesk(DeskPage.Library,animateForTest:true);DrawDrawerFrame(.5);
   if(spectrum.Width!=width||deskFaces[DeskPage.Library].Left<=0||deskFaces[DeskPage.Morse].Left>=0)
    throw new InvalidOperationException("The side bay did not slide between tools at constant width.");
   DrawDrawerFrame(1);
  }finally{SelectDesk(DeskPage.Library);Size=original;WindowState=state;PerformLayout();}
 }
}
