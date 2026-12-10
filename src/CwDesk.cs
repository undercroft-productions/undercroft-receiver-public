using NAudio.Wave;
using Undercroft.Cw;
using Undercroft.Images;

partial class ConsoleWindow {
 CwDesk? cwDesk;
 void CwSourceChanged(string reason)=>cwDesk?.SourceChanged(reason);
}

sealed class CwDesk : UserControl {
 readonly object gate=new();
 readonly string tapes;
 readonly Func<bool> canListen;
 readonly NumericUpDown tone=new(){Minimum=350,Maximum=1050,Increment=25,Value=600,Width=74};
 readonly NumericUpDown speed=new(){Minimum=8,Maximum=32,Value=18,Width=62};
 readonly Button live=ConsoleWindow.NewDeskButton(),wav=ConsoleWindow.NewDeskButton(),practice=ConsoleWindow.NewDeskButton(),stop=ConsoleWindow.NewDeskButton();
 readonly CheckBox hide=new(){Text="Hide decoded text",AutoSize=true};
 readonly TextBox transcript=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill};
 readonly Label state=new(){AutoSize=true};
 readonly CwToneStrip strip=new(){Dock=DockStyle.Fill,Height=91};
 readonly System.Windows.Forms.Timer timer=new(){Interval=120};
 readonly string[] drills=["CQ CQ DE RAVEN","VVV TEST 123","HELLO BALTIMORE","CQ DE UNDERCROFT","GOOD EVENING 73"];
 CancellationTokenSource? job;
 CwDecoder? decoder;
 bool liveArmed;
 string caption="Ready. Choose live receiver audio, an Aircheck, or a practice sample.";
 int shown=-1;
 bool wasHidden;
 string? practiceAnswer;
 public CwDesk(string tapes,Func<bool> canListen){
  this.tapes=tapes;this.canListen=canListen;
  AccessibleName="CW Desk";Font=new Font("Segoe UI",9.5f);
  AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  BackColor=ConsoleWindow.Ink;ForeColor=ConsoleWindow.Paper;
  transcript.BackColor=ConsoleWindow.SurfaceForImages;transcript.ForeColor=ConsoleWindow.Paper;
  transcript.Font=new Font("Consolas",15);transcript.AccessibleName="Decoded Morse text";
  var hidden=new Label{Dock=DockStyle.Fill,Text="Text hidden. Listen for the rhythm, then uncheck Hide decoded text to compare.",
   TextAlign=ContentAlignment.MiddleCenter,Padding=new Padding(18),ForeColor=ConsoleWindow.Paper,Visible=false};
  var output=new Panel{Dock=DockStyle.Fill,BackColor=ConsoleWindow.SurfaceForImages,MinimumSize=new Size(0,48)};
  output.Controls.Add(transcript);output.Controls.Add(hidden);
  var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(8)};
  for(int i=0;i<5;i++)shell.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));
  shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  var controls=Bar();
  foreach(var (button,label) in new[]{(live,"Decode live"),(wav,"Open WAV…"),(practice,"Practice sample"),(stop,"Stop")}) {
   ConsoleWindow.StyleDeskButton(button,label);
   controls.Controls.Add(button);
  }
  hide.Margin=new Padding(8,7,3,3);controls.Controls.Add(hide);shell.Controls.Add(controls,0,0);
  var options=Bar();
  ConsoleWindow.StyleDeskInput(tone,"Target audio pitch in hertz");
  ConsoleWindow.StyleDeskInput(speed,"Starting Morse speed in words per minute");
  options.Controls.AddRange(new Control[]{Legend("Tone (Hz)"),tone,Legend("Starting WPM"),speed});
  shell.Controls.Add(options,0,1);
  var spectrum=new Panel{Height=70,Dock=DockStyle.Fill,Margin=new Padding(3,4,3,7)};spectrum.Controls.Add(strip);
  shell.Controls.Add(spectrum,0,2);shell.Controls.Add(output,0,3);
  ConsoleWindow.LayoutDeskStatus(state);
  shell.Controls.Add(state,0,4);Controls.Add(shell);
  strip.Selected+=(hz)=>{if(tone.Enabled)tone.Value=hz;};
  hide.CheckedChanged+=(_,_)=>{
   transcript.Visible=!hide.Checked;hidden.Visible=hide.Checked;
   if(hide.Checked)transcript.Clear();
   ShowState();
  };
  tone.ValueChanged+=(_,_)=>ChangeDetector();
  speed.ValueChanged+=(_,_)=>ChangeDetector();
  live.Click+=(_,_)=>StartLive();stop.Click+=(_,_)=>StopWork("Stopped.");
  wav.Click+=async(_,_)=>{
   using var pick=new OpenFileDialog{Filter="WAV audio (*.wav)|*.wav",CheckFileExists=true};
   if(Directory.Exists(tapes))pick.InitialDirectory=tapes;
   if(pick.ShowDialog(this)==DialogResult.OK)
    await PlayFile((push,token)=>WavReplay.Play(pick.FileName,0,push,token),"Playing Aircheck WAV");
  };
  practice.Click+=async(_,_)=>{
   hide.Checked=true;
   var phrase=drills[Random.Shared.Next(drills.Length)];
   int pitch=(int)tone.Value,wpm=(int)speed.Value;
   await PlayFile((push,token)=>CwDecoder.Practice(phrase,pitch,wpm,push,token),"Practice tone",phrase);
  };
  timer.Tick+=(_,_)=>ShowState();
  VisibleChanged+=(_,_)=>{if(Disposing||IsDisposed)return;timer.Enabled=Visible;if(Visible)ShowState();};
  ShowState();
 }
 internal void VerifyPreview(){
  PerformLayout();
  const string expected="CQ 73";
  var test=NewDecoder();
  CwDecoder.Practice(expected,(int)tone.Value,(int)speed.Value,b=>{test.Push(b);return true;},default);
  test.Finish();
  lock(gate){decoder=test;practiceAnswer=expected;}
  hide.Checked=true;
  if(transcript.Visible||transcript.TextLength!=0)throw new InvalidOperationException("CW practice answer is exposed.");
  hide.Checked=false;
  ShowState();
  if(!transcript.Visible||!transcript.Text.Contains("Sent: CQ 73")||!transcript.Text.Contains("Decoded: CQ 73"))
   throw new InvalidOperationException("CW practice answer did not reveal.");
  foreach(var element in new Control[]{live,wav,practice,stop,tone,speed,transcript,state}){
   if(element.Width<1||element.Height<1||!element.Parent!.ClientRectangle.Contains(element.Bounds))
    throw new InvalidOperationException("CW Desk control does not fit: "+(element.AccessibleName??element.Text));
  }
 }
 protected override void Dispose(bool disposing){
  if(disposing){timer.Stop();timer.Dispose();StopWork("Closed.",false);}
  base.Dispose(disposing);
 }
 static FlowLayoutPanel Bar()=>ConsoleWindow.DeskRow();
 static Label Legend(string value)=>new(){Text=value,AutoSize=true,Margin=new Padding(4,7,4,0)};
 CwDecoder NewDecoder()=>new((int)tone.Value,(int)speed.Value);
 void StartLive(){
  if(!canListen()){caption="Start a native receiver that supplies 12 kHz audio, then select Decode live.";ShowState();return;}
  StopWork("",false);
  lock(gate){decoder=NewDecoder();liveArmed=true;caption="Live · center a CW tone in the highlighted pitch.";}
  practiceAnswer=null;shown=-1;ShowState();
 }
 void ChangeDetector(){
  lock(gate){
   if(liveArmed){decoder=NewDecoder();shown=-1;caption="Live · decoder restarted at the new pitch or speed.";}
  }
  ShowState();
 }
 public void Receive(byte[] pcm){lock(gate){if(liveArmed)decoder?.Push(pcm);}}
 public void SourceChanged(string reason){
  lock(gate){if(!liveArmed)return;liveArmed=false;decoder?.Finish();caption=reason+" · start a new live decode when ready.";}
  ShowState();
 }
 void StopWork(string message,bool refresh=true){
  job?.Cancel();
  lock(gate){if(liveArmed)decoder?.Finish();liveArmed=false;caption=message;}
  if(refresh)ShowState();
 }
 async Task PlayFile(Action<Func<byte[],bool>,CancellationToken> read,string label,string? answer=null){
  if(job is not null)return;
  StopWork("",false);
  using var cancel=new CancellationTokenSource();
  var take=NewDecoder();
  job=cancel;practiceAnswer=null;
  lock(gate){decoder=take;shown=-1;caption=label+" · pitch and speed are fixed for this replay.";}
  ShowState();
  string result="Finished. Unhide text to check your copy.";
  try{
   await Task.Run(()=>{
    var buffer=new BufferedWaveProvider(new WaveFormat(CwDecoder.Rate,16,1)){BufferDuration=TimeSpan.FromMilliseconds(600)};
    using var playback=new WaveOutEvent{DesiredLatency=120,NumberOfBuffers=3};
    playback.Init(buffer);playback.Volume=.38f;playback.Play();
    void WaitWhile(Func<bool> pending){
     while(pending()){
      cancel.Token.ThrowIfCancellationRequested();
      if(playback.PlaybackState!=PlaybackState.Playing)throw new InvalidOperationException("Audio output stopped.");
      if(cancel.Token.WaitHandle.WaitOne(15))cancel.Token.ThrowIfCancellationRequested();
     }
    }
    read(pcm=>{
     WaitWhile(()=>buffer.BufferedDuration.TotalMilliseconds>120);
     lock(gate)take.Push(pcm);
     buffer.AddSamples(pcm,0,pcm.Length);
     return true;
    },cancel.Token);
    WaitWhile(()=>buffer.BufferedBytes>0);
    cancel.Token.WaitHandle.WaitOne(playback.DesiredLatency);
    cancel.Token.ThrowIfCancellationRequested();
   },cancel.Token);
   practiceAnswer=answer;
  }catch(OperationCanceledException){result="Stopped.";}
  catch(Exception ex){result="Could not play audio: "+ex.Message;}
  finally{
   job=null;
   lock(gate){take.Finish();caption=result;}
   if(!IsDisposed&&Visible)ShowState();
  }
 }
 void ShowState(){
  if(IsDisposed||Disposing)return;
  int version,wpm;bool keyed,receiving;
  string? next=null,status;
  lock(gate){
   version=decoder?.Version??0;wpm=decoder?.Wpm??(int)speed.Value;
   keyed=decoder?.KeyDown??false;receiving=liveArmed;
   if(decoder is not null)decoder.Levels.CopyTo(strip.Levels,0);
   if(!hide.Checked&&(shown!=version||wasHidden||practiceAnswer is not null)){
    next=decoder?.Transcript??"";
    if(practiceAnswer is not null)next="Sent: "+practiceAnswer+Environment.NewLine+"Decoded: "+next;
   }
   status=caption;
  }
  if(next is not null&&transcript.Text!=next){transcript.Text=next;transcript.SelectionStart=transcript.TextLength;transcript.ScrollToCaret();}
  wasHidden=hide.Checked;shown=version;
  bool replay=job is not null;
  live.Enabled=!replay&&!receiving;stop.Enabled=receiving||(job is {IsCancellationRequested:false});
  wav.Enabled=practice.Enabled=!replay;tone.Enabled=speed.Enabled=!replay;
  state.Text=$"{(receiving||replay?$"≈ {wpm} WPM  /  {(keyed?"TONE":"QUIET")}  ·  ":"")}{status}";
  strip.SelectedPitch=(int)tone.Value;strip.Invalidate();
 }
}

