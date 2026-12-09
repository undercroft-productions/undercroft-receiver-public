partial class ConsoleWindow {
 async Task StartOrStopReceiver(){
  if(radio is null&&Protocol=="WebSDR"&&selectedRoute is { } browserRoute){
   OpenInBrowser(browserRoute);
   return;
  }
  await Toggle();
 }
 internal async Task VerifyReceiverSwitch(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_RX") is not {Length:>0} fixture)return;
  var prior=CurrentReceiver();
  selectedRoute=new ReceiverEntry("Loopback test",fixture,"KiwiSDR","Test");
  custom.Text=selectedRoute.Address;RefreshQuickReceivers();
  PaintState("Loopback ready.");
  if(link.Text!="Start receiver"||!link.Enabled)throw new InvalidOperationException("The start control is not available.");
  link.PerformClick();
  if(connectionAction is null)throw new InvalidOperationException("Start receiver did not run.");
  await connectionAction.WaitAsync(TimeSpan.FromSeconds(13));
  if(!receiverStatus.Text.Contains("Active: Loopback test")||radio?.IsConnected!=true||link.Text!="Stop receiver"||link is not ConsoleButton {StopAction:true})
   throw new InvalidOperationException("The receiver switch did not enter its stop state.");
  for(int i=0;i<24&&(!double.IsFinite(rfReadoutDb)||Math.Abs(rfNeedleDb+80)>2);i++)await Task.Delay(45);
  if(!double.IsFinite(rfReadoutDb)||Math.Abs(rfReadoutDb+80)>.1||Math.Abs(rfNeedleDb+80)>2)
   throw new InvalidOperationException($"The RF needle did not follow the supplied receiver level: {rfReadoutDb:0.0}, {rfNeedleDb:0.0}.");
  if(Environment.GetEnvironmentVariable("UNDERCROFT_UI_PREVIEW") is {Length:>0} output){
   using var shot=new Bitmap(Width,Height);
   DrawToBitmap(shot,new Rectangle(Point.Empty,Size));
   shot.Save(Path.Combine(Path.GetDirectoryName(output)!,"undercroft-ui-receiving.png"),System.Drawing.Imaging.ImageFormat.Png);
  }
  link.PerformClick();
  if(connectionAction is null)throw new InvalidOperationException("Stop receiver did not run.");
  await connectionAction.WaitAsync(TimeSpan.FromSeconds(8));
  if(radio is not null||link.Text!="Start receiver"||link is not ConsoleButton {StopAction:false})
   throw new InvalidOperationException("The receiver switch did not disconnect.");
  selectedRoute=prior;custom.Text=prior.Address;RefreshQuickReceivers();PaintState("Receiver switch verified.");
 }
 internal async Task VerifyCloseTransitions(){
  if(Environment.GetEnvironmentVariable("UNDERCROFT_SMOKE_RX") is not {Length:>0} fixture)return;
  using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(4)};
  async Task Fixture(string state){using var response=await http.PostAsync(fixture+"/fixture-fault/"+state,null);response.EnsureSuccessStatusCode();}
  async Task Verify(string state,bool stopFirst){
   await Fixture(state);
   using var child=new ConsoleWindow();
   child.Show(this);
   var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
   child.FormClosed+=(_,_)=>closed.TrySetResult();
   child.selectedRoute=new ReceiverEntry("Loopback close test",fixture,"KiwiSDR","Test");
   child.custom.Text=fixture;child.RefreshQuickReceivers();child.PaintState("Ready");
   child.link.PerformClick();
   if(child.connectionAction is null)throw new InvalidOperationException("Close fixture did not start.");
   if(stopFirst){
    await child.connectionAction.WaitAsync(TimeSpan.FromSeconds(8));
    if(child.radio?.IsConnected!=true)throw new InvalidOperationException("Close-during-stop fixture did not connect.");
    child.link.PerformClick();
   }else if(child.link.Text!="Cancel start"||!child.link.Enabled)
    throw new InvalidOperationException("Pending start has no cancel action.");
   child.Close();
   await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
  }
  try{await Verify("hold",false);await Verify("ready",true);}
  finally{await Fixture("ready");}
 }
}
