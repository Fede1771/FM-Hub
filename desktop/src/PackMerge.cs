using System.IO;
namespace FmGraphicsStudio;
public sealed class MergeChoice {
 public required string Target {get;init;}
 public required GraphicRow First {get;init;}
 public required GraphicRow Second {get;init;}
 public bool UseSecond {get;set;}
 public string FirstFile=>First.FullPath; public string SecondFile=>Second.FullPath;
}
public sealed record MergePlan(List<GraphicRow> Unique,List<MergeChoice> Conflicts,int Skipped,List<string> Warnings) {
 public Dictionary<string,(long Length,long Ticks)> Files {get;init;}=new(StringComparer.OrdinalIgnoreCase);
 public Dictionary<string,ConfigStamp> Configs {get;init;}=new(StringComparer.OrdinalIgnoreCase);
}
public static class PackMerge {
 public static MergePlan Plan(string first,string second,Preset preset,CancellationToken token=default) {
  if(Path.GetFullPath(first).Equals(Path.GetFullPath(second),StringComparison.OrdinalIgnoreCase))throw new IOException("Elegí dos packs diferentes.");
  var unique=new Dictionary<string,GraphicRow>(StringComparer.OrdinalIgnoreCase);var conflicts=new List<MergeChoice>();var warnings=new List<string>();int skipped=0;var configs=new Dictionary<string,ConfigStamp>(StringComparer.OrdinalIgnoreCase);
  List<GraphicRow> Read(string root) {
   var configPath=Path.Combine(root,"config.xml");var existing=StreamingConfig.ReadExisting(configPath,token);configs[configPath]=existing.Stamp;
   if(existing.Error is not null)throw new IOException(existing.Error);
   var rootPath=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));var maps=new Dictionary<string,ExistingConfigState>(StringComparer.OrdinalIgnoreCase){{rootPath,existing}};
   var scan=MappingEngine.Scan(root,true,preset,token,prepareRow:row=>{
    var folder=Path.GetDirectoryName(row.FullPath)!;
    while(folder.Equals(rootPath,StringComparison.OrdinalIgnoreCase)||folder.StartsWith(rootPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
     if(!maps.TryGetValue(folder,out var mapping)){var path=Path.Combine(folder,"config.xml");mapping=StreamingConfig.ReadExisting(path,token);if(mapping.Error is not null)throw new IOException(mapping.Error);maps[folder]=mapping;configs[path]=mapping.Stamp;}
     var source=Path.ChangeExtension(Path.GetRelativePath(folder,row.FullPath),null).Replace('\\','/');
     if(mapping.Mappings.TryGetValue(source,out var m)){row.ResourceId=m.ResourceId;row.Preset=m.Preset;break;}
     if(folder.Equals(rootPath,StringComparison.OrdinalIgnoreCase))break;folder=Path.GetDirectoryName(folder)!;
    }
   });
   warnings.AddRange(scan.Warnings);var valid=scan.Rows.Where(r=>MappingEngine.IsValidId(r.ResourceId)).ToList();skipped+=scan.Rows.Count-valid.Count;
   if(valid.GroupBy(r=>r.Target,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw new IOException("Un pack tiene más de una imagen para el mismo destino. Corregí sus duplicados en Config FM antes de combinar.");
   return valid;
  }
  foreach(var row in Read(first))unique.Add(row.Target,row);
  foreach(var row in Read(second)){if(unique.Remove(row.Target,out var original))conflicts.Add(new(){Target=row.Target,First=original,Second=row});else unique.Add(row.Target,row);}
  var plan=new MergePlan(unique.Values.ToList(),conflicts,skipped,warnings){Configs=configs};
  foreach(var row in plan.Unique.Concat(conflicts.SelectMany(c=>new[]{c.First,c.Second}))){var info=new FileInfo(row.FullPath);plan.Files[row.FullPath]=(info.Length,info.LastWriteTimeUtc.Ticks);}
  return plan;
 }
 /// <summary>File name used for exported portraits, e.g. face_2000468148.png.</summary>
 public static string PortraitFileName(string id)=>"face_"+id+".png";
 /// <summary>Saves a single prepared portrait PNG directly to destinationPath without creating a pack folder or config.xml.</summary>
 public static void ExportSinglePortrait(string sourcePath,string destinationPath) {
  destinationPath=Path.GetFullPath(destinationPath);
  var dir=Path.GetDirectoryName(destinationPath);
  if(string.IsNullOrEmpty(dir)||!Directory.Exists(dir))throw new IOException("La carpeta de destino no existe.");
  var temp=Path.Combine(dir,".fmhub-portrait-"+Guid.NewGuid().ToString("N")+".tmp");
  try {
   File.Copy(sourcePath,temp,false);
   File.Move(temp,destinationPath,true);
  } catch {
   try{if(File.Exists(temp))File.Delete(temp);}catch{}
   throw;
  }
 }
 public static void Export(MergePlan plan,string output,CancellationToken token=default,Func<GraphicRow,string>? fileName=null) {
  output=Path.GetFullPath(output);if(Directory.Exists(output)||File.Exists(output))throw new IOException("Elegí el nombre de una carpeta nueva, que todavía no exista.");
  foreach(var (path,stamp) in plan.Configs)if(ConfigStamp.Capture(path,token)!=stamp)throw new IOException("Un config.xml de origen cambió. Compará los packs de nuevo.");
  void CheckFile(string path){if(plan.Files.TryGetValue(path,out var stamp)){var info=new FileInfo(path);if(!info.Exists||info.Length!=stamp.Length||info.LastWriteTimeUtc.Ticks!=stamp.Ticks)throw new IOException("Una imagen de origen cambió. Compará los packs de nuevo.");}}
  var selected=plan.Unique.Concat(plan.Conflicts.Select(c=>c.UseSecond?c.Second:c.First)).ToList();
  if(selected.Count==0)throw new IOException("No hay asociaciones válidas para exportar.");
  if(selected.Any(r=>!MappingEngine.IsValidId(r.ResourceId)))throw new IOException("Hay IDs inválidos.");
  if(fileName is not null){var names=selected.Select(fileName).ToList();if(names.Any(n=>string.IsNullOrWhiteSpace(n)||n!=Path.GetFileName(n))||names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Count)throw new IOException("Los nombres de archivo del pack no son válidos o se repiten.");}
  // A separate new directory prevents partial exports or replacement of either input pack.
  var stage=output+".fmhub-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(stage);
  try {
   var rows=new List<GraphicRow>();int index=0;
   foreach(var row in selected){token.ThrowIfCancellationRequested();var name=fileName?.Invoke(row)??(++index).ToString("D7")+Path.GetExtension(row.FullPath);var target=Path.Combine(stage,name);CheckFile(row.FullPath);File.Copy(row.FullPath,target,false);CheckFile(row.FullPath);rows.Add(new(){FullPath=target,RelativePath=name,ResourceId=row.ResourceId,Preset=row.Preset});}
   StreamingConfig.Save(stage,rows.Select(MappingRecord.FromRow).ToArray(),false,ConfigStamp.Missing,token);
   token.ThrowIfCancellationRequested();Directory.Move(stage,output);
  } catch { // Keep partial artifacts inspectable, never delete a directory recursively.
   throw new IOException("La exportación no terminó. Los originales se conservan; los archivos parciales están en "+stage);
  }
 }
}