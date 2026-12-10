using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 // Keep motion confined to this one line. Short notices never move.
 sealed class ReceiverTicker : Control {
  const TextFormatFlags MeasureFlags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
  readonly System.Windows.Forms.Timer motion=new(){Interval=40};
  bool animate=true,hover,overflow,measurementDirty=true,fixedNotice;
  long resumeAt,lastFrame;
  float offset;
  int textWidth;
  string? pending;
  public string LatestText=>pending??Text;
  public event Action? DetailsRequested;
  int Gap=>Math.Max(32,(int)Math.Round(48*DeviceDpi/96d));
  public ReceiverTicker(){
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
    ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
   TabStop=true;AccessibleName="Receiver information";AccessibleRole=AccessibleRole.PushButton;
   motion.Tick+=(_,_)=>{
    if(!CanMove()){RefreshMotion();return;}
    long now=Environment.TickCount64;
    if(now<resumeAt){lastFrame=now;return;}
    offset+=Math.Min(now-lastFrame,100)*.028f*DeviceDpi/96f;
    lastFrame=now;
    if(offset>=textWidth+Gap){if(!ShowPending())Restart();}
    Invalidate();
   };
  }
  bool CanMove()=>animate&&!fixedNotice&&overflow&&Visible&&!hover&&!Focused&&SystemInformation.UIEffectsEnabled&&
   FindForm() is {WindowState:not FormWindowState.Minimized} form&&Form.ActiveForm==form;
  public void UseMotion(bool value){
   if(animate==value)return;
   animate=value;ShowPending();Restart();RefreshMotion();Invalidate();
  }
  // A changing metadata tail must not reset the active lap. Retain only the newest queued frame.
  public void SetMessage(string value,bool important,bool stationary=false){
   if(fixedNotice!=stationary){fixedNotice=stationary;important=true;}
   if(important||stationary||!animate||!overflow||!SystemInformation.UIEffectsEnabled){
    pending=null;Text=value;if(important)Restart();
   }else pending=value==Text?null:value;
   RefreshMotion();
  }
  bool ShowPending(){
   if(pending is not { } value)return false;
   pending=null;Text=value;return true;
  }
  protected override bool IsInputKey(Keys keyData)=>
   keyData is Keys.Enter or Keys.Space||base.IsInputKey(keyData);
  protected override void OnKeyDown(KeyEventArgs e){
   if(e.KeyCode is Keys.Enter or Keys.Space){e.Handled=e.SuppressKeyPress=true;DetailsRequested?.Invoke();return;}
   base.OnKeyDown(e);
  }
  protected override void OnClick(EventArgs e){base.OnClick(e);DetailsRequested?.Invoke();}
  protected override AccessibleObject CreateAccessibilityInstance()=>new TickerPeer(this);
  sealed class TickerPeer(ReceiverTicker owner):ControlAccessibleObject(owner){
   public override string? DefaultAction=>"Open full receiver details";
   public override string? Value=>owner.LatestText;
   public override void DoDefaultAction(){
    if(owner.IsDisposed||!owner.IsHandleCreated)return;
    if(owner.InvokeRequired)owner.BeginInvoke(()=>owner.DetailsRequested?.Invoke());
    else owner.DetailsRequested?.Invoke();
   }
  }
  void Restart(){offset=0;lastFrame=Environment.TickCount64;resumeAt=lastFrame+1400;}
  public void AnnounceError(string text){
   if(IsHandleCreated&&text.Length>0)
    AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
     System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent,text);
  }
  public void RefreshMotion(){
   if(IsDisposed||Disposing)return;
   if(CanMove()){
    if(!motion.Enabled){lastFrame=Environment.TickCount64;resumeAt=lastFrame+1400;motion.Start();}
   }else motion.Stop();
  }
  protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);measurementDirty=true;Restart();Invalidate();}
  protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);ShowPending();Restart();Invalidate();}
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
   if(!animate||fixedNotice||offset<=0||!overflow)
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
