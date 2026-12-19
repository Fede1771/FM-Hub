using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FmGraphicsStudio;

public static class SelfTests
{
    public static int Run(string directory)
    {
        var root=Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        var results=new List<object>(); var failures=0;
        void Test(string name,Action action) { try { action(); results.Add(new {name,passed=true}); } catch(Exception ex) { failures++; results.Add(new {name,passed=false,error=ex.ToString()}); } }
        void Require(bool condition,string message) { if(!condition) throw new Exception(message); }
        GraphicRow Row(string name,string id,string preset="face") => new() {FullPath=Path.Combine(root,name),RelativePath=name,ResourceId=id,Preset=Presets.ByKey(preset)};
        Test("numeric portrait matches original application's observed XML",()=>{
            var doc=MappingEngine.Build([Row("1001.png","1001")]);
            var map=doc.Descendants("list").Elements("record").Single();
            Require((string?)map.Attribute("from")=="1001" && (string?)map.Attribute("to")=="graphics/pictures/person/1001/portrait","Original mapping mismatch");
        });
        Test("safe IDs: distinguish absent, inferred and ambiguous numbers",()=>{
            Require(MappingEngine.SuggestId("1001")=="1001","Numeric name");
            Require(MappingEngine.SuggestId("name_1002")=="1002","One numeric group");
            Require(MappingEngine.SuggestId("player_1001_2026")=="","Ambiguous ID must stay empty");
            Require(MappingEngine.SuggestId("player")=="","No implicit ID zero");
        });
        Test("installed faces comparison and face_ID export keep originals and build mappings",()=>{
            var fixture=Path.Combine(root,"installed-faces-"+Guid.NewGuid().ToString("N"));
            var source=Path.Combine(fixture,"source"); var installed=Path.Combine(fixture,"installed");
            var outputParent=Path.Combine(fixture,"output");
            Directory.CreateDirectory(source);Directory.CreateDirectory(installed);Directory.CreateDirectory(outputParent);
            var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a2ioAAAAASUVORK5CYII=");
            File.WriteAllBytes(Path.Combine(source,"123.png"),png);
            File.WriteAllBytes(Path.Combine(source,"face_124.png"),png);
            File.WriteAllBytes(Path.Combine(installed,"face_124.png"),png);
            File.WriteAllBytes(Path.Combine(source,"notes.png"),png);
            var bitmap=BitmapSource.Create(2,1,96,96,PixelFormats.Bgr24,null,new byte[]{0,0,255,0,255,0},6);
            var jpeg=new JpegBitmapEncoder();jpeg.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(Path.Combine(source,"125.jpg")))jpeg.Save(stream);
            var result=InstalledFaces.Compare(source,installed);
            Require(result.Images.Count==3&&result.PresentCount==1&&result.MissingCount==2&&result.Skipped==1,"Comparison counts wrong");
            try{InstalledFaces.Compare(fixture,source);throw new Exception("Nested folders accepted");}catch(IOException ex) when(ex.Message.Contains("independientes")){}
            Require(result.Images.Single(i=>i.Id=="123").ExpectedName=="face_123.png","Expected name wrong");
            try{InstalledFaces.RequireOutputOutsideInputs(Path.Combine(installed,"list.txt"),result);throw new Exception("Report allowed inside installed faces");}catch(IOException){}
            var missing=InstalledFaces.Export(result,true,outputParent);
            Require(File.Exists(Path.Combine(missing,"face_123.png"))&&File.Exists(Path.Combine(missing,"face_125.png"))&&!File.Exists(Path.Combine(missing,"face_124.png")),"Missing-only export wrong");
            Require(File.ReadAllBytes(Path.Combine(missing,"face_123.png")).SequenceEqual(png),"PNG bytes changed");
            var converted=BitmapDecoder.Create(new Uri(Path.Combine(missing,"face_125.png")),BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            Require(converted.PixelWidth==2&&converted.PixelHeight==1,"JPEG dimensions changed during conversion");
            var records=MappingEngine.ReadConfig(Path.Combine(missing,"config.xml")).Descendants("list").Elements("record").ToArray();
            Require(records.Length==2&&records.Any(r=>(string?)r.Attribute("from")=="face_125"&&(string?)r.Attribute("to")=="graphics/pictures/person/125/portrait"),"Exported config mapping wrong");
            var complete=InstalledFaces.Export(result,false,outputParent);
            Require(Directory.EnumerateFiles(complete,"face_*.png").Count()==3,"Complete export omitted a face");
            Require(File.Exists(Path.Combine(source,"123.png"))&&File.Exists(Path.Combine(installed,"face_124.png")),"Original images changed");
            File.WriteAllBytes(Path.Combine(source,"face_123.png"),png);
            try{InstalledFaces.Compare(source,installed);throw new Exception("Duplicate source ID accepted");}catch(IOException ex) when(ex.Message.Contains("más de una imagen")){}
        });
        Test("PNG audit distinguishes trailing data from truncation",()=>{
            var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a2ioAAAAASUVORK5CYII=");
            Require(PackAudit.ValidatePng(png)==0,"Valid PNG rejected");
            Require(PackAudit.ValidatePng(png.Concat(new byte[]{1,2,3}).ToArray())==3,"Trailing data is not corruption");
            try { PackAudit.ValidatePng(png[..^5]); throw new Exception("Truncated PNG accepted"); } catch(InvalidDataException) { }
        });
        Test("mapping families retain supported variants without face icons",()=>{
            Require(Presets.All.Count==23,"Expected 23 variants after removing face icons");
            Require(Presets.ByKey("club-small").Target("123")=="graphics/pictures/club/123/icon","Small club route");
            Require(Presets.ByKey("competition-left").Target("123")=="graphics/pictures/comp/123/logo/background/left","Left route");
            Require(Presets.ByKey("nation-right").Target("123")=="graphics/pictures/nation/123/logo/background/right","Right route");
            Require(Presets.ByKey("kit-third").Target("123")=="graphics/pictures/team/123/kits/third","Kit route");
            Require(Presets.ByKey("background-stadium").Target("123")=="graphics/pictures/stadium/123/background","Stadium route");
        });
        Test("face icons cannot be selected, imported or generated and are removed from merges",()=>{
            Require(!Presets.All.Any(p=>p.Entity=="person" && p.Suffix=="icon"),"Face icon preset still exposed");
            var existing=XDocument.Parse("<record><list id='maps'><record from='obsolete' to='graphics/pictures/person/12/icon'/><record from='club' to='graphics/pictures/club/20/icon'/></list></record>");
            Require(!MappingEngine.ParseExistingMappings(existing).ContainsKey("obsolete"),"Face icons imported");
            var merged=MappingEngine.Build([Row("12.png","12")],existing);
            Require(merged.Descendants("list").Elements("record").Count()==2 && !merged.Descendants("record").Any(e=>MappingEngine.IsFaceIconTarget((string?)e.Attribute("to"))),"Obsolete face icon retained");
            var row=Row("12.png","12"); row.Preset=new Preset("obsolete","Old icon","Retratos","person","icon");
            try { MappingEngine.Build([row]); throw new Exception("Face icon export accepted"); } catch(InvalidOperationException) { }
        });
        Test("iconfaces folders are skipped recursively and when opened directly",()=>{
            var folder=Path.Combine(root,"icons-"+Guid.NewGuid().ToString("N"));
            var faces=Path.Combine(folder,"faces"); var icons=Path.Combine(folder,"IconFaces");
            Directory.CreateDirectory(faces); Directory.CreateDirectory(Path.Combine(icons,"nested"));
            File.WriteAllText(Path.Combine(faces,"12.png"),"fixture"); File.WriteAllText(Path.Combine(icons,"12.png"),"fixture");
            var scan=MappingEngine.Scan(folder,true,Presets.All[0]);
            Require(scan.Rows.Count==1 && scan.Rows[0].Source=="faces/12" && scan.Warnings.Count==1,"Icon directory included");
            Require(MappingEngine.Scan(icons,false,Presets.All[0]).Rows.Count==0,"Direct icon folder allowed");
            Require(MappingEngine.Scan(Path.Combine(icons,"nested"),false,Presets.All[0]).Warnings.Count==1,"Nested icon folder allowed");
        });
        Test("invalid IDs and duplicate destinations block export",()=>{
            var rows=new[]{Row("a.png","12"),Row("b.jpg","12"),Row("x.png","0")}; MappingEngine.Validate(rows);
            Require(rows.All(r=>!r.IsValid),"Invalid rows accepted");
            try { MappingEngine.Build(rows); throw new Exception("Export accepted invalid rows"); } catch(InvalidOperationException) { }
        });
        Test("same base PNG/JPG is ambiguous even with different IDs",()=>{
            var rows=new[]{Row("1001.png","1001"),Row("1001.jpg","1002")}; MappingEngine.Validate(rows);
            Require(rows.All(r=>r.Problem=="Nombre base duplicado"),"Extension collision missed");
        });
        Test("exclusion resolves duplicates and does not enter XML",()=>{
            var a=Row("a.png","12"); var b=Row("b.png","12"); b.Included=false;
            var doc=MappingEngine.Build([a,b]); Require(doc.Descendants("list").Elements("record").Count()==1,"Excluded image exported");
        });
        Test("Unicode and XML attribute escaping round trip",()=>{
            var row=Row("España & equipo_15.png","15");
            var xml=MappingEngine.XmlText(MappingEngine.Build([row]));
            Require(xml.Contains("&amp;") && (string?)XDocument.Parse(xml).Descendants("list").Elements("record").Single().Attribute("from")=="España & equipo_15","Escaping broke filename");
        });
        Test("merge preserves other targets, metadata and comments",()=>{
            var existing=XDocument.Parse("<record><boolean id='preload' value='true'/><!-- keep --><list id='maps'><record from='old' to='graphics/pictures/person/15/portrait'/><record from='other' to='graphics/pictures/club/20/logo'/></list></record>");
            var merged=MappingEngine.Build([Row("new.png","15")],existing);
            Require(merged.Descendants("list").Elements("record").Count()==2,"Unrelated mapping lost");
            Require((string?)merged.Descendants("boolean").Single().Attribute("value")=="true","Custom option changed");
            Require(merged.ToString().Contains("keep") && existing.ToString().Contains("old"),"Original document mutated");
        });
        Test("repeated generation keeps formatted mappings readable without blank-line buildup",()=>{
            var folder=Path.Combine(root,"formatted-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,"config.xml");
            File.WriteAllText(path,"<record>\r\n  <!-- keep -->\r\n  <boolean id='preload' value='true' />\r\n  <list id='maps'>\r\n    <record from='old1' to='graphics/pictures/person/1001/portrait' />\r\n    <record from='old2' to='graphics/pictures/person/1002/portrait' />\r\n  </list>\r\n</record>");
            for(var iteration=0;iteration<3;iteration++)
            {
                var before=File.ReadAllBytes(path);
                var backup=MappingEngine.Save(folder,[Row("1001.png","1001"),Row("1002.png","1002")],true,before);
                var text=File.ReadAllText(path); var lines=text.Split('\n');
                Require(lines.Count(l=>l.TrimStart().StartsWith("<record from="))==2,"Mappings collapsed onto one line");
                Require(!lines.Any(string.IsNullOrWhiteSpace),"Blank lines accumulated before mappings");
                Require(text.Contains("keep") && text.Contains("value=\"true\""),"Metadata lost while formatting");
                Require(backup is not null && File.ReadAllBytes(backup).SequenceEqual(before),"Backup mismatch");
            }
        });
        Test("atomic replacement retains exact previous bytes in backup",()=>{
            var folder=Path.Combine(root,"backup-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,"config.xml"); var original=Encoding.UTF8.GetBytes("<record><list id='maps'/></record>"); File.WriteAllBytes(path,original);
            var backup=MappingEngine.Save(folder,[Row("1001.png","1001")],true,original);
            Require(backup is not null && File.ReadAllBytes(backup).SequenceEqual(original),"Backup mismatch");
            Require(MappingEngine.ReadConfig(path).Descendants("list").Elements("record").Count()==1,"New config unreadable");
        });
        Test("merge removes imported mappings when an ID changes or a row is excluded",()=>{
            var a=Row("a.png","123"); a.OriginalTarget=Presets.ByKey("face").Target("10");
            var b=Row("b.png","20"); b.OriginalTarget=b.Target; b.Included=false;
            var existing=XDocument.Parse("<record><list id='maps'><record from='a' to='graphics/pictures/person/10/portrait'/><record from='b' to='graphics/pictures/person/20/portrait'/><record from='other' to='graphics/pictures/club/20/logo'/></list></record>");
            var merged=MappingEngine.Build([a,b],existing);
            var records=merged.Descendants("list").Elements("record").ToList();
            Require(records.Count==2 && records.Any(r=>(string?)r.Attribute("to")==a.Target) && records.All(r=>(string?)r.Attribute("to")!=a.OriginalTarget && (string?)r.Attribute("from")!="b"),"Obsolete mapping remained");
        });
        Test("stale preview cannot overwrite a changed config",()=>{
            var folder=Path.Combine(root,"stale-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder); var path=Path.Combine(folder,"config.xml"); File.WriteAllText(path,"new content");
            try { MappingEngine.Save(folder,[Row("1.png","1")],false,Encoding.UTF8.GetBytes("old content")); throw new Exception("Stale save accepted"); } catch(IOException) { }
            Require(File.ReadAllText(path)=="new content","Changed config was overwritten");
        });
        Test("DTD and external entities are refused",()=>{
            var path=Path.Combine(root,"external.xml"); File.WriteAllText(path,"<!DOCTYPE record [<!ENTITY x SYSTEM 'file:///not-read'>]><record>&x;</record>");
            try { MappingEngine.ReadConfig(path); throw new Exception("DTD accepted"); } catch(System.Xml.XmlException) { }
        });
        Test("recursive scan has relative paths and case-insensitive extensions",()=>{
            var folder=Path.Combine(root,"scan-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(folder,"nested"));
            File.WriteAllText(Path.Combine(folder,"1001.PNG"),"fixture"); File.WriteAllText(Path.Combine(folder,"nested","1002.jpeg"),"fixture"); File.WriteAllText(Path.Combine(folder,"readme.txt"),"fixture");
            Require(MappingEngine.Scan(folder,false,Presets.All[0]).Rows.Count==1,"Nonrecursive scope wrong");
            var scan=MappingEngine.Scan(folder,true,Presets.All[0]); Require(scan.Rows.Count==2 && scan.Rows.Any(r=>r.Source=="nested/1002"),"Recursive source path wrong");
        });
        void Junction(string link, string target)
        {
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { CreateNoWindow = true, UseShellExecute = false };
            start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/J");
            start.ArgumentList.Add(link); start.ArgumentList.Add(target);
            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
            Require(process.ExitCode == 0 && Directory.Exists(link), "Could not create the NTFS test junction");
        }
        Test("NTFS junction aliases are scanned once without duplicate images",()=>{
            var folder=Path.Combine(root,"junction-test-"+Guid.NewGuid().ToString("N"));
            var targetDir=Path.Combine(folder,"real-ssd-target");
            var linkDir=Path.Combine(folder,"symlinked-pack");
            Directory.CreateDirectory(targetDir);
            File.WriteAllText(Path.Combine(targetDir,"2026.png"),"fixture");
            Junction(linkDir, targetDir);
            var scan = MappingEngine.Scan(folder,true,Presets.All[0]);
            Require(scan.Rows.Count == 1 && scan.Rows[0].ResourceId == "2026", "Alias scanned more than once");
            Require(MappingEngine.Scan(linkDir, true, Presets.All[0]).Rows.Count == 1, "Junction root not scanned");
        });
        Test("junction cycles under linked ancestors terminate without repeated images",()=>{
            var folder=Path.Combine(root,"cycle-"+Guid.NewGuid().ToString("N"));
            var target=Path.Combine(folder,"target"); Directory.CreateDirectory(Path.Combine(target,"child"));
            File.WriteAllText(Path.Combine(target,"child","23.png"),"fixture");
            Junction(Path.Combine(folder,"alias"), target);
            Junction(Path.Combine(target,"child","back"), target);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var scan = MappingEngine.Scan(Path.Combine(folder,"alias"), true, Presets.All[0], cancellation.Token);
            Require(scan.Rows.Count == 1 && scan.Warnings.Count == 0,"Cycle produced duplicates or path errors");
        });
        Test("save snapshots do not mutate UI-bound rows or change when edited later",()=>{
            var original = Row("a.png", "10"); var notifications = 0;
            original.PropertyChanged += (_,_) => notifications++;
            var snapshot = original.Snapshot(); original.ResourceId = "20"; notifications = 0;
            var xml = System.Threading.Tasks.Task.Run(() => MappingEngine.Build([snapshot])).GetAwaiter().GetResult();
            Require(notifications == 0 && (string?)xml.Descendants("list").Elements("record").Single().Attribute("to") == Presets.ByKey("face").Target("10"), "Worker shares live rows");
        });
        Test("config import restores ID and preset and normalizes relative separators",()=>{
            var xml = XDocument.Parse("<record><list id='maps'><record from='nested\\photo' to='graphics/pictures/person/123/portrait'/></list></record>");
            var parsed = MappingEngine.ParseExistingMappings(xml);
            Require(parsed["nested/photo"].ResourceId == "123" && parsed["nested/photo"].Preset.Key == "face", "Import mismatch");
        });
        Test("cache cleaning never follows directory junctions outside its root",()=>{
            var folder=Path.Combine(root,"cache-test-"+Guid.NewGuid().ToString("N"));
            var cache=Path.Combine(folder,"cache"); var external=Path.Combine(folder,"external");
            Directory.CreateDirectory(cache); Directory.CreateDirectory(external);
            File.WriteAllText(Path.Combine(cache,"temporary"),"cache"); File.WriteAllText(Path.Combine(external,"keep"),"keep");
            Junction(Path.Combine(cache,"linked"),external);
            var cleaned=CacheCleaner.Clean(cache);
            Require(cleaned.Deleted==1 && cleaned.Skipped==1 && File.ReadAllText(Path.Combine(external,"keep"))=="keep", "Cleaner traversed junction");
        });
        Test("webp modern image format is recognized and mapped alongside PNG and JPG",()=>{
            var folder=Path.Combine(root,"webp-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"8801.webp"),"fixture");
            File.WriteAllText(Path.Combine(folder,"ignore.bmp"),"fixture");
            var scan = MappingEngine.Scan(folder,false,Presets.All[0]);
            Require(scan.Rows.Count==1 && scan.Rows[0].ResourceId=="8801" && scan.Rows[0].Source=="8801","WebP image not scanned");
        });
        Test("incremental validation matches full validation after edits and exclusions", () => {
            var rows = Enumerable.Range(1, 80).Select(i => Row($"image_{i}.png", (i % 13).ToString())).ToList();
            var index = new ValidationIndex(); index.AddRange(rows);
            var random = new Random(42);
            for (var i = 0; i < 200; i++)
            {
                var row = rows[random.Next(rows.Count)];
                row.ResourceId = random.Next(16).ToString(); row.Included = random.Next(4) != 0;
                row.Preset = Presets.ByKey(random.Next(2) == 0 ? "face" : "club-normal");
                index.Update(row);
                var oracle = rows.Select(r => r.Snapshot()).ToList(); MappingEngine.Validate(oracle);
                Require(rows.Select(r => r.Problem).SequenceEqual(oracle.Select(r => r.Problem)), "Incremental validation differs from full validation");
                Require(index.InvalidCount == oracle.Count(r => r.Included && !r.IsValid) && index.ExcludedCount == oracle.Count(r => !r.Included), "Counters are stale");
            }
            var unique = Enumerable.Range(1, 1000).Select(i => Row($"unique_{i}.png", i.ToString())).ToList();
            var single = new ValidationIndex(); single.AddRange(unique);
            unique[0].ResourceId = "2000"; single.Update(unique[0]);
            Require(single.LastUpdatedRows == 1, "A single edit revisited the entire pack");
        });
        Test("scan uses enumerated attributes and handles a final partial batch", () => {
            var folder = Path.Combine(root, "batches-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            IEnumerable<(string Path, FileAttributes Attributes)> Entries()
            {
                yield return (Path.Combine(folder, "offline_900000.png"), FileAttributes.Offline);
                yield return (Path.Combine(folder, "readme.txt"), FileAttributes.Normal);
                for (var i = 1; i <= 100003; i++) yield return (Path.Combine(folder, $"face_{i}.png"), FileAttributes.Normal);
            }
            var sizes = new List<int>();
            var result = MappingEngine.ScanCore(folder, false, Presets.All[0], prepareRow: row => {
                if (row.ResourceId == "100001") row.ResourceId = "1";
            }, batchCompleted: batch => sizes.Add(batch.Count), entriesProvider: _ => Entries());
            Require(sizes.SequenceEqual(new[] {100000, 3}) && result.Rows.Count == 100003 && result.Warnings.Count == 1, "Partial batch or offline metadata was mishandled");
            Require(result.Validation!.InvalidCount == 2, "Rows were validated before importing their IDs");
            // The virtual image files do not exist: success also proves Scan did not stat/open each image.
        });
        Test("compact save snapshots remain immutable when UI rows change", () => {
            var folder = Path.Combine(root, "compact-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var row = Row("before.png", "10");
            var snapshot = MappingRecord.FromRow(row);
            row.ResourceId = "20"; row.Included = false;
            var notifications = 0; row.PropertyChanged += (_, _) => notifications++;
            StreamingConfig.Save(folder, [snapshot], false, ConfigStamp.Missing);
            Require(notifications == 0 && StreamingConfig.ReadExisting(Path.Combine(folder, "config.xml")).Mappings["before"].ResourceId == "10", "Save shared mutable UI rows");
        });
        Test("namespaced metadata is not interpreted as the FM maps list", () => {
            var folder = Path.Combine(root, "namespaced-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml");
            File.WriteAllText(path, "<record><list xmlns='urn:custom' id='maps'><record from='custom' to='custom'/></list><list id='maps'><record xmlns='urn:custom' from='also-custom' to='custom'/><record from='old' to='graphics/pictures/person/10/portrait'/></list></record>");
            var imported = StreamingConfig.ReadExisting(path);
            Require(imported.Error is null && imported.Mappings.Count == 1, "Namespaced metadata was imported as an FM mapping");
            StreamingConfig.Save(folder, [MappingRecord.FromRow(Row("new.png", "10"))], true, imported.Stamp);
            var doc = MappingEngine.ReadConfig(path); XNamespace custom = "urn:custom";
            Require(doc.Root!.Element(custom + "list") is not null && doc.Root.Element("list")!.Element(custom + "record") is not null, "Namespaced metadata was lost");
        });
        Test("streamed merge preserves metadata, unrelated records and escaping", () => {
            var folder = Path.Combine(root, "stream-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml");
            File.WriteAllText(path, "<?xml version='1.0'?><!-- prolog --><?keep data?><record custom='yes'>\r\n<!-- root -->\r\n<boolean id='preload' value='true'/>\r\n<custom xml:space='preserve'> A  B </custom>\r\n<list id='maps' custom='maps'>\r\n<!-- maps --><![CDATA[   ]]><record from='old' to='graphics/pictures/person/10/portrait'/><record from='excluded' to='graphics/pictures/person/20/portrait'/><record from='icon' to='graphics/pictures/person/99/icon'/><record from='other' to='graphics/pictures/club/50/logo'/><custom-map keep='yes'/>\r\n</list></record><!-- tail -->");
            var before = File.ReadAllBytes(path);
            var a = Row("España & equipo.png", "123"); a.OriginalTarget = Presets.All[0].Target("10");
            // This imported row changed its ID; the original source is unchanged.
            var edited = Row("old.png", "11"); edited.OriginalTarget = Presets.All[0].Target("10");
            var excluded = Row("excluded.png", "20"); excluded.OriginalTarget = excluded.Target; excluded.Included = false;
            var backup = MappingEngine.Save(folder, [a, edited, excluded], true, before);
            var text = File.ReadAllText(path); var doc = MappingEngine.ReadConfig(path);
            var list = doc.Root!.Elements("list").Single();
            Require(list.Elements("record").Count() == 3 && list.Elements("record").Any(e => (string?)e.Attribute("from") == "España & equipo"), "Wrong merged records or escaping");
            Require(text.Contains("&amp;") && text.Contains("prolog") && text.Contains("<?keep data?>") && text.Contains("tail") && text.Contains("<![CDATA[   ]]>") && text.Contains(" A  B "), "Metadata or significant text lost");
            Require((string?)doc.Root.Attribute("custom") == "yes" && (string?)list.Attribute("custom") == "maps" && list.Element("custom-map") is not null, "Custom attributes/elements lost");
            Require(backup is not null && File.ReadAllBytes(backup).SequenceEqual(before), "Original backup differs");
            var imported = StreamingConfig.ReadExisting(path);
            Require(imported.Error is null && imported.Mappings["old"].ResourceId == "11" && imported.Stamp == ConfigStamp.Capture(path), "Streaming import differs from the saved file");
        });
        Test("streaming importer refuses DTDs and duplicate maps lists", () => {
            var folder = Path.Combine(root, "invalid-stream-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml");
            foreach (var xml in new[] { "<!DOCTYPE record [<!ENTITY x SYSTEM 'file:///not-read'>]><record>&x;</record>", "<record><list id='maps'/><list id='maps'/></record>", "<wrong/>" })
            {
                File.WriteAllText(path, xml);
                Require(StreamingConfig.ReadExisting(path).Error is not null, "Invalid XML imported");
                var before = ConfigStamp.Capture(path);
                try { StreamingConfig.Save(folder, [MappingRecord.FromRow(Row("1.png", "1"))], true, before); throw new Exception("Invalid merge accepted"); }
                catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
                Require(ConfigStamp.Capture(path) == before && !Directory.GetFiles(folder, ".fmgs-*.tmp").Any(), "Failed merge changed the original or left a temporary file");
            }
        });
        Test("cancellation during a 100000-record batch preserves original and removes temporary output", () => {
            var folder = Path.Combine(root, "cancel-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml"); File.WriteAllText(path, "<record><list id='maps'/></record>");
            var stamp = ConfigStamp.Capture(path);
            var rows = Enumerable.Range(1, 100001).Select(i => MappingRecord.FromRow(Row($"face_{i}.png", i.ToString()))).ToArray();
            using var cancellation = new CancellationTokenSource();
            var progress = new ImmediateProgress<PackProgress>(p => { if (p.Phase == "Escribiendo" && p.Processed == 100000) cancellation.Cancel(); });
            try { StreamingConfig.Save(folder, rows, true, stamp, cancellation.Token, progress); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
            Require(ConfigStamp.Capture(path) == stamp && !Directory.GetFiles(folder, ".fmgs-*.tmp").Any() && !Directory.GetFiles(folder, "*.bak-*").Any(), "Cancellation changed the original or left output behind");
        });
        Test("a config changed during output preparation is never replaced", () => {
            var folder = Path.Combine(root, "racing-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml"); File.WriteAllText(path, "<record/>");
            var stamp = ConfigStamp.Capture(path);
            var rows = Enumerable.Range(1, 100001).Select(i => MappingRecord.FromRow(Row($"face_{i}.png", i.ToString()))).ToArray();
            var progress = new ImmediateProgress<PackProgress>(p => { if (p.Phase == "Escribiendo" && p.Processed == 100000) File.WriteAllText(path, "external change"); });
            try { StreamingConfig.Save(folder, rows, false, stamp, progress: progress); throw new Exception("Changed config overwritten"); }
            catch (IOException) { }
            Require(File.ReadAllText(path) == "external change" && !Directory.GetFiles(folder, ".fmgs-*.tmp").Any(), "External change was lost");
        });
        Test("streaming preview limits records while keeping full-pack validation", () => {
            var folder = Path.Combine(root, "preview-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "config.xml"); File.WriteAllText(path, "<record><!-- keep --><list id='maps'/></record>");
            var stamp = ConfigStamp.Capture(path);
            var rows = Enumerable.Range(1, 1001).Select(i => MappingRecord.FromRow(Row($"face_{i}.png", i.ToString()))).ToArray();
            var text = StreamingConfig.Preview(path, rows, true, stamp);
            Require(XDocument.Parse(text).Descendants("list").Elements("record").Count() == 200 && (text.Contains("1.001") || text.Contains("1,001")), "Preview was not bounded");
            Require(text.Contains("keep") && ConfigStamp.Capture(path) == stamp, "Preview changed the config or metadata");
            rows[^1] = rows[0] with { Source = "another" };
            try { StreamingConfig.Preview(path, rows, true, stamp); throw new Exception("Off-preview duplicate ignored"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("duplicados")) { }
        });
        Test("pending edits track imported, new, excluded, reverted and saved rows incrementally", () => {
            var imported = Row("imported.png", "11"); imported.OriginalTarget = imported.Target;
            var added = Row("added.png", "22");
            var index = new ValidationIndex(); index.AddRange([imported, added]);
            Require(index.PendingCount == 1, "New image not pending or imported image marked dirty");
            imported.ResourceId = "33"; index.Update(imported);
            Require(index.PendingCount == 2, "ID edit missing");
            imported.ResourceId = "11"; index.Update(imported);
            Require(index.PendingCount == 1, "Reverting ID left a false dirty flag");
            added.Included = false; index.Update(added);
            Require(index.PendingCount == 0, "An excluded new image needs no export");
            imported.Included = false; index.Update(imported);
            Require(index.PendingCount == 1, "Excluding imported mapping must be saved");
            index.MarkSaved(imported);
            Require(index.PendingCount == 0 && imported.OriginalTarget is null, "Save baseline wrong");
            imported.Included = true; index.Update(imported); index.MarkSaved(imported);
            imported.Preset = Presets.ByKey("club-normal"); index.Update(imported);
            Require(index.PendingCount == 1 && index.LastUpdatedRows == 1, "Preset edit scans unrelated rows");
            var copy = imported.Snapshot(); var rescan = new ValidationIndex(); rescan.AddRange([copy]);
            Require(rescan.PendingCount == 1, "Rescan discarded unsaved baseline");
            index.MarkSaved(imported); index.MarkSaved(imported);
            Require(index.PendingCount == 0 && imported.OriginalTarget == imported.Target, "Saving twice corrupts the counter");
        });
        Test("pack merge preserves sources, resolves conflicts and creates fresh XML",()=>{
            var a=Path.Combine(root,"merge-a");var b=Path.Combine(root,"merge-b");Directory.CreateDirectory(a);Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a,"100.png"),"first");File.WriteAllText(Path.Combine(b,"100.png"),"second");File.WriteAllText(Path.Combine(b,"200.png"),"unique");
            var plan=PackMerge.Plan(a,b,Presets.ByKey("face"));Require(plan.Conflicts.Count==1&&plan.Unique.Count==1,"Conflict detection");plan.Conflicts[0].UseSecond=true;
            var output=Path.Combine(root,"merged");PackMerge.Export(plan,output);
            Require(Directory.GetFiles(output,"*.png").Select(File.ReadAllText).Order().SequenceEqual(new[]{"second","unique"}),"Conflict choice lost");
            Require(StreamingConfig.ReadExisting(Path.Combine(output,"config.xml")).Mappings.Count==2,"Missing associations");Require(File.ReadAllText(Path.Combine(a,"100.png"))=="first"&&File.ReadAllText(Path.Combine(b,"100.png"))=="second","Sources changed");
            try{PackMerge.Export(plan,output);throw new Exception("Existing output overwritten");}catch(IOException){}
        });
        Test("merge honors existing IDs and rules and refuses ambiguous source duplicates",()=>{
            var a=Path.Combine(root,"merge-map-a");var b=Path.Combine(root,"merge-map-b");Directory.CreateDirectory(a);Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a,"named.png"),"image");var row=new GraphicRow{FullPath=Path.Combine(a,"named.png"),RelativePath="named.png",ResourceId="77",Preset=Presets.ByKey("club-small")};MappingEngine.Save(a,[row],false,null);
            var plan=PackMerge.Plan(a,b,Presets.ByKey("face"));Require(plan.Unique.Single().Target=="graphics/pictures/club/77/icon","Mapping rule lost");
            File.WriteAllText(Path.Combine(b,"id_5.png"),"one");File.WriteAllText(Path.Combine(b,"5.png"),"two");try{PackMerge.Plan(a,b,Presets.ByKey("face"));throw new Exception("Duplicate targets accepted");}catch(IOException){}
        });
        Test("merge reads the closest nested config instead of guessing the filename ID",()=>{
            var a=Path.Combine(root,"merge-nested-a");var child=Path.Combine(a,"faces");var b=Path.Combine(root,"merge-nested-b");Directory.CreateDirectory(child);Directory.CreateDirectory(b);File.WriteAllText(Path.Combine(child,"named.png"),"image");var row=new GraphicRow{FullPath=Path.Combine(child,"named.png"),RelativePath="named.png",ResourceId="987",Preset=Presets.ByKey("face")};MappingEngine.Save(child,[row],false,null);
            var plan=PackMerge.Plan(a,b,Presets.ByKey("club-small"));Require(plan.Unique.Single().Target=="graphics/pictures/person/987/portrait","Nested association ignored");
        });
        Test("merge refuses a changed source config after review",()=>{
            var a=Path.Combine(root,"merge-changed-a");var b=Path.Combine(root,"merge-changed-b");Directory.CreateDirectory(a);Directory.CreateDirectory(b);File.WriteAllText(Path.Combine(a,"55.png"),"image");
            var plan=PackMerge.Plan(a,b,Presets.ByKey("face"));File.WriteAllText(Path.Combine(a,"config.xml"),"changed");var output=Path.Combine(root,"merge-changed-output");
            try{PackMerge.Export(plan,output);throw new Exception("Changed config accepted");}catch(IOException){}Require(!Directory.Exists(output),"Stale pack published");
        });
        Test("cancelled merge does not publish an output pack",()=>{
            var output=Path.Combine(root,"merge-cancelled");using var cancellation=new CancellationTokenSource();cancellation.Cancel();var source=Path.Combine(root,"cancel-source.png");File.WriteAllText(source,"source");
            var row=new GraphicRow{FullPath=source,RelativePath="1.png",ResourceId="1",Preset=Presets.ByKey("face")};try{PackMerge.Export(new([row],[],0,[]),output,cancellation.Token);throw new Exception("Cancellation ignored");}catch(IOException){}Require(!Directory.Exists(output),"Partial pack was published");
        });
        Test("portrait export names each file face_ID.png and maps it in config.xml",()=>{
            var a=Path.Combine(root,"portrait-a.png");var b=Path.Combine(root,"portrait-b.png");File.WriteAllText(a,"a");File.WriteAllText(b,"b");
            var rows=new[]{("2000468148",a),("77",b)}.Select(x=>new GraphicRow{FullPath=x.Item2,RelativePath=PackMerge.PortraitFileName(x.Item1),ResourceId=x.Item1,Preset=Presets.ByKey("face")}).ToList();
            var output=Path.Combine(root,"portrait-pack");PackMerge.Export(new(rows,[],0,[]),output,fileName:r=>PackMerge.PortraitFileName(r.ResourceId));
            Require(File.ReadAllText(Path.Combine(output,"face_2000468148.png"))=="a"&&File.ReadAllText(Path.Combine(output,"face_77.png"))=="b","Portrait files not named face_ID.png");
            var xml=File.ReadAllText(Path.Combine(output,"config.xml"));Require(xml.Contains("\"face_2000468148\"")&&xml.Contains("person/2000468148/portrait"),"Portrait mapping missing face_ID source");
            var dup=new[]{rows[0],new GraphicRow{FullPath=b,RelativePath="x.png",ResourceId="2000468148",Preset=Presets.ByKey("face")}}.ToList();
            try{PackMerge.Export(new(dup,[],0,[]),Path.Combine(root,"portrait-dup"),fileName:r=>PackMerge.PortraitFileName(r.ResourceId));throw new Exception("Duplicate portrait names accepted");}catch(IOException){}
        });
        Test("single portrait export writes only face_ID.png with no folder or config.xml",()=>{
            var src=Path.Combine(root,"single-src.png");var src2=Path.Combine(root,"single-src2.png");File.WriteAllText(src,"png-v1");File.WriteAllText(src2,"png-v2");
            var destDir=Path.Combine(root,"single-dest");Directory.CreateDirectory(destDir);
            var dest=Path.Combine(destDir,PackMerge.PortraitFileName("2000500136"));
            PackMerge.ExportSinglePortrait(src,dest);
            Require(File.ReadAllText(dest)=="png-v1","Single portrait PNG content mismatch");
            Require(Directory.GetDirectories(destDir).Length==0&&!File.Exists(Path.Combine(destDir,"config.xml")),"Unexpected subfolder or config.xml created");
            PackMerge.ExportSinglePortrait(src2,dest);
            Require(File.ReadAllText(dest)=="png-v2","Single portrait overwrite failed");
        });
        File.WriteAllText(Path.Combine(root,"test-results.json"),JsonSerializer.Serialize(new {passed=failures==0,tests=results},new JsonSerializerOptions {WriteIndented=true}));
        return failures==0?0:1;
    }
}

public sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
