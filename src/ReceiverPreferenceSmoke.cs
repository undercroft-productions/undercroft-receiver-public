using System.Text.Json;

partial class ConsoleWindow {
 // Uses only inert values; no receiver connection and no writes to the user's preferences.
 internal void VerifyReceiverPreferences(){
  var selected=selectedRoute;
  var oldText=custom.Text;
  var oldSaved=lastValidAddress;
  var oldRoute=lastValidRoute;
  try {
   selectedRoute=null;
   custom.Text="http://127.0.0.1:8073/listen";
   var valid=CurrentPreferences();
   if(valid.Receiver!="http://127.0.0.1:8073/listen"||valid.Route is not null||
      receiverStatus.LatestText.Contains("Enter a receiver address",StringComparison.Ordinal))
    throw new InvalidOperationException("Valid manual receiver was not shown and retained.");
   SetReceiverNotice("Receiver busy.",ValidatedTarget());
   PaintState("Receiver busy.");
   if(!receiverStatus.LatestText.Contains("busy",StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Current receiver failure was not shown.");
   custom.Text="not an address";
   if(CurrentPreferences().Receiver!=valid.Receiver||CurrentReceiver().Address.Length!=0)
    throw new InvalidOperationException("Rejected manually entered receiver was persisted or exposed.");
   custom.Text="http://127.0.0.1:8074/listen";
   if(receiverStatus.LatestText.Contains("busy",StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("A prior receiver failure was shown on a new target.");
   var pins=JsonSerializer.SerializeToUtf8Bytes(new[]{"ws://127.0.0.1:5454","http://127.0.0.1:8073"});
   var empty=new Dictionary<string,string>();
   foreach(bool exporting in new[]{true,false})
    if(!NormalizeBackup("pinned-receivers.json",pins,empty,exporting).SequenceEqual(pins))
     throw new InvalidOperationException("A valid My Shack and Kiwi pin did not round-trip.");
   try {
    NormalizeBackup("pinned-receivers.json",JsonSerializer.SerializeToUtf8Bytes(new[]{"unsupported://receiver.invalid"}),empty,false);
    throw new InvalidOperationException("An unsupported route passed validation.");
   }catch(InvalidDataException){}
  }finally{
   selectedRoute=selected;custom.Text=oldText;
   lastValidAddress=oldSaved;lastValidRoute=oldRoute;
   ClearReceiverNotice();PaintState("Ready. Choose a receiver and connect.");
  }
 }
}
