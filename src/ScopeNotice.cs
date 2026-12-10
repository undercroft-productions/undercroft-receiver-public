internal readonly record struct ScopeNotice(string Title,string Detail,bool IsReceiving=false) {
 internal static ScopeNotice For(bool busy,bool stopping,bool cancelling,bool connected,string? name,bool browser,
   string tuning,string? issue){
  if(busy){
   if(stopping)return new("Stopping receiver…","Closing the connection.");
   if(cancelling)return new("Cancelling connection…","Closing this connection attempt.");
   return new("Connecting…",name??"Opening the selected receiver.");
  }
  if(connected)return new("Waiting for spectrum","Receiver connected · "+tuning,true);
  if(issue is not null&&name is not null){
   bool unavailable=issue.Contains("busy",StringComparison.OrdinalIgnoreCase)||issue.Contains("full",StringComparison.OrdinalIgnoreCase);
   return new(unavailable?"Receiver full or busy":"Receiver not connected",
    unavailable?"Try another receiver in the Library.":"See the receiver status for details.");
  }
  if(name is null)return new("Choose a receiver","Open Library or enter a receiver address.");
  return new("Ready · "+name,browser?"Open browser to listen on this WebSDR.":"Start receiver to listen at "+tuning+".");
 }
 internal static void Verify(){
  const string name="Westminster · Sky Loop",frequency="15,770 kHz AM";
  if(For(false,false,false,false,name,false,frequency,null)!=new ScopeNotice("Ready · "+name,"Start receiver to listen at "+frequency+".")||
     For(false,false,false,false,null,false,frequency,null).Title!="Choose a receiver"||
     For(false,false,false,false,name,true,frequency,null).Detail!="Open browser to listen on this WebSDR."||
     For(true,false,false,true,name,false,frequency,null).Title!="Connecting…"||
     For(true,false,true,false,name,false,frequency,null).Title!="Cancelling connection…"||
     For(true,true,false,false,name,false,frequency,null).Title!="Stopping receiver…"||
     For(false,false,false,true,name,false,frequency,null)!=new ScopeNotice("Waiting for spectrum","Receiver connected · "+frequency,true)||
     For(false,false,false,false,name,false,frequency,"Receiver busy").Detail!="Try another receiver in the Library.")
   throw new InvalidOperationException("The spectrum badge does not represent the receiver lifecycle.");
 }
}
