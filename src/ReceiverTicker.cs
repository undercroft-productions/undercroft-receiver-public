using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 // Keep motion confined to this one line. Short notices never move.
 sealed class ReceiverTicker : Control {
  const TextFormatFlags MeasureFlags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
  readonly System.Windows.Forms.Timer motion=new(){Interval=40};
  bool animate=true,hover,overflow,measurementDirty=true;
  long resumeAt,lastFrame;
  float offset;
  int textWidth;
  int Gap=>Math.Max(32,(int)Math.Round(48*DeviceDpi/96d));
  public ReceiverTicker(){
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
    ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
   TabStop=true;AccessibleRole=AccessibleRole.StaticText;
   motion.Tick+=(_,_)=>{
    if(!CanMove()){RefreshMotion();return;}
    long now=Environment.TickCount64;
    if(now<resumeAt){lastFrame=now;return;}
    offset+=Math.Min(now-lastFrame,100)*.028f*DeviceDpi/96f;
    lastFrame=now;
    if(offset>=textWidth+Gap){Restart();}
    Invalidate();
   };
  }
  bool CanMove()=>animate&&overflow&&Visible&&!hover&&!Focused&&SystemInformation.UIEffectsEnabled&&
   FindForm() is {WindowState:not FormWindowState.Minimized} form&&Form.ActiveForm==form;
  public void UseMotion(bool value){
   if(animate==value)return;
   animate=value;Restart();RefreshMotion();Invalidate();
  }
  void Restart(){offset=0;lastFrame=Environment.TickCount64;resumeAt=lastFrame+1400;}
  public void RefreshMotion(){
   if(IsDisposed||Disposing)return;
   if(CanMove()){
    if(!motion.Enabled){lastFrame=Environment.TickCount64;resumeAt=lastFrame+1400;motion.Start();}
   }else motion.Stop();
  }
  protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Restart();Invalidate();}
  protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);RefreshMotion();}
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;RefreshMotion();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;RefreshMotion();}
  protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);RefreshMotion();Invalidate();}
  protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);RefreshMotion();Invalidate();}
  protected override void OnPaint(PaintEventArgs e){
   base.OnPaint(e);
   var box=ClientRectangle;
   if(box.Width<4||box.Height<2)return;
   // Use the same font and clipping policy for both motion and static text.
   if(measurementDirty){
    textWidth=TextRenderer.MeasureText(e.Graphics,Text,Font,Size.Empty,MeasureFlags).Width+2;
    measurementDirty=false;
   }
   overflow=textWidth>box.Width;
   RefreshMotion();
   var flags=MeasureFlags|TextFormatFlags.VerticalCenter|TextFormatFlags.PreserveGraphicsClipping;
   if(!animate||offset<=0||!overflow)
    TextRenderer.DrawText(e.Graphics,Text,Font,box,ForeColor,flags|TextFormatFlags.EndEllipsis);
   else{
    var state=e.Graphics.Save();
    e.Graphics.SetClip(box,CombineMode.Intersect);
    var first=new Rectangle(-(int)offset,0,textWidth,box.Height);
    var second=new Rectangle(first.Right+Gap,0,textWidth,box.Height);
    TextRenderer.DrawText(e.Graphics,Text,Font,first,ForeColor,flags);
    if(second.Left<box.Right)TextRenderer.DrawText(e.Graphics,Text,Font,second,ForeColor,flags);
    e.Graphics.Restore(state);
   }
   if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,box);
  }
  protected override void Dispose(bool disposing){if(disposing)motion.Stop();base.Dispose(disposing);if(disposing)motion.Dispose();}
 }
}
