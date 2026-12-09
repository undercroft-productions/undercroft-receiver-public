using System.Text;

internal static class BackupPackageChecks {
 internal static void Verify(){
  string root=Path.Combine(Path.GetTempPath(),"undercroft-backup-check-"+Guid.NewGuid().ToString("N"));
  string origin=Path.Combine(root,"source-state"),originalWaves=Path.Combine(root,"source-airchecks");
  string destination=Path.Combine(root,"new-state"),restoredWaves=Path.Combine(root,"new-airchecks");
  string package=Path.Combine(root,"radio.ucrbackup"),small=Path.Combine(root,"metadata.ucrbackup");
  Directory.CreateDirectory(origin);Directory.CreateDirectory(originalWaves);Directory.CreateDirectory(destination);Directory.CreateDirectory(restoredWaves);
  try{
   string NewState(string f)=>Path.Combine(destination,f);
   string originalFile=Path.Combine(originalWaves,"evening.wav");
   byte[] wave=new byte[46];
   "RIFF"u8.CopyTo(wave);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4),38);
   "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
   System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16),16);
   wave[20]=1;wave[22]=1;wave[24]=0xe0;wave[25]=0x2e;wave[28]=0xc0;wave[29]=0x5d;wave[32]=2;wave[34]=16;
   "data"u8.CopyTo(wave.AsSpan(36));wave[40]=2;
   File.WriteAllBytes(originalFile,wave);
   File.WriteAllText(Path.Combine(origin,"console.json"),"source state");
   File.WriteAllText(Path.Combine(origin,"logbook.json"),"evening.wav");
   File.WriteAllText(Path.Combine(origin,"ignore.txt"),"not receiver state");
   File.WriteAllText(NewState("console.json"),"old state");
   File.WriteAllText(NewState("scan.json"),"untouched setting");
   File.WriteAllBytes(Path.Combine(restoredWaves,"evening.wav"),new byte[]{4,5,6});
   static byte[] Rewrite(string name,byte[] content,IReadOnlyDictionary<string,string> links){
    if(name!="logbook.json")return content;
    return Encoding.UTF8.GetBytes(links.TryGetValue(Encoding.UTF8.GetString(content).TrimStart('\uFEFF'),out var p)?p:"no attached recording");
   }
   var a=DeskBackup.Export(package,origin,originalWaves,true,Rewrite);
   if(a.StateFiles!=2||a.Recordings!=1||DeskBackup.Inspect(package)!=a)
    throw new InvalidOperationException("Full backup counts do not agree.");
   if(DeskBackup.Restore(package,destination,restoredWaves,Rewrite)!=a||
      File.ReadAllText(NewState("console.json"))!="source state"||
      File.ReadAllText(NewState("scan.json"))!="untouched setting"||File.Exists(NewState("ignore.txt")))
    throw new InvalidOperationException("Restore did not replace only the packaged state files.");
   string link=File.ReadAllText(NewState("logbook.json"));
   if(!link.StartsWith(restoredWaves,StringComparison.Ordinal)||!File.ReadAllBytes(link).SequenceEqual(wave)||
      !File.ReadAllBytes(Path.Combine(restoredWaves,"evening.wav")).SequenceEqual(new byte[]{4,5,6}))
    throw new InvalidOperationException("Restored Airchecks must preserve existing files and remap the logbook link.");
   if(DeskBackup.Export(small,origin,originalWaves,false,Rewrite).Recordings!=0||
      DeskBackup.Restore(small,destination,restoredWaves,Rewrite).Recordings!=0||
      File.ReadAllText(NewState("logbook.json"))!="no attached recording")
    throw new InvalidOperationException("The metadata-only option must not copy or attach WAVs.");
   try{
    DeskBackup.Restore(package,destination,restoredWaves,
     (file,value,map)=>file=="logbook.json"?throw new InvalidDataException("Synthetic validation stop."):value);
    throw new InvalidOperationException("A validated restore must not ignore an invalid state file.");
   }catch(InvalidDataException){
    if(File.ReadAllText(NewState("logbook.json"))!="no attached recording"||Directory.GetFiles(restoredWaves).Length!=2)
     throw new InvalidOperationException("A failed staging operation must not change existing settings or add recordings.");
   }
   Console.WriteLine("Backup checks passed: full and metadata-only round trips, portable recording links, and staging isolation.");
  }finally{Directory.Delete(root,true);}
 }
}
