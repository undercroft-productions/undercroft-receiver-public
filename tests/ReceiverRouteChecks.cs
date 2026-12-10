internal static class ReceiverRouteChecks {
 internal static void Verify(){
  static void Accept(string protocol,string input,string path){
   if(!ReceiverCapabilities.TryAddress(protocol,input,out var address)||address.AbsolutePath!=path)
    throw new InvalidOperationException("Valid receiver base address was rejected or changed.");
  }
  Accept("KiwiSDR","127.0.0.1:8073/listen","/listen");
  Accept("OpenWebRX","https://receiver.example/receiver","/receiver");
  Accept("SDRconnect","ws://127.0.0.1:5454","/");
  Accept("SDRconnect","wss://receiver.example/radio","/radio");
  foreach(var (kind,address) in new[]{("KiwiSDR","not an address"),("KiwiSDR","https://receiver.example/#note"),
   ("UberSDR","https://receiver.example/?mode=test"),("KiwiSDR","ws://127.0.0.1:5454"),("SDRconnect","unsupported://receiver.example")})
   if(ReceiverCapabilities.TryAddress(kind,address,out _))throw new InvalidOperationException("Unsupported receiver address passed validation.");
  Console.WriteLine("PASS: receiver address validation preserves HTTP and SDRconnect base routes without accepting unsupported components.");
 }
}
