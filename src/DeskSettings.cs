using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Text.Json;

internal sealed record DeskPreferences(bool WeatherEnabled=false, WeatherPlace? Place=null, bool Fahrenheit=true, bool KeepOnTop=false, bool ScrollReceiverDetails=true);

partial class ConsoleWindow {
 readonly Button deskSettingsButton=ButtonFor("Settings");
 readonly WeatherDisplay weatherReadout=new(){AutoSize=false,AutoEllipsis=true,UseMnemonic=false};
 readonly System.Windows.Forms.Timer weatherTimer=new(){Interval=15*60*1000};
 DeskPreferences deskPreferences=new();
 WeatherReading? latestWeather;
 DateTimeOffset? weatherUpdated;
 CancellationTokenSource? weatherRequest;
 string weatherProblem="";
 static string DeskFile=>Path.Combine(Data,"desk-settings.json");
 static readonly bool UiSmoke=Environment.GetCommandLineArgs().Contains("--smoke-ui");

 void InitializeDesk(){
  try{
   if(!UiSmoke&&File.Exists(DeskFile)&&JsonSerializer.Deserialize<DeskPreferences>(File.ReadAllText(DeskFile)) is { } found)
    deskPreferences=found.Place is { } saved&&!UsableWeatherPlace(saved)?found with{Place=null,WeatherEnabled=false}:found;
  }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
  TopMost=deskPreferences.KeepOnTop;receiverStatus.UseMotion(deskPreferences.ScrollReceiverDetails);
  UpdateWeatherReadout();
  weatherTimer.Tick+=async(_,_)=>await RefreshWeather();
  Shown+=async(_,_)=>{if(!UiSmoke){weatherTimer.Start();await RefreshWeather();}};
  Disposed+=(_,_)=>{weatherRequest?.Cancel();weatherTimer.Dispose();};
 }
 static bool UsableWeatherPlace(WeatherPlace p)=>!string.IsNullOrWhiteSpace(p.Label)&&p.Label.Length<=300&&
  double.IsFinite(p.Latitude)&&double.IsFinite(p.Longitude)&&p.Latitude is >= -90 and <= 90&&p.Longitude is >= -180 and <= 180;

 static string Metrics(WeatherReading? w,bool fahrenheit)=>string.Join("  ·  ",new[]{w?.FeelsLikeText(fahrenheit),w?.WindText(fahrenheit)}.OfType<string>());

