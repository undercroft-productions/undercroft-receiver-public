partial class ConsoleWindow {
 static string ShortReceiverName(ReceiverEntry rx){
  var name=rx.Name.Trim();
  if(name.StartsWith("Located in ",StringComparison.OrdinalIgnoreCase))name=name[11..];
  if(name.StartsWith("0-30 MHz SDR",StringComparison.OrdinalIgnoreCase)&&name.Contains('|'))
   name=name[(name.IndexOf('|')+1)..].Trim();
  foreach(string mark in new[]{" OpenWebRX"," KiwiSDR"," 0-30 MHz"," SDRplay"}){
   int i=name.IndexOf(mark,StringComparison.OrdinalIgnoreCase);
   if(i>=4&&name.Length>40){name=name[..i].TrimEnd();break;}
  }
  return name.Length<=58?name:name[..55].TrimEnd()+"…";
 }
 void VerifySidebarText(Action<Control,string> within){
  int original=side.SelectedIndex;
  string detailsBefore=recommendationHint.Text,programmeBefore=programmeHint.Text;
  void Check(Label label,string name,bool wraps){
   FitInstrument();
   if(label.Parent is null)throw new InvalidOperationException(name+" has no parent.");
   label.Parent.PerformLayout();
   within(label,name);
   using var g=label.CreateGraphics();
   var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|
    (wraps?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine);
   var actual=TextRenderer.MeasureText(g,label.Text,label.Font,new Size(Math.Max(1,label.ClientSize.Width-3),1000),flags);
   if(actual.Height>label.ClientSize.Height||(!wraps&&actual.Width>label.ClientSize.Width))
    throw new InvalidOperationException($"Clipped {name} at {DeviceDpi} DPI, text {actual}, label {label.ClientSize}.");
  }
  try{
   side.SelectedIndex=3;
   if(logHeader is null)throw new InvalidOperationException("Logbook has no heading.");
   Check(logHeader,"Logbook UTC heading",false);
   SaveUiPreviewVariant("logbook");
   side.SelectedIndex=2;
   programmeHint.Text="Scheduled now · 0100–0200 UTC";
   recommendationHint.Text="Listen here: Mid-Atlantic Sky Loop receiver\nAlternative: Central America receiver · San José";
   Check(programmeHint,"On Air schedule caption",false);
   Check(recommendationHint,"On Air receiver destinations",true);
   SaveUiPreviewVariant("onair");
  }finally{programmeHint.Text=programmeBefore;recommendationHint.Text=detailsBefore;side.SelectedIndex=original;}
 }
 void SaveUiPreviewVariant(string suffix){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_UI_PREVIEW") is not {Length:>0} path)return;
  using var canvas=new Bitmap(Width,Height);
  DrawToBitmap(canvas,new Rectangle(Point.Empty,Size));
  var name=Path.Combine(Path.GetDirectoryName(path)??".",Path.GetFileNameWithoutExtension(path)+"-"+suffix+".png");
  canvas.Save(name,System.Drawing.Imaging.ImageFormat.Png);
 }
 void ShowReceiverInfo(){
  var rx=connectedReceiver??ValidatedTarget();
  var endpoint=rx is not null&&ReceiverCapabilities.TryAddress(rx.Protocol,rx.Address,out var uri)?uri.AbsoluteUri:"";
  using var f=new Form{Text="Undercroft • receiver information",AutoScaleMode=AutoScaleMode.Dpi,ClientSize=new Size(620,285),
   MinimumSize=new Size(420,235),StartPosition=FormStartPosition.CenterParent,BackColor=Ink,ForeColor=Paper,Font=SmallUi};
  var report=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,BorderStyle=BorderStyle.FixedSingle,
   Dock=DockStyle.Fill,BackColor=Surface,ForeColor=Paper,Font=Font,AccessibleName="Copyable full receiver details",
   Text=string.Join(Environment.NewLine,new[]{"RECEIVER",rx?.Name??"No valid receiver selected","",rx?.Place??"",rx is not null?rx.Protocol+"  ·  "+endpoint:"",
    receiverStatus.LatestText,"",profile.Visible?"Active profile: "+(profile.SelectedItem?.ToString()??"Not reported"):"",radio?.IsConnected==true?"Tuned to "+Format(tuned)+" kHz "+activeMode:"Not connected",receiverStateReason??""})};
  f.KeyPreview=true;f.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;f.Close();}};
  f.Padding=new Padding(13);f.Controls.Add(report);f.ShowDialog(this);
 }
}
