using System.Text.Json;

sealed record UberSdrProbeResult(ReceiverEntry Receiver,double SnrDb);
static class UberSdrDirectory {
 public const string Protocol="UberSDR";
 public const string DirectoryUrl="https://instances.ubersdr.org/api/instances";
 static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(12)};
 public static async Task<ReceiverEntry[]> FetchAsync(CancellationToken ct){
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
  deadline.CancelAfter(TimeSpan.FromSeconds(12));
  using var r=await Http.GetAsync(DirectoryUrl,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
  r.EnsureSuccessStatusCode();
  using var src=await r.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
  using var sink=new MemoryStream();
  var bytes=new byte[16384];
  while(true){
   int count=await src.ReadAsync(bytes.AsMemory(),deadline.Token).ConfigureAwait(false);
   if(count==0)break;
   if(sink.Length+count>2*1024*1024)throw new IOException("UberSDR directory exceeded the size limit.");
   sink.Write(bytes,0,count);
  }
  return Parse(sink.ToArray());
 }
 internal static ReceiverEntry[] Parse(ReadOnlyMemory<byte> data){
  using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=16});
  if(doc.RootElement.ValueKind!=JsonValueKind.Object||!doc.RootElement.TryGetProperty("instances",out var items)||items.ValueKind!=JsonValueKind.Array)
   throw new IOException("UberSDR did not return a receiver list.");
  var receivers=new List<ReceiverEntry>();
  var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var item in items.EnumerateArray().Take(2000)){
   if(item.ValueKind!=JsonValueKind.Object||item.TryGetProperty("is_online",out var online)&&online.ValueKind==JsonValueKind.False)continue;
   var host=Field(item,"host",255);
   if(host.Length==0||Uri.CheckHostName(host)!=UriHostNameType.Dns||!host.Contains('.')||host.EndsWith(".local",StringComparison.OrdinalIgnoreCase))continue;
   if(!item.TryGetProperty("port",out var portElement)||portElement.ValueKind!=JsonValueKind.Number||!portElement.TryGetInt32(out int port)||port is <1 or >65535)continue;
   bool secure=item.TryGetProperty("tls",out var tls)&&tls.ValueKind==JsonValueKind.True;
   string address=new UriBuilder(secure?"https":"http",host,port).Uri.AbsoluteUri.TrimEnd('/');
   if(!known.Add(address))continue;
   var name=Field(item,"name",100);var call=Field(item,"callsign",24);
   if(name.Length==0)name=call.Length==0?host:call;
   else if(call.Length>0&&!name.Contains(call,StringComparison.OrdinalIgnoreCase))name=call+" · "+name;
   string place=Field(item,"location",120);
   double? lat=Coordinate(item,"latitude","lat",90);
   double? lon=Coordinate(item,"longitude","lon",180);
   receivers.Add(new(name,address,Protocol,place,lat,lon));
  }
  return receivers.ToArray();
 }
 static double? Coordinate(JsonElement el,string primary,string alternative,int cap){
  return (el.TryGetProperty(primary,out var v)||el.TryGetProperty(alternative,out v))&&v.ValueKind==JsonValueKind.Number&&v.TryGetDouble(out var d)&&double.IsFinite(d)&&Math.Abs(d)<=cap?d:null;
 }
 static string Field(JsonElement el,string name,int max)=>el.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String?
  new string((p.GetString()??"").Where(c=>!char.IsControl(c)).Take(max).ToArray()).Trim():"";
 public static async Task<UberSdrProbeResult[]> ProbeAsync(IEnumerable<ReceiverEntry> receivers,double hz,string mode,int bandwidth,CancellationToken ct){
  if(!UberSdrClient.Supports(mode))return Array.Empty<UberSdrProbeResult>();
  // Probe only the service's HTTPS public tunnel; never auto-dial a custom or private URL.
  var candidates=receivers.Where(r=>r.Protocol.Equals(Protocol,StringComparison.OrdinalIgnoreCase)&&IsServiceTunnel(r.Address))
   .DistinctBy(r=>new Uri(r.Address).Host,StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
  var results=await Task.WhenAll(candidates.Select(r=>ProbeOneAsync(r,hz,mode,bandwidth,ct))).ConfigureAwait(false);
  ct.ThrowIfCancellationRequested();
  return results.OfType<UberSdrProbeResult>().OrderByDescending(r=>r.SnrDb).ToArray();
 }
 static bool IsServiceTunnel(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&u.AbsolutePath=="/"&&u.Query.Length==0&&u.Fragment.Length==0&&u.IdnHost.EndsWith(".tunnel.ubersdr.org",StringComparison.OrdinalIgnoreCase);
 static async Task<UberSdrProbeResult?> ProbeOneAsync(ReceiverEntry receiver,double hz,string mode,int bandwidth,CancellationToken ct){
  await using var radio=new UberSdrClient(true);
  var sync=new object();
  var readings=new List<double>(32);
  long settleAt=Environment.TickCount64+200;
  radio.Snr+=v=>{if(Environment.TickCount64>=Interlocked.Read(ref settleAt))lock(sync){if(readings.Count<32)readings.Add(v);}};
  try{
   await radio.ConnectAsync(receiver.Address,hz,mode,bandwidth,ct).ConfigureAwait(false);
   Interlocked.Exchange(ref settleAt,Environment.TickCount64+200);
   lock(sync)readings.Clear();
   await Task.Delay(1100,ct).ConfigureAwait(false);
   lock(sync){
    if(readings.Count<3)return null;
    readings.Sort();
    return new(receiver,readings[readings.Count/2]);
   }
  }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
  catch(Exception ex) when(ex is HttpRequestException or System.Net.WebSockets.WebSocketException or IOException or TimeoutException or JsonException or ArgumentException or NotSupportedException){return null;}
 }
}
