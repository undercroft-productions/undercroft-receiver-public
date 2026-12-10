interface IPreviewReceiverClient : IAsyncDisposable {
 bool IsConnected { get; }
 int AudioSampleRate { get; }
 event Action<byte[]>? Audio, Spectrum;
 event Action<double>? Level;
 event Action<string>? Disconnected, Status;
 Task ConnectAsync(string address,double hz,string mode,int bandwidth,CancellationToken cancellationToken=default);
 void Tune(double hz,string mode,int bandwidth);
 void SetView(double centerHz,double spanHz);
}
static class ReceiverCapabilities {
 public static bool IsPreview(string protocol)=>protocol is "UberSDR" or "SDRconnect" or "FM-DX";
 public static (double Min,double Max) Range(string protocol)=>protocol switch {
  "FM-DX"=>(87_500,108_000),
  "SDRconnect"=>(1,2_000_000),
  "OpenWebRX"=>(10,6_000_000),
  _=>(10,30_000)
 };
 public static bool Accepts(string protocol,double khz){
  var (min,max)=Range(protocol);
  return double.IsFinite(khz)&&khz>=min&&khz<=max;
 }
 public static string Mode(string protocol,string mode)=>protocol=="FM-DX"?"WFM":mode=="WFM"&&protocol!="SDRconnect"?"AM":mode;
 public static bool TryAddress(string protocol,string input,out Uri uri){
  uri=null!;
  if(string.IsNullOrWhiteSpace(input)||input.Length>2048||input.Any(char.IsControl))return false;
  if(protocol=="SDRconnect"&&Uri.TryCreate(input,UriKind.Absolute,out var ws)&&ws.Scheme is "ws" or "wss"){
   if(ws.Host.Length==0||ws.UserInfo.Length!=0||ws.Query.Length!=0||ws.Fragment.Length!=0)return false;
   uri=ws;return true;
  }
  if(!Discovery.Validate(input,out var baseAddress)||baseAddress.Query.Length!=0||baseAddress.Fragment.Length!=0)return false;
  uri=baseAddress;return true;
 }
}