 sealed class WeatherDisplay:Label {
  bool active,fahrenheit,stale;
  WeatherReading? reading;
  string place="";
  const string Credit="Open-Meteo";
  internal WeatherDisplay(){
   SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.Selectable,true);
   AccessibleRole=AccessibleRole.Link;
   Click+=(_,_)=>OpenCredit();
   KeyDown+=(_,e)=>{if(e.KeyCode is Keys.Enter or Keys.Space){e.SuppressKeyPress=true;OpenCredit();}};
   GotFocus+=(_,_)=>Invalidate();LostFocus+=(_,_)=>Invalidate();
  }
  void OpenCredit(){
   if(!active||reading is null)return;
   try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LocalWeather.ForecastCreditUrl){UseShellExecute=true});}
   catch(System.ComponentModel.Win32Exception){MessageBox.Show(this,LocalWeather.ForecastCreditUrl,"Weather data: Open-Meteo");}
  }
  internal void SetReading(bool active,WeatherReading? reading,bool fahrenheit,string place,bool stale){
   this.active=active;this.reading=reading;this.fahrenheit=fahrenheit;this.place=place;this.stale=stale;
   TabStop=active&&reading is not null;Cursor=TabStop?Cursors.Hand:Cursors.Default;
   Invalidate();
  }
  protected override void OnPaint(PaintEventArgs e){
   if(!active||ClientSize.Width<1||ClientSize.Height<1)return;
   var g=e.Graphics;
   int P(int n)=>(int)Math.Round(n*DeviceDpi/96.0);
   int w=ClientSize.Width,h=ClientSize.Height;
   if(w<P(112)||h<P(29)){
    string text=reading is { } compact?$"{compact.TemperatureText(fahrenheit)} · {Credit}":Text;
    Draw(text,Font,ForeColor,0,0,w,h);return;
   }
   // Illuminate the weather legend from behind the glass, without a perimeter.
   int lampWidth=Math.Min(w+P(22),P(360));
   EllipseGlow(g,new Rectangle(-P(14),-P(14),lampWidth,h+P(28)),Color.FromArgb(39,132,172),52);
   EllipseGlow(g,new Rectangle(-P(6),P(1),Math.Min(P(146),w),Math.Max(2,h-P(2))),Color.FromArgb(65,181,227),35);
   int left=P(8);
   var bright=Color.FromArgb(173,227,250);
   var secondary=Color.FromArgb(157,184,194);
   var annotation=Color.FromArgb(236,182,97);
   using var big=new Font(Font.FontFamily,16f,FontStyle.Bold);
   using var small=new Font(Font.FontFamily,8f,FontStyle.Regular);
   using var creditFont=new Font(small,FontStyle.Underline);
   if(reading is not { } wx){
    Draw(stale?"Weather unavailable":"Getting weather",Font,bright,left,P(2),w-left-P(5),h/2);
    Draw(place,small,secondary,left,h/2,w-left-P(5),h-h/2);
    return;
   }
   if(w>=P(185)){
    DrawIcon(g,left,h/2,DeviceDpi/96f,wx,bright);
    left+=P(29);
   }
   string temp=wx.TemperatureText(fahrenheit);
   var tempW=TextRenderer.MeasureText(g,temp,big,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width+P(3);
   if(w-left-tempW<P(65)){
    Draw($"{temp}  ·  {wx.Conditions}",Font,bright,P(8),0,w-P(10),h/2);
    Draw(Credit,creditFont,bright,P(8),h/2,w-P(10),h-h/2);
    return;
   }
   Draw(temp,big,bright,left,0,tempW,h);
   left+=tempW+P(7);
   Draw(wx.Conditions,Font,bright,left,P(2),w-left-P(6),h/2);
   string info=stale?place+"  ·  Last update":place;
   string metrics=Metrics(wx,fahrenheit);
   const TextFormatFlags measure=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
   int creditWidth=TextRenderer.MeasureText(g,Credit,creditFont,Size.Empty,measure).Width+P(2);
   int creditX=w-creditWidth-P(6);
   int available=creditX-left-P(7);
   if(!stale&&metrics.Length>0){
    string both=info.Length>0?info+"  ·  "+metrics:metrics;
    if(TextRenderer.MeasureText(g,both,small,Size.Empty,measure).Width<=available)info=both;
    else if(wx.FeelsLikeText(fahrenheit) is { } feels){
     string shortInfo=info.Length>0?info+"  ·  "+feels:feels;
     if(TextRenderer.MeasureText(g,shortInfo,small,Size.Empty,measure).Width<=available)info=shortInfo;
    }
   }
   Draw(info,small,stale?annotation:secondary,left,h/2,available,h-h/2);
   Draw(Credit,creditFont,bright,creditX,h/2,creditWidth,h-h/2);
   if(Focused)ControlPaint.DrawFocusRectangle(g,new Rectangle(creditX,h/2,creditWidth,h-h/2));
   void Draw(string text,Font font,Color color,int x,int y,int width,int height){
    if(width>0&&height>0)TextRenderer.DrawText(g,text,font,new Rectangle(x,y,width,height),color,
     TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
   }
  }
  static void DrawIcon(Graphics g,int left,int mid,float scale,WeatherReading wx,Color color){
   var state=g.Save();
   try{
    float d=scale;
    g.TranslateTransform(left,mid);
    g.ScaleTransform(d,d);
    g.SmoothingMode=SmoothingMode.AntiAlias;
    using var p=new Pen(color,1.2f){StartCap=LineCap.Round,EndCap=LineCap.Round};
    if(wx.Code<=1){
     if(wx.IsDay){
      g.DrawEllipse(p,6,-5,10,10);
      for(int n=0;n<8;n++){
       double a=n*Math.PI/4;
       g.DrawLine(p,11+(float)Math.Cos(a)*8,(float)Math.Sin(a)*8,11+(float)Math.Cos(a)*10,(float)Math.Sin(a)*10);
      }
     }else{
      using var moon=new GraphicsPath();
      moon.AddBezier(new PointF(16,-8),new PointF(1,-10),new PointF(1,12),new PointF(18,7));
      moon.AddBezier(new PointF(18,7),new PointF(10,5),new PointF(10,-3),new PointF(16,-8));
      moon.CloseFigure();g.DrawPath(p,moon);
     }
    }else if(wx.Code is 45 or 48){
     g.DrawLine(p,3,-5,19,-5);g.DrawLine(p,6,0,21,0);g.DrawLine(p,3,5,16,5);
    }else{
     using var cloud=new GraphicsPath();
     cloud.AddBezier(new PointF(7,3),new PointF(0,3),new PointF(1,-4),new PointF(7,-4));
     cloud.AddBezier(new PointF(7,-4),new PointF(8,-11),new PointF(17,-10),new PointF(17,-4));
     cloud.AddBezier(new PointF(17,-4),new PointF(24,-4),new PointF(25,3),new PointF(19,3));
     cloud.CloseFigure();g.DrawPath(p,cloud);
     if(wx.Code>=51){g.DrawLine(p,8,6,6,9);g.DrawLine(p,14,6,12,9);g.DrawLine(p,20,6,18,9);}
    }
   }finally{g.Restore(state);}
  }
 }

 void UpdateWeatherReadout(){
  bool opted=deskPreferences.WeatherEnabled&&deskPreferences.Place is { };
  string fullCity=deskPreferences.Place?.Label??"";
  string city=fullCity.Split(',',2)[0];
  string reading=latestWeather is { } w?$"{w.TemperatureText(deskPreferences.Fahrenheit)}  ·  {w.Conditions}": "";
  weatherReadout.Text=!opted?"":reading.Length>0?reading+(weatherProblem.Length>0?"  ·  Last update":"")+"  /  "+city
   :weatherProblem.Length>0?"Weather unavailable  /  "+city:"Getting weather  /  "+city;
  weatherReadout.SetReading(opted,latestWeather,deskPreferences.Fahrenheit,city,weatherProblem.Length>0);
  string metrics=Metrics(latestWeather,deskPreferences.Fahrenheit);
  weatherReadout.AccessibleName=opted&&latestWeather is not null?"Local weather · open Open-Meteo attribution":"Local weather";
  weatherReadout.AccessibleDescription=weatherReadout.Text+(metrics.Length>0?". "+metrics:"");
  details.SetToolTip(weatherReadout,opted?weatherReadout.Text+(metrics.Length>0?"\n"+metrics:"")+"\n"+fullCity+(weatherUpdated is { } stamp?$"\nUpdated {stamp.LocalDateTime:g}.":"")+
   (weatherProblem.Length>0?"\n"+weatherProblem:"")+"\nWeather data: Open-Meteo.":"");
 }
 async Task RefreshWeather(){
  if(UiSmoke||closing||IsDisposed||!deskPreferences.WeatherEnabled||deskPreferences.Place is not { } location||weatherRequest is not null)return;
  using var request=new CancellationTokenSource();
  weatherRequest=request;
  try{
   var next=await LocalWeather.ReadAsync(location,request.Token);
   if(request.IsCancellationRequested||IsDisposed||closing||deskPreferences.Place!=location)return;
   latestWeather=next;weatherUpdated=DateTimeOffset.Now;weatherProblem="";UpdateWeatherReadout();
  }catch(OperationCanceledException) when(request.IsCancellationRequested){}
  catch(Exception ex) when(ex is IOException or InvalidDataException or TimeoutException or HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or ArgumentException){
   if(!request.IsCancellationRequested&&!IsDisposed&&!closing){weatherProblem="The last weather refresh failed. Updates retry every 15 minutes.";UpdateWeatherReadout();}
  }finally{if(ReferenceEquals(weatherRequest,request))weatherRequest=null;}
 }
 bool SaveDesk(DeskPreferences prefs){
  try{
   Directory.CreateDirectory(Data);
   File.WriteAllText(DeskFile+".tmp",JsonSerializer.Serialize(prefs));
   File.Move(DeskFile+".tmp",DeskFile,true);
  }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
   PaintState("Settings could not be saved.");return false;
  }
  bool changed=deskPreferences.Place!=prefs.Place||deskPreferences.WeatherEnabled!=prefs.WeatherEnabled;
  deskPreferences=prefs;TopMost=prefs.KeepOnTop;receiverStatus.UseMotion(prefs.ScrollReceiverDetails);
  if(changed){
   var prior=weatherRequest;weatherRequest=null;prior?.Cancel();
   latestWeather=null;weatherUpdated=null;weatherProblem="";
  }
  UpdateWeatherReadout();
  if(changed)_=RefreshWeather();
  return true;
 }
 void ShowDeskSettings(){
  using var pane=new SettingsPane(deskPreferences,ScannerSetup,ShowFeedOptions,ShowBackupRestore,VerifyWeatherLookup);
  if(pane.ShowDialog(this)==DialogResult.OK&&pane.Result is { } selected&&SaveDesk(selected))PaintState("Settings saved.");
 }
 static Task<IReadOnlyList<WeatherPlace>> VerifyWeatherLookup(string query,CancellationToken cancellationToken)
  =>LocalWeather.ResolveAsync(query,cancellationToken);
 void CopyTuning(){
  var value=$"{Format(tuned)} kHz {activeMode}";
  try {Clipboard.SetText(value);PaintState("Copied "+value+".");}
  catch(ExternalException){PaintState("Windows clipboard is busy. Try again.");}
 }
 internal void VerifyDeskSettings(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_UI_PREVIEW") is not {Length:>0} path)return;
  var previous=deskPreferences;
  deskPreferences=new(true,new WeatherPlace("Baltimore, Maryland, US",39.29,-76.61),true,false);
  latestWeather=new WeatherReading(3,3,true,1,17);UpdateWeatherReadout();
  if(!weatherReadout.Text.Contains("37",StringComparison.Ordinal)||!weatherReadout.Text.Contains("Baltimore",StringComparison.Ordinal)||!weatherReadout.TabStop||weatherReadout.AccessibleRole!=AccessibleRole.Link)
   throw new InvalidOperationException("The local weather faceplate did not render the sample reading.");
  using(var face=new Bitmap(Width,Height)){
   DrawToBitmap(face,new Rectangle(Point.Empty,Size));
   face.Save(Path.Combine(Path.GetDirectoryName(path)!,"undercroft-ui-weather.png"),System.Drawing.Imaging.ImageFormat.Png);
  }
  using(var demo=new SettingsPane(deskPreferences,()=>{},()=>{},()=>{},(_,_)=>Task.FromResult<IReadOnlyList<WeatherPlace>>(new[]{deskPreferences.Place!}))){
   demo.Show(this);demo.VerifyLocationRow();demo.Refresh();
   using var bmp=new Bitmap(demo.Width,demo.Height);
   demo.DrawToBitmap(bmp,new Rectangle(Point.Empty,demo.Size));
   bmp.Save(Path.Combine(Path.GetDirectoryName(path)!,"undercroft-ui-settings.png"),System.Drawing.Imaging.ImageFormat.Png);
   demo.Close();
  }
  deskPreferences=previous;latestWeather=null;UpdateWeatherReadout();
 }
 sealed class SettingsPane : Form {
  readonly CheckBox showWeather=new(){Text="Show local weather in the header",AutoSize=true};
  readonly CheckBox keepOnTop=new(){Text="Keep the receiver above other windows",AutoSize=true};
  readonly CheckBox scrollReceiverDetails=new(){Text="Scroll long receiver details",AutoSize=true};
  readonly TextBox location=new(){PlaceholderText="US ZIP or city, region",Dock=DockStyle.Fill,MaxLength=100};
  readonly ComboBox choices=new PanelCombo(){Dock=DockStyle.Fill,DropDownWidth=380,DropDownStyle=ComboBoxStyle.DropDownList};
  readonly ComboBox units=new PanelCombo(){Width=125,DropDownStyle=ComboBoxStyle.DropDownList};
  readonly Button find=ButtonFor("Find");
  readonly Label hint=new(){Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
  readonly Panel settingsSurface=new(){Dock=DockStyle.Fill,AutoScroll=true,BackColor=PanelInk};
  readonly Label weatherSection=new(),listeningSection=new(),unitsCaption=new(),attribution=new(),shortcuts=new();
  readonly Panel sectionRule=new(){BackColor=Rule};
  readonly Button scannerButton=ButtonFor("Scanner settings…"),feedsButton=ButtonFor("Data sources…"),backupButton=ButtonFor("Backup & restore…"),
   apply=ButtonFor("Apply"),back=ButtonFor("Cancel");
  bool fittingSettings;
  Control[] settingsRows=Array.Empty<Control>();
  readonly CancellationTokenSource lifetime=new();
  WeatherPlace? picked;
  bool locating,settingsDisposed;
  internal DeskPreferences? Result {get;private set;}
  internal SettingsPane(DeskPreferences prefs,Action scanner,Action feeds,Action backup,Func<string,CancellationToken,Task<IReadOnlyList<WeatherPlace>>> lookup){
   Text="Undercroft Receiver · Settings";BackColor=Ink;ForeColor=Paper;Font=new Font("Segoe UI",10);
   StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.Dpi;MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;
   ClientSize=new Size(594,438);AutoScaleDimensions=new SizeF(96,96);
   FormBorderStyle=FormBorderStyle.FixedDialog;
   void Caption(Label label,string caption,Color color,Font font){
    label.Text=caption;label.AutoSize=false;label.TextAlign=ContentAlignment.MiddleLeft;label.Font=font;
    label.ForeColor=color;label.UseMnemonic=false;label.Margin=Padding.Empty;
   }
   Caption(weatherSection,"01  /  LOCAL WEATHER",Active,HeaderCaps);
   Caption(listeningSection,"02  /  LISTENING",Active,HeaderCaps);
   Caption(unitsCaption,"Temperature units",Dim,SmallUi);
   Caption(attribution,"Weather: Open-Meteo (CC BY 4.0). Place lookup: GeoNames via Open-Meteo, or Zippopotam.us. No device location.",Dim,SmallUi);
   Caption(shortcuts,"Ctrl+, Settings    ·    Ctrl+L Tune    ·    Ctrl+Shift+C Copy frequency",Dim,SmallUi);
   Caption(hint,"",Dim,SmallUi);hint.AutoEllipsis=true;
   foreach(var c in new Control[]{showWeather,keepOnTop,scrollReceiverDetails,location,choices,units,find,hint,settingsSurface})
    if(c!=settingsSurface)c.Dock=DockStyle.None;
   location.AccessibleName="US ZIP or city, region";
   location.BackColor=ControlInk;location.ForeColor=Paper;location.BorderStyle=BorderStyle.FixedSingle;
   choices.AccessibleName="Matching towns and cities";choices.DisplayMember=nameof(WeatherPlace.Label);
   units.AccessibleName="Temperature units";units.Items.AddRange(new object[]{"Fahrenheit","Celsius"});units.SelectedIndex=prefs.Fahrenheit?0:1;
   foreach(var combo in new[]{choices,units}){combo.BackColor=ControlInk;combo.ForeColor=Paper;DesignCombo(combo);combo.HandleCreated+=(_,_)=>UseDarkChrome(combo);}
   foreach(var box in new[]{showWeather,keepOnTop,scrollReceiverDetails}){box.ForeColor=Paper;box.Margin=Padding.Empty;}
   foreach(var button in new[]{find,scannerButton,feedsButton,backupButton,apply,back}){button.AutoSize=false;button.MinimumSize=Size.Empty;button.Padding=Padding.Empty;}
   scannerButton.Click+=(_,_)=>scanner();feedsButton.Click+=(_,_)=>feeds();backupButton.Click+=(_,_)=>backup();
   back.DialogResult=DialogResult.Cancel;
   if(apply is ConsoleButton cb)cb.Primary=true;
   settingsRows=new Control[]{weatherSection,showWeather,location,find,choices,unitsCaption,units,hint,attribution,sectionRule,listeningSection,keepOnTop,scrollReceiverDetails,scannerButton,feedsButton,backupButton,shortcuts,back,apply};
   settingsSurface.Controls.AddRange(settingsRows);
   Controls.Add(settingsSurface);
   Shown+=(_,_)=>FitSettings();
   DpiChanged+=(_,_)=>BeginInvoke(new Action(()=>FitSettings()));
   settingsSurface.SizeChanged+=(_,_)=>{if(IsHandleCreated)FitSettings(false);};
   picked=prefs.Place;location.Text=picked?.Label??"";
   if(picked is not null){choices.Items.Add(picked);choices.SelectedIndex=0;}
   showWeather.Checked=prefs.WeatherEnabled;keepOnTop.Checked=prefs.KeepOnTop;scrollReceiverDetails.Checked=prefs.ScrollReceiverDetails;
   AcceptButton=apply;CancelButton=back;
   void EnableWeather(){
    bool enabled=showWeather.Checked&&!locating;
    location.Enabled=enabled;find.Enabled=enabled;choices.Enabled=enabled&&choices.Items.Count>0;units.Enabled=showWeather.Checked;
    apply.Enabled=!locating;
   }
   void Hint(string msg,bool bad=false){hint.Text=msg;hint.ForeColor=bad?Red:Dim;}
   EnableWeather();Hint(picked is null?"Enter a ZIP or city, then choose Find.":"Select a different place with Find.");
   showWeather.CheckedChanged+=(_,_)=>EnableWeather();
   location.TextChanged+=(_,_)=>{picked=null;choices.Items.Clear();EnableWeather();};
   choices.SelectionChangeCommitted+=(_,_)=>{picked=choices.SelectedItem as WeatherPlace;};
   async Task Search(){
    if(locating||!showWeather.Checked)return;
    string text=location.Text.Trim();
    if(text.Length<2){Hint("Enter a US ZIP or a city and region.",true);location.Focus();return;}
    locating=true;picked=null;choices.Items.Clear();EnableWeather();Hint("Finding places…");
    try{
     var places=await lookup(text,lifetime.Token);
     if(IsDisposed||lifetime.IsCancellationRequested)return;
     var valid=places.Where(UsableWeatherPlace).Take(12).Cast<object>().ToArray();
     choices.Items.AddRange(valid);
     if(valid.Length==1){choices.SelectedIndex=0;picked=(WeatherPlace)valid[0];}
     Hint(valid.Length==0?"No matches. Try a ZIP or add a region.":valid.Length>1?"Choose the matching city or town.":"Place found. Apply to show weather.",valid.Length==0);
    }catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
    catch(Exception ex) when(ex is IOException or InvalidDataException or TimeoutException or HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or ArgumentException){
     if(!IsDisposed)Hint("Could not look up the location. Try again.",true);
    }finally{locating=false;if(!IsDisposed){EnableWeather();if(choices.Items.Count>1)choices.Focus();}}
   }
   find.Click+=async(_,_)=>await Search();
   location.KeyDown+=async(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;await Search();}};
   apply.Click+=(_,_)=>{
    if(showWeather.Checked&&picked is null){Hint("Find and select a location before applying.",true);location.Focus();return;}
    Result=new(showWeather.Checked,showWeather.Checked?picked:null,units.SelectedIndex!=1,keepOnTop.Checked,scrollReceiverDetails.Checked);
    DialogResult=DialogResult.OK;
   };
   FormClosed+=(_,_)=>lifetime.Cancel();
  }
  // Recompute from the current monitor DPI and the native controls' actual preferred heights.
  // Absolute table rows can remain at their original pixels when the child controls autoscale.
  Dictionary<Control,Rectangle> MeasureSettings(int width,int dpi,bool live,out int required){
   int P(double value)=>(int)Math.Round(value*dpi/96.0,MidpointRounding.AwayFromZero);
   using var g=CreateGraphics();
   int x=P(23),right=width-x,content=Math.Max(P(390),right-x),y=P(14);
   var boxes=new Dictionary<Control,Rectangle>();
   int Measure(string value,Font font)=>
    (int)Math.Ceiling(TextRenderer.MeasureText(g,value,font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Height*(live?1:dpi/(double)DeviceDpi));
   int Height(Control c,int min)=>Math.Max(P(min),live?c.GetPreferredSize(Size.Empty).Height:Measure("Ag",c.Font)+P(10));
   void Put(Control c,int left,int top,int w,int h)=>boxes[c]=new Rectangle(left,top,Math.Max(1,w),Math.Max(1,h));
   void Full(Control c,int h,int gap=0){Put(c,x,y,content,h);y+=h+P(gap);}
   int line=Math.Max(P(19),Measure("Ag",SmallUi)+P(2));
   int Tall(ComboBox c)=>Math.Max(P(29),live?c.PreferredHeight:Measure("Ag",SmallUi)+P(12));
   int Native(ComboBox c)=>live?c.PreferredHeight:Tall(c);
   int Btn(Control c,int minimum)=>Math.Max(P(minimum),(int)Math.Ceiling(TextRenderer.MeasureText(g,c.Text,c.Font).Width*(live?1:dpi/(double)DeviceDpi))+P(25));
   Full(weatherSection,Math.Max(P(22),Measure("Ag",HeaderCaps)+P(3)),4);
   Full(showWeather,Height(showWeather,23),7);
   int searchH=Math.Max(P(33),Height(location,28)),findW=Btn(find,83);
   int editH=live?location.PreferredHeight:searchH;
   Put(location,x,y+(searchH-editH)/2,content-findW-P(10),editH);
   Put(find,x+content-findW,y,findW,searchH);y+=searchH+P(7);
   int choiceH=Native(choices);Put(choices,x,y+(Tall(choices)-choiceH)/2,content,choiceH);
   y+=Tall(choices)+P(5);
   int unitH=Native(units),unitRowH=Tall(units),unitX=x+P(137);
   Put(unitsCaption,x,y,P(130),unitRowH);Put(units,unitX,y+(unitRowH-unitH)/2,P(144),unitH);
   y+=unitRowH+P(7);
   Full(hint,line,1);
   int attrH=TextRenderer.MeasureText(g,attribution.Text,SmallUi,new Size(Math.Max(1,content),0),
    TextFormatFlags.NoPadding|TextFormatFlags.WordBreak).Height;
   Full(attribution,Math.Max(line,live?attrH+P(3):2*line),9);
   Full(sectionRule,Math.Max(1,P(1)),8);
   Full(listeningSection,Math.Max(P(22),Measure("Ag",HeaderCaps)+P(3)),4);
   Full(keepOnTop,Height(keepOnTop,23),2);
   Full(scrollReceiverDetails,Height(scrollReceiverDetails,23),7);
   int toolH=P(33),scannerW=Btn(scannerButton,130),feedW=Btn(feedsButton,113),backupW=Btn(backupButton,139);
   Put(scannerButton,x,y,scannerW,toolH);Put(feedsButton,x+scannerW+P(7),y,feedW,toolH);
   if(scannerW+feedW+backupW+P(14)>content){
    y+=toolH+P(6);Put(backupButton,x,y,backupW,toolH);
   }else Put(backupButton,x+scannerW+feedW+P(14),y,backupW,toolH);
   y+=toolH+P(9);
   Full(shortcuts,line,11);
   int applyW=Btn(apply,78),backW=Btn(back,78);
   Put(apply,x+content-applyW,y,applyW,toolH);Put(back,x+content-applyW-backW-P(8),y,backW,toolH);
   required=y+toolH+P(14);return boxes;
  }
  void FitSettings(bool sizeToContent=true){
   if(fittingSettings||!IsHandleCreated||settingsRows.Length==0)return;
   fittingSettings=true;
   settingsSurface.SuspendLayout();
   try{
    var working=Screen.FromControl(this).WorkingArea;
    int chrome=Height-ClientSize.Height;
    int maxClient=Math.Max(80,working.Height-chrome-28);
    // Lay out against the unscrolled client width; reserve the scrollbar on short displays.
    var boxes=MeasureSettings(ClientSize.Width,DeviceDpi,true,out int height);
    bool needsScroll=sizeToContent?height>maxClient:height>ClientSize.Height;
    if(needsScroll)boxes=MeasureSettings(ClientSize.Width-SystemInformation.VerticalScrollBarWidth,DeviceDpi,true,out height);
    if(sizeToContent&&ClientSize.Height!=Math.Min(maxClient,height))
     ClientSize=new Size(ClientSize.Width,Math.Min(maxClient,height));
    settingsSurface.AutoScrollMinSize=new Size(0,needsScroll?height:0);
    var offset=settingsSurface.AutoScrollPosition;
    foreach(var (control,bounds) in boxes)control.SetBounds(bounds.X+offset.X,bounds.Y+offset.Y,bounds.Width,bounds.Height);
   }finally{settingsSurface.ResumeLayout(false);fittingSettings=false;}
  }
  internal void VerifyLocationRow(){
   FitSettings();
   void Verify(Dictionary<Control,Rectangle> boxes,int width,int height,int dpi){
    foreach(var (control,b) in boxes){
     if(b.Left<0||b.Top<0||b.Right>width||b.Bottom>height||b.Width<=0||b.Height<=0)
      throw new InvalidOperationException($"Settings {control.Text} outside its layout at {dpi}% DPI.");
     foreach(var (other,neighbor) in boxes)
      if(other!=control&&b.IntersectsWith(neighbor))
       throw new InvalidOperationException($"Settings rows overlap: {control.Text} and {other.Text} at {dpi} DPI.");
    }
   }
   foreach(int dpi in new[]{96,120,144,192}){
    int width=594*dpi/96;
    var boxes=MeasureSettings(width,dpi,false,out int height);
    Verify(boxes,width,height,dpi);
   }
   var actual=settingsRows.ToDictionary(c=>c,c=>c.Bounds);
   Verify(actual,settingsSurface.ClientSize.Width,Math.Max(settingsSurface.ClientSize.Height,settingsSurface.AutoScrollMinSize.Height),DeviceDpi);
   using var g=find.CreateGraphics();
   if(actual[choices].Height<choices.PreferredHeight||actual[units].Height<units.PreferredHeight||
     !Fits(g,find.Text,find.Font,find.ClientRectangle))
    throw new InvalidOperationException("The weather controls do not fit their settings rows.");
  }
  protected override void Dispose(bool disposing){if(disposing&&!settingsDisposed){settingsDisposed=true;lifetime.Cancel();lifetime.Dispose();}base.Dispose(disposing);}
 }
}
