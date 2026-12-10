using System.Drawing.Imaging;
using System.Text;
using System.Runtime.InteropServices;
using Undercroft.Images;

partial class ConsoleWindow {
 internal static Color SurfaceForImages=>Surface;
 ImageDecoderPanel? imageDecoder;
}

sealed class ImageDecoderPanel : UserControl {
 readonly object gate=new();
 readonly List<int[]> rows=new();
 readonly ComboBox mode=ConsoleWindow.NewDeskCombo(151);
 readonly ComboBox stations=ConsoleWindow.NewDeskCombo(152);
 readonly Button start=ConsoleWindow.NewDeskButton(),stop=ConsoleWindow.NewDeskButton(),save=ConsoleWindow.NewDeskButton(),tune=ConsoleWindow.NewDeskButton(),openWav=ConsoleWindow.NewDeskButton();
 readonly NumericUpDown wavOffset=new(){Width=55,DecimalPlaces=1,Increment=.5m,Maximum=1200};
 CancellationTokenSource? replayCancellation;
 readonly TrackBar align=new(){Minimum=-900,Maximum=900,TickFrequency=300,Width=135,Height=36,AutoSize=false};
 readonly Label state=new(),guide=new();
 readonly Panel viewport=new(){Dock=DockStyle.Fill,AutoScroll=true};
 readonly Label empty=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=ConsoleWindow.Dim,Text="No image yet\nStart a live capture or open a WAV."};
 readonly PictureBox picture=new(){SizeMode=PictureBoxSizeMode.Normal,Location=new Point(5,5)};
 readonly System.Windows.Forms.Timer render=new(){Interval=220};
 readonly Action<double> tuneUsb;
 volatile bool armed;
 bool fax,done,redraw=true;
 AudioTones? tones;
 int expectedWidth,expectedHeight;
 int renderedCount=-1;
 string stateText="Ready";
 string lastFormat="image";

 public ImageDecoderPanel(Action<double> tuneUsb){
  this.tuneUsb=tuneUsb;AccessibleName="Image Desk";
  Font=new Font("Segoe UI",9.5f);AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  BackColor=ConsoleWindow.Ink;ForeColor=ConsoleWindow.Paper;
  var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(8),BackColor=BackColor};
  shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
  mode.Items.AddRange(new object[]{"Weatherfax · 120 / 576","SSTV · auto detect"});mode.SelectedIndex=0;
  stations.Items.AddRange(new object[]{"Boston 6338.6 USB","Boston 9108.1 USB","SSTV 14230 USB"});stations.SelectedIndex=0;
  mode.AccessibleName="Image format";stations.AccessibleName="Receive frequency shortcut";
  Style(start,"Start chart");Style(stop,"Stop");Style(save,"Save PNG…");Style(tune,"Set dial");
  Style(openWav,"Open WAV…");
  ConsoleWindow.StyleDeskInput(wavOffset,"Recording start offset in seconds");
  align.HandleCreated+=(_,_)=>ConsoleWindow.StyleDeskTrack(align);
  var inputs=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=1,Margin=Padding.Empty};
  var format=Bar();format.Controls.AddRange(new Control[]{mode,start,stop});
  var files=Bar();files.Controls.AddRange(new Control[]{openWav,save,
   new Label{Text="Start (s)",AutoSize=true,ForeColor=ConsoleWindow.Dim,Margin=new Padding(3,8,0,0)},wavOffset});
  var tuning=Bar();tuning.Controls.AddRange(new Control[]{stations,tune});
  var seam=Bar();seam.Controls.AddRange(new Control[]{new Label{Text="FAX seam",AutoSize=true,ForeColor=ConsoleWindow.Dim,Margin=new Padding(3,9,3,0)},align});
  align.AccessibleName="Weatherfax horizontal seam adjustment";
  foreach(var row in new[]{format,files,tuning,seam})inputs.Controls.Add(row,0,inputs.RowCount++);
  shell.Controls.Add(inputs,0,0);
  ConsoleWindow.LayoutDeskStatus(guide);guide.ForeColor=ConsoleWindow.Dim;shell.Controls.Add(guide,0,1);
  viewport.BackColor=ConsoleWindow.SurfaceForImages;viewport.AccessibleName="Decoded image preview";
  viewport.Controls.Add(picture);viewport.Controls.Add(empty);shell.Controls.Add(viewport,0,2);
  ConsoleWindow.LayoutDeskStatus(state);shell.Controls.Add(state,0,3);
  Controls.Add(shell);
  mode.SelectionChangeCommitted+=(_,_)=>ConfigureMode();
  tune.Click+=(_,_)=>{SourceChanged("Dial shortcut selected");tuneUsb(stations.SelectedIndex switch{0=>6338.6,1=>9108.1,_=>14230});};
  start.Click+=(_,_)=>Arm();stop.Click+=(_,_)=>StopDecode();save.Click+=(_,_)=>Save();
  openWav.Click+=async(_,_)=>await ChooseWav();
  align.ValueChanged+=(_,_)=>redraw=true;
  viewport.SizeChanged+=(_,_)=>redraw=true;
  render.Tick+=(_,_)=>RefreshPreview();
  VisibleChanged+=(_,_)=>{if(Disposing||IsDisposed)return;render.Enabled=Visible;if(Visible)RefreshPreview();};
  ConfigureMode();
 }
 static FlowLayoutPanel Bar()=>ConsoleWindow.DeskRow();
 static void Style(Button b,string label)=>ConsoleWindow.StyleDeskButton(b,label);
 internal void VerifyLayout(){
  foreach(var element in new Control[]{mode,stations,start,stop,save,tune,openWav,wavOffset,align,state,guide,viewport}){
   if(element.Width<1||element.Height<1||!element.Parent!.ClientRectangle.Contains(element.Bounds))
    throw new InvalidOperationException("Image Desk control does not fit: "+(element.AccessibleName??element.Text));
  }
 }
 void ConfigureMode(){
  if(!armed)fax=mode.SelectedIndex==0;
  start.Text=mode.SelectedIndex==0?"Start chart":"Arm SSTV";
  guide.Text=mode.SelectedIndex==0?
   "Start at the chart’s first line (set WAV start for a recording), then use the seam slider.":
   "Start before the header. Live audio and WAV replay auto-detect Robot 36, Martin M1, and PD120.";
  RefreshPreview();
 }
 void Arm(CancellationTokenSource? replay=null){
  lock(gate){
   replayCancellation=replay;
   fax=mode.SelectedIndex==0;done=false;rows.Clear();expectedWidth=0;expectedHeight=0;stateText="";lastFormat="image";
   if(fax){
    SetImage(FaxImage.Width,FaxImage.MaxHeight,"Weatherfax");
    var decoder=new FaxImage(AddLine,Complete);tones=new AudioTones(decoder.Push);
    stateText="Capturing weatherfax · 120 lines/min. Stop when the chart ends.";
   }else{
    var decoder=new SstvImage(s=>stateText=s,SetImage,AddLine,Complete);tones=new AudioTones(decoder.Push);
    stateText="Waiting for the SSTV header…";
   }
   if(replay is not null)stateText="Decoding WAV · "+stateText;
   armed=true;
  }
  renderedCount=-1;redraw=true;viewport.AutoScrollPosition=Point.Empty;RefreshPreview();
 }
 void SetImage(int w,int h,string format){
  expectedWidth=w;expectedHeight=h;lastFormat=format;rows.Clear();stateText="Receiving "+format+"…";
 }
 void AddLine(int index,int[] data){if(index==rows.Count&&data.Length==expectedWidth)rows.Add(data);}
 void Complete(){armed=false;done=true;stateText=lastFormat+" complete · save as PNG";}
 public void SourceChanged(string reason){
  lock(gate){
   if(!armed||replayCancellation is not null)return;
   armed=false;tones=null;stateText=reason+" · retained decoded lines.";
  }
 }
 void StopDecode(){
  lock(gate){
   if(replayCancellation is { } replay){
    armed=false;tones=null;replay.Cancel();stateText="Replay stopped · retained decoded lines.";
   }else if(armed){
    armed=false;tones=null;stateText="Stopped by listener · retained decoded lines.";
   }
  }
  RefreshPreview();
 }
 async Task ChooseWav(){
  using var dialog=new OpenFileDialog{Filter="WAV audio (*.wav)|*.wav",CheckFileExists=true,Multiselect=false};
  if(dialog.ShowDialog(this)!=DialogResult.OK)return;
  await ReplayWav(dialog.FileName);
 }
 async Task ReplayWav(string path){
  using var request=new CancellationTokenSource();
  Arm(request);
  string? failure=null;
  try{
   double skip=(double)wavOffset.Value;
   await Task.Run(()=>WavReplay.Play(path,skip,pcm=>PushReplay(request,pcm),request.Token));
  }catch(OperationCanceledException) when(request.IsCancellationRequested){}
  catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){
   failure=ex.Message;
  }finally{
   lock(gate){
    if(ReferenceEquals(replayCancellation,request)){
     armed=false;tones=null;replayCancellation=null;
     if(!request.IsCancellationRequested){
      if(failure is not null)stateText="Could not decode WAV: "+failure;
      else if(rows.Count==0)stateText="No image decoded. Check the mode and WAV start time.";
      else if(!done)stateText="End of WAV · decoded lines retained.";
     }
    }
   }
   if(!IsDisposed&&Visible)RefreshPreview();
  }
 }
 bool PushReplay(CancellationTokenSource request,byte[] pcm){
  lock(gate){
   if(!ReferenceEquals(replayCancellation,request)||!armed||request.IsCancellationRequested)return false;
   tones?.Push(pcm);return armed;
  }
 }
 public void ServicePreviewCheck(string? path){
  using var replay=new CancellationTokenSource();
  Arm(replay);
  using var wave=new MemoryStream();
  using(var writer=new BinaryWriter(wave,Encoding.ASCII,true)){
   const int rate=24000;
   const int lines=120;
   const int frameLength=rate/2;
   const int bytes=lines*frameLength*4;
   writer.Write("RIFF"u8);writer.Write(bytes+36);writer.Write("WAVEfmt "u8);
   writer.Write(16);writer.Write((short)1);writer.Write((short)2);writer.Write(rate);writer.Write(rate*4);
   writer.Write((short)4);writer.Write((short)16);writer.Write("data"u8);writer.Write(bytes);
   double phase=0;
   for(int y=0;y<lines;y++){
    for(int x=0;x<frameLength;x++){
     int block=(x/1000+y/16)%4;
     phase+=2*Math.PI*(1500+block*260)/rate;
     var sample=(short)(Math.Sin(phase)*12000);
     writer.Write(sample);writer.Write(sample);
    }
   }
  }
  wave.Position=0;
  WavReplay.Play(wave,0,pcm=>PushReplay(replay,pcm),replay.Token);
  lock(gate){
   replayCancellation=null;armed=false;tones=null;stateText="Synthetic WAV replay · not received over the air";
   if(rows.Count<100)throw new InvalidOperationException("Image Desk did not decode the expected WAV lines.");
  }
  RefreshPreview();
  if(picture.Image is null||!save.Enabled)throw new InvalidOperationException("Image Desk failed to display synthetic fax audio.");
  if(string.IsNullOrWhiteSpace(path))return;
  using var bmp=new Bitmap(Width,Height);
  DrawToBitmap(bmp,new Rectangle(Point.Empty,Size));
  var name=Path.Combine(Path.GetDirectoryName(path)??".",Path.GetFileNameWithoutExtension(path)+"-imagedesk.png");
  bmp.Save(name,ImageFormat.Png);
 }
 public void Receive(byte[] pcm){
  if(!armed)return;
  lock(gate){if(armed&&replayCancellation is null)tones?.Push(pcm);}
 }
 (int[][] Rows,int Width,string Status,bool Active,bool IsFax,bool Complete,string Format,int Total) Snapshot(){
  lock(gate)return(rows.ToArray(),expectedWidth,stateText,armed||replayCancellation is not null,fax,done,lastFormat,expectedHeight);
 }
 void RefreshPreview(){
  var s=Snapshot();
  mode.Enabled=start.Enabled=openWav.Enabled=wavOffset.Enabled=tune.Enabled=!s.Active;
  stop.Enabled=s.Active;save.Enabled=s.Rows.Length>0;align.Enabled=s.IsFax;
  empty.Visible=s.Rows.Length==0;
  if(empty.Visible)empty.Text=s.Active?"Waiting for image data…":"No image yet\nStart a live capture or open a WAV.";
  state.Text=s.Rows.Length==0?s.Status:s.Status+
   (s.IsFax?$"   [{s.Rows.Length} lines]":$"   [{s.Rows.Length}/{s.Total} lines]");
  if(s.Rows.Length==renderedCount&&!redraw)return;
  redraw=false;renderedCount=s.Rows.Length;
  var old=picture.Image;
  if(s.Rows.Length==0){picture.Image=null;picture.Size=new Size(0,0);old?.Dispose();return;}
  int w=Math.Clamp(viewport.ClientSize.Width-29,120,850);
  if(!s.IsFax)w=Math.Min(w,s.Width*2);
  int h=Math.Max(1,(int)Math.Round(s.Rows.Length*(double)w/s.Width));
  picture.Image=Draw(s.Rows,s.Width,w,h,s.IsFax?align.Value:0);
  picture.Size=new Size(w,h);old?.Dispose();
 }
 static Bitmap Draw(int[][] rows,int rawWidth,int w,int h,int shift){
  var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb);
  var mark=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
  try{
   var col=new int[w];int[] xMap=Enumerable.Range(0,w).Select(x=>(x*rawWidth/w+shift+rawWidth)%rawWidth).ToArray();
   for(int y=0;y<h;y++){
    var source=rows[y*rows.Length/h];
    for(int x=0;x<w;x++)col[x]=source[xMap[x]];
    Marshal.Copy(col,0,IntPtr.Add(mark.Scan0,y*mark.Stride),w);
   }
  }finally{bmp.UnlockBits(mark);}
  return bmp;
 }
 void Save(){
  var s=Snapshot();if(s.Rows.Length==0)return;
  string tag=s.Format.ToLowerInvariant().Replace(' ','-');
  using var dialog=new SaveFileDialog{Filter="PNG image (*.png)|*.png",FileName=$"undercroft-{tag}-{DateTime.UtcNow:yyyyMMdd-HHmmss}Z.png",OverwritePrompt=true};
  if(dialog.ShowDialog(this)!=DialogResult.OK)return;
  try{using var final=Draw(s.Rows,s.Width,s.Width,s.Rows.Length,s.IsFax?align.Value:0);final.Save(dialog.FileName,ImageFormat.Png);state.Text="Saved "+Path.GetFileName(dialog.FileName);}
  catch(Exception e) when(e is IOException or UnauthorizedAccessException or ExternalException){MessageBox.Show(this,e.Message,"Could not save image");}
 }
 protected override void Dispose(bool disposing){
  if(disposing){render.Stop();render.Dispose();lock(gate){armed=false;tones=null;replayCancellation?.Cancel();}picture.Image?.Dispose();}
  base.Dispose(disposing);
 }
}