sealed class CwToneStrip : Control {
 public double[] Levels {get;}=new double[CwDecoder.Pitches.Length];
 [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
 internal int SelectedPitch{get;set;}=600;
 public event Action<int>? Selected;
 public CwToneStrip(){DoubleBuffered=true;AccessibleName="CW audio spectrum. Use the Tone field to choose a pitch.";}
 protected override void OnMouseDown(MouseEventArgs e){
  base.OnMouseDown(e);
  if(e.Button==MouseButtons.Left&&Width>16)Selected?.Invoke(CwDecoder.Pitches[Math.Clamp((e.X-8)*Levels.Length/(Width-16),0,Levels.Length-1)]);
 }
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e);
  var g=e.Graphics;g.Clear(ConsoleWindow.SurfaceForImages);
  float col=Math.Max(1,(Width-16f)/Levels.Length),bottom=Height-23;
  using var green=new SolidBrush(ConsoleWindow.Active);using var blue=new SolidBrush(Color.SteelBlue);
  using var grid=new Pen(ConsoleWindow.Rule);
  for(int i=0;i<Levels.Length;i++){
   float x=8+i*col;
   bool selected=Math.Abs(CwDecoder.Pitches[i]-SelectedPitch)<=25;
   if(selected)g.DrawRectangle(grid,x,3,Math.Max(1,col-1),bottom);
   float h=(float)Levels[i]*Math.Max(1,bottom-6);
   if(h>1)g.FillRectangle(selected?green:blue,x+2,bottom-h,Math.Max(1,col-4),h);
   if(i%3==0||i==Levels.Length-1)g.DrawString(CwDecoder.Pitches[i].ToString(),Font,green,x,bottom+1);
  }
 }
}
