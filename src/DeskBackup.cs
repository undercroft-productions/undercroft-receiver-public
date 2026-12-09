using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class DeskBackup {
 internal const string Extension=".ucrbackup";
 const string Manifest="undercroft-version";
 const int MaxJson=8*1024*1024, MaxWavs=500;
 const long MaxWav=256L*1024*1024, MaxTotal=2L*1024*1024*1024;
 static readonly string[] Names={"console.json","desk-settings.json","listening-setups.json","logbook.json",
  "pinned-receivers.json","receivers.json","recent-receivers.json","recent-dials.json","scan.json","auto-feeds.json"};
 static readonly Regex WavPattern=new(@"^[0-9A-Za-z][0-9A-Za-z._-]{0,119}\.wav$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
 internal sealed record Contents(int StateFiles,int Recordings);
 static string Temporary(){return ".backup-"+Guid.NewGuid().ToString("N");}
 static bool Plain(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
 static string WavName(string value){
  if(!WavPattern.IsMatch(value))throw new InvalidDataException("A recording has an unsupported file name.");
  return value;
 }
 static void Cap(ref long total,long length,long individual){
  if(length<1||length>individual||total>MaxTotal-length)throw new InvalidDataException("The backup exceeds its supported size.");
  total+=length;
 }
 static void Transfer(Stream input,Stream output,long exact){
  byte[] b=new byte[65536];long left=exact;
  while(left>0){
   int n=input.Read(b,0,(int)Math.Min(left,b.Length));
   if(n==0)throw new InvalidDataException("A backup file ended early.");
   output.Write(b,0,n);left-=n;
  }
  if(input.ReadByte()!=-1)throw new InvalidDataException("A backup file grew during transfer.");
 }
 static byte[] Bytes(ZipArchiveEntry e){
  using var input=e.Open();using var result=new MemoryStream((int)e.Length);
  Transfer(input,result,e.Length);return result.ToArray();
 }
 static void WaveHeader(Stream input){
  Span<byte> h=stackalloc byte[12];int length=input.ReadAtLeast(h,12,false);
  if(length!=12||!h[..4].SequenceEqual("RIFF"u8)||!h[8..12].SequenceEqual("WAVE"u8))
   throw new InvalidDataException("An aircheck is not a supported WAV recording.");
  input.Position=0;
 }
 static Dictionary<string,ZipArchiveEntry> Index(ZipArchive zip){
  if(zip.Entries.Count>Names.Length+MaxWavs+1)throw new InvalidDataException("Too many files in this backup.");
  var found=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
  long total=0;int wavs=0;
  foreach(var e in zip.Entries){
   if(e.FullName==Manifest)Cap(ref total,e.Length,3);
   else if(e.FullName.StartsWith("state/",StringComparison.Ordinal)&&Names.Contains(e.FullName[6..],StringComparer.Ordinal))
    Cap(ref total,e.Length,MaxJson);
   else if(e.FullName.StartsWith("airchecks/",StringComparison.Ordinal)){
    WavName(e.FullName[10..]);if(++wavs>MaxWavs)throw new InvalidDataException("Too many airchecks in this backup.");
    Cap(ref total,e.Length,MaxWav);
   }else throw new InvalidDataException("This backup contains an unexpected file.");
   if(!found.TryAdd(e.FullName,e))throw new InvalidDataException("This backup contains duplicate files.");
  }
  if(!found.TryGetValue(Manifest,out var m)||!Bytes(m).AsSpan().SequenceEqual("1"u8))
   throw new InvalidDataException("This is not a supported Undercroft backup.");
  if(!found.Keys.Any(x=>x.StartsWith("state/",StringComparison.Ordinal)))
   throw new InvalidDataException("The backup does not contain receiver settings.");
  return found;
 }
 static FileStream ReadArchive(string source){
  var stream=File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(stream.Length>MaxTotal+1024*1024){stream.Dispose();throw new InvalidDataException("This backup is too large.");}
  return stream;
 }
 internal static Contents Inspect(string source){
  using var stream=ReadArchive(source);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
  var e=Index(zip);
  return new(e.Keys.Count(x=>x.StartsWith("state/",StringComparison.Ordinal)),e.Keys.Count(x=>x.StartsWith("airchecks/",StringComparison.Ordinal)));
 }
 static void WriteEntry(ZipArchive zip,string name,Stream src,long length,CompressionLevel compression){
  var entry=zip.CreateEntry(name,compression);using var output=entry.Open();Transfer(src,output,length);
 }
 internal static Contents Export(string dest,string settings,string tapes,bool recordings,
  Func<string,byte[],IReadOnlyDictionary<string,string>,byte[]> normalize){
  if(!Path.GetExtension(dest).Equals(Extension,StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("Choose an "+Extension+" backup file.");
  if(!Directory.Exists(settings)||!Plain(settings))throw new InvalidDataException("Receiver settings folder is unavailable.");
  var current=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  if(recordings&&Directory.Exists(tapes)&&Plain(tapes))
   foreach(string tape in Directory.EnumerateFiles(tapes,"*.wav",SearchOption.TopDirectoryOnly)){
    string name=Path.GetFileName(tape);
    if(WavPattern.IsMatch(name)&&Plain(tape))current.Add(name,name);
    if(current.Count>MaxWavs)throw new InvalidDataException("Too many airchecks for one backup. Export without airchecks.");
   }
  string temp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dest))!,Temporary());
  int count=0;long total=0;
  try{
   using(var stream=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
   using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
    using var version=new MemoryStream("1"u8.ToArray());WriteEntry(zip,Manifest,version,1,CompressionLevel.NoCompression);
    foreach(string file in Names){
     string path=Path.Combine(settings,file);if(!File.Exists(path))continue;
     if(!Plain(path))throw new IOException("A settings file is a link; backup stopped.");
     using var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
     if(input.Length<1||input.Length>MaxJson)throw new InvalidDataException("A settings file exceeds the supported size.");
     using var data=new MemoryStream((int)input.Length);Transfer(input,data,input.Length);
     var normalized=normalize(file,data.ToArray(),current);Cap(ref total,normalized.Length,MaxJson);
     using var prepared=new MemoryStream(normalized);WriteEntry(zip,"state/"+file,prepared,prepared.Length,CompressionLevel.Optimal);count++;
    }
    if(count==0)throw new InvalidDataException("There are no receiver settings to back up yet.");
    foreach(string name in current.Keys){
     string inputPath=Path.Combine(tapes,name);
     if(!Plain(inputPath))throw new IOException("A recording is no longer an ordinary file.");
     using var input=File.Open(inputPath,FileMode.Open,FileAccess.Read,FileShare.Read);
     Cap(ref total,input.Length,MaxWav);WaveHeader(input);
     WriteEntry(zip,"airchecks/"+name,input,input.Length,CompressionLevel.NoCompression);
    }
   }
   File.Move(temp,dest,true);return new(count,current.Count);
  }finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
 }
 internal static Contents Restore(string archive,string settings,string tapes,
  Func<string,byte[],IReadOnlyDictionary<string,string>,byte[]> normalize){
  using var stream=ReadArchive(archive);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
  var items=Index(zip);
  Directory.CreateDirectory(settings);
  if(!Plain(settings))throw new IOException("The receiver settings folder is a link.");
  var tapeEntries=items.Where(x=>x.Key.StartsWith("airchecks/",StringComparison.Ordinal)).ToArray();
  if(tapeEntries.Length>0){
   Directory.CreateDirectory(tapes);if(!Plain(tapes))throw new IOException("The Airchecks folder is a link.");
  }
  string batch=Temporary(), stage=Path.Combine(settings,batch);
  string tapeStage=Path.Combine(tapes,batch);
  var rewrites=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  var changes=new List<(string Next,string Target,string? Previous)>();
  var applied=new Stack<(string Target,string? Previous)>();
  bool preserve=false;int count=0;
  try{
   Directory.CreateDirectory(stage);
   if(tapeEntries.Length>0)Directory.CreateDirectory(tapeStage);
   var prefix="Restored_"+Guid.NewGuid().ToString("N")[..10]+"_";
   foreach(var (key,e) in tapeEntries){
    var n=WavName(key[10..]);
    var destination=Path.Combine(tapes,prefix+n);
    var pending=Path.Combine(tapeStage,prefix+n);
    using(var src=e.Open())
    using(var output=File.Open(pending,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
     Transfer(src,output,e.Length);output.Position=0;WaveHeader(output);
    }
    rewrites[n]=destination;
    changes.Add((pending,destination,null));
   }
   long total=0;
   foreach(string file in Names){
    if(!items.TryGetValue("state/"+file,out var e))continue;
    byte[] ready=normalize(file,Bytes(e),rewrites);Cap(ref total,ready.Length,MaxJson);
    string pending=Path.Combine(stage,file), target=Path.Combine(settings,file);
    string? previous=null;
    File.WriteAllBytes(pending,ready);
    if(File.Exists(target)){
     if(!Plain(target))throw new IOException("A current settings file is a link.");
     var size=new FileInfo(target).Length;
     if(size>MaxJson)throw new InvalidDataException("A current settings file is too large to safely replace.");
     previous=Path.Combine(stage,"previous-"+file);File.Copy(target,previous);
    }
    changes.Add((pending,target,previous));count++;
   }
   foreach(var (next,target,previous) in changes){
    File.Move(next,target,previous is not null);applied.Push((target,previous));
   }
   return new(count,tapeEntries.Length);
  }catch(Exception ex){
   while(applied.TryPop(out var change)){
    try{if(change.Previous is null)File.Delete(change.Target);else File.Move(change.Previous,change.Target,true);}
    catch(IOException){preserve=true;}catch(UnauthorizedAccessException){preserve=true;}
   }
   if(preserve)throw new IOException("Rollback could not finish. Previous settings were retained in "+stage+".",ex);
   throw;
  }finally{
   if(!preserve)Cleanup(stage);Cleanup(tapeStage);
  }
 }
 static void Cleanup(string path){try{if(Directory.Exists(path))Directory.Delete(path,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
}
