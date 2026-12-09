internal static class PresetChecks {
 public static void VerifyPresetCatalog(){
  if(Catalog.Memories.Length<100||Catalog.Memories.Select(m=>m.Bank).Distinct().Count()<12||
   Catalog.Memories.GroupBy(m=>(m.Bank,m.Khz,m.Mode)).Any(g=>g.Count()>1)||
   Catalog.Memories.Any(m=>!double.IsFinite(m.Khz)||m.Khz<10||m.Khz>6_000_000||m.Mode is not ("AM" or "USB" or "LSB" or "CW" or "NFM")))
   throw new InvalidOperationException("Preset catalog must contain unique, valid entries within each bank.");
  var existing=new Preset("My renamed WRMI",15770,"AM");
  var input=new[]{existing,new Preset("My Tower",119400,"AM"),new Preset("My ATIS",127800,"AM"),new Preset("Bad data",double.NaN,"AM")};
  var favorites=Catalog.FillFavorites(input,false);
  if(favorites.Count<16||favorites[0]!=existing||favorites.Count(p=>p.Khz==15770&&p.Mode=="AM")!=1)
   throw new InvalidOperationException("Starter favorites must preserve custom names and avoid duplicate tunes.");
  favorites.RemoveAll(p=>p.Khz==15770);
  if(Catalog.FillFavorites(favorites,true).Any(p=>p.Khz==15770)||Catalog.FillFavorites(Array.Empty<Preset>(),true).Count!=0)
   throw new InvalidOperationException("Removed starter favorites must not return after a later launch.");
  var kiwi=Catalog.ScanEntries(favorites.Append(favorites[3]),false,0,0);
  if(kiwi.Length<10||kiwi.Any(p=>!double.IsFinite(p.Khz)||p.Khz>30000)||kiwi.DistinctBy(p=>(p.Khz,p.Mode)).Count()!=kiwi.Length)
   throw new InvalidOperationException("Kiwi scan must skip out-of-band/nonfinite entries and duplicates.");
  var web=Catalog.ScanEntries(favorites,true,124_000_000,10_000_000);
  if(!web.Select(p=>p.Khz).SequenceEqual(new double[]{119400,127800})||Catalog.ScanEntries(favorites,true,0,0).Length!=0)
   throw new InvalidOperationException("OpenWebRX scan must stay within the active profile.");
  Console.WriteLine("Preset banks, favorite migration and scan range checks passed.");
 }
}
