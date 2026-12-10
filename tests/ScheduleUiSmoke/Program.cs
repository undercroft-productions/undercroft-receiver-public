static void Expect(bool result,string scenario){
 if(!result)throw new InvalidOperationException(scenario);
}
var thursday=new DateTimeOffset(2026,12,10,12,42,0,TimeSpan.Zero);
var baseRow=new Broadcast(9395,"2100-2200","Th","USA","Demo station","E","NAm");
Expect(SchedulePresentation.At(baseRow,thursday) is {State:ListingState.Upcoming,Begins:{Hour:21}},"An upcoming weekly listing carries its UTC start.");
Expect(SchedulePresentation.At(baseRow,thursday.AddHours(9)).State==ListingState.ScheduledNow,"An active listing is scheduled, not verified.");
Expect(SchedulePresentation.At(baseRow,thursday.AddHours(10)).State==ListingState.NotScheduled,"A finished weekly listing isn't upcoming within 24 hours.");
var overnight=baseRow with{Hours="2300-0200"};
Expect(SchedulePresentation.At(overnight,thursday.AddHours(13)).State==ListingState.ScheduledNow,"Overnight airing belongs to the previous UTC weekday.");
Expect(SchedulePresentation.At(baseRow with{Until="0912"},thursday).State==ListingState.NotScheduled,"Expired frequency entries are not upcoming.");
Expect(SchedulePresentation.At(baseRow with{Hours="No time"},thursday).State==ListingState.NotScheduled,"Malformed hours do not produce a fake upcoming start.");
Expect(SchedulePresentation.Source(new("B26",thursday.AddHours(-37)),"B26",true,thursday).Contains("stale · offline cache"),"Old offline cache is marked clearly.");
Expect(SchedulePresentation.Source(new("A26",thursday),"B26",false,thursday).Contains("previous season"),"Different seasons are flagged.");
Expect(!SchedulePresentation.Source(new("Imported",thursday),"B26",false,thursday).Contains("EiBi"),"Manual import source is distinct.");
Expect(SchedulePresentation.TryFrequency("9.395 MHz",out var mhz)&&mhz==9395&&
 SchedulePresentation.TryFrequency("9395 kHz",out var khz)&&khz==mhz,"MHz and kHz search the same dial.");
Expect(!SchedulePresentation.TryFrequency("NaN",out _)&&!SchedulePresentation.TryFrequency("0 kHz",out _),"Invalid frequencies never match.");
Console.WriteLine("PASS: scheduled-now/upcoming states, overnight date, expiry, unrecognized times, and feed freshness.");
