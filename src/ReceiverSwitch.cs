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
  if(radio?.IsConnected!=true||link.Text!="Stop receiver"||link is not ConsoleButton {StopAction:true})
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
}
