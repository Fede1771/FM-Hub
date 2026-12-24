using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace FmGraphicsStudio;

public partial class MainWindow
{
    internal static async Task<int> RunSuiteTests(string output)
    {
        Directory.CreateDirectory(output);
        Environment.SetEnvironmentVariable("TOUCHLINE_SUITE_TEST", "1");
        var window = new MainWindow();
        window.EnableSuite(configFirst: true);
        window.Show();
        var results = new List<object>();
        async Task Check(string name, Func<Task> test)
        {
            try { await test(); results.Add(new { name, passed = true }); }
            catch (Exception ex) { results.Add(new { name, passed = false, error = ex.ToString() }); }
        }
        void Require(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        async Task Until(Func<bool> condition, int seconds = 30)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition()) { if (DateTime.UtcNow > deadline) throw new TimeoutException("Suite state did not settle"); await Task.Delay(50); }
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, name)); png.Save(stream);
        }
        await Check("A Config-only window closes without starting the analyzer", async () => {
            var configOnly = new MainWindow();
            configOnly.EnableSuite(configFirst: true);
            configOnly.Show();
            Require(configOnly._analyzerService.ProcessId is null, "Config-only opened the analyzer");
            configOnly.Close();
            await Until(() => configOnly._closed);
            Require(configOnly._analyzerService.ProcessId is null, "Config-only left a backend running");
        });
        await Check("Config FM starts independently without starting the analyzer", async () => {
            Require(window.Title == "FMHub", "Unexpected main window title");
            Require(!window.AnalyzerActive && window._analyzerService.ProcessId is null, "Analyzer was required for Config FM");
            var pack = Path.Combine(output, "synthetic-pack"); Directory.CreateDirectory(pack);
            for (var i = 1; i <= 6; i++)
            {
                var bitmap = BitmapSource.Create(200, 200, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(new byte[] { 80, 160, 210, 255 }, 40000).SelectMany(pixel => pixel).ToArray(), 800);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(pack, (9000 + i) + ".png")); png.Save(stream);
            }
            await window.LoadFolder(pack);
            await Until(() => !window._busy && !window._updating);
            Require(window._rows.Count == 6 && window.GenerateButton.IsEnabled, "Config did not load all images");
            Capture("suite-config-desktop.png");
        });
        await Check("Both modules retain their state when switching in the same window", async () => {
            window.SearchBox.Text = "9001"; await Until(() => window._matches.Count == 1);
            var row = window._rows[0]; row.ResourceId = "99001";
            window.SelectModule(true); await window.EnsureAnalyzerAsync();
            await Until(() => window._analyzer?.CoreWebView2 is not null && window._analyzerMessage!.Visibility == Visibility.Collapsed, 90);
            var js = await window._analyzer!.ExecuteScriptAsync("window.__suitePreserved = 'kept'; document.title");
            Require(js.Contains("FM Hub"), "Analyzer document missing");
            var pid = window._analyzerService.ProcessId;
            window.SelectModule(false);
            Require(window.SearchBox.Text == "9001" && row.ResourceId == "99001", "Config lost edits or search");
            window.SelectModule(true); await window.EnsureAnalyzerAsync();
            Require(await window._analyzer.ExecuteScriptAsync("window.__suitePreserved") == "\"kept\"" && pid == window._analyzerService.ProcessId, "Analyzer reloaded on switching");
            Require(Application.Current.Windows.OfType<MainWindow>().Count() == 1, "More than one main window");
            window.SelectModule(false);
        });
        await Check("Config FM exports every included image even with a search active", async () => {
            await Until(() => window.GenerateButton.IsEnabled && !window._updating);
            window.GenerateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => File.Exists(Path.Combine(window._root!, "config.xml")) && !window._saving);
            var xml = XDocument.Load(Path.Combine(window._root!, "config.xml"));
            Require(xml.Descendants("list").Elements("record").Count() == 6, "Search changed export scope");
            Require(xml.ToString().Contains("99001/portrait"), "Edited ID missing in export");
        });
        IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject {
            for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is T found)yield return found;foreach(var nested in Children<T>(child))yield return nested;}
        }
        void CaptureTool(Window tool,string name){tool.UpdateLayout();var bitmap=new RenderTargetBitmap((int)tool.ActualWidth,(int)tool.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(tool);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(output,name));png.Save(file);}
        await Check("Portrait tool inherits theme and prepares a synthetic image with the distributed worker",async()=>{
            window.Portrait_Click(window,new RoutedEventArgs());var tool=window.OwnedWindows.Cast<Window>().Single();
            try {
                await Until(()=>tool.IsLoaded);tool.UpdateLayout();
                Require(tool.TryFindResource(typeof(Button)) is Style,"Tool lost the native button theme");
                var photo=Children<TextBox>(tool).Single(c=>System.Windows.Automation.AutomationProperties.GetAutomationId(c)=="PortraitPhoto");photo.Text=Path.Combine(output,"synthetic-pack","9001.png");
                Children<CheckBox>(tool).Single(c=>c.IsVisible&&c.Content?.ToString()?.StartsWith("Detectar")==true).IsChecked=false;
                var save=Children<Button>(tool).Single(b=>b.Content?.ToString()=="Guardar retrato PNG…");Require(!save.IsEnabled,"Save enabled without preview");
                Children<Button>(tool).Single(b=>b.Content?.ToString()=="Preparar vista previa").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>save.IsEnabled,90);Require(Children<Image>(tool).Single(img=>System.Windows.Automation.AutomationProperties.GetAutomationId(img)=="PortraitPreview").Source is BitmapSource,"Portrait preview missing");CaptureTool(tool,"suite-portrait-tool.png");
                tool.Width=720;tool.Height=540;await Task.Delay(100);Require(Children<ScrollViewer>(tool).First().ScrollableHeight>0,"Compact portrait workflow is not scrollable");
            } finally {tool.Close();}
        });
        await Check("Batch portrait tool processes synthetic images and populates themed grid",async()=>{
            window.BatchPortraits_Click(window,new RoutedEventArgs());var tool=window.OwnedWindows.Cast<Window>().Single();
            try {
                await Until(()=>tool.IsLoaded);tool.UpdateLayout();
                Require(tool.TryFindResource(typeof(DataGrid)) is Style,"Batch grid lost its theme");
                var p1=Path.Combine(output,"synthetic-pack","9001.png");var p2=Path.Combine(output,"synthetic-pack","9002.png");
                window._batchLoader!([p1,p2]);
                Children<CheckBox>(tool).Single(c=>c.IsVisible&&c.Content?.ToString()?.StartsWith("Detectar")==true).IsChecked=false;
                var export=Children<Button>(tool).Single(b=>b.Content?.ToString()=="Exportar pack de retratos…");Require(!export.IsEnabled,"Batch export enabled before processing");
                Children<Button>(tool).Single(b=>b.Content?.ToString()=="Procesar lote").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>export.IsEnabled,90);
                var grid=Children<DataGrid>(tool).Single();Require(grid.Items.Count==2,"Batch grid missing processed rows");
                grid.SelectedIndex=0;await Until(()=>Children<Image>(tool).Single(img=>System.Windows.Automation.AutomationProperties.GetAutomationId(img)=="BatchPortraitPreview").Source is BitmapSource,10);
            } finally {tool.Close();}
        });
        await Check("Merge tool compares synthetic packs with a themed virtualized conflict table",async()=>{
            var second=Path.Combine(output,"synthetic-pack-b");Directory.CreateDirectory(second);File.Copy(Path.Combine(output,"synthetic-pack","9002.png"),Path.Combine(second,"9002.png"),true);
            window.MergePacks_Click(window,new RoutedEventArgs());var tool=window.OwnedWindows.Cast<Window>().Single();
            try {
                await Until(()=>tool.IsLoaded);tool.UpdateLayout();Require(tool.TryFindResource(typeof(DataGrid)) is Style,"Merge table lost its theme");
                var boxes=Children<TextBox>(tool).Where(c=>c.IsReadOnly).ToList();boxes[0].Text=Path.Combine(output,"synthetic-pack");boxes[1].Text=second;
                Children<Button>(tool).Single(b=>b.Content?.ToString()=="Comparar packs").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var grid=Children<DataGrid>(tool).Single();await Until(()=>grid.Items.Count==1);Require(grid.EnableRowVirtualization,"Conflict table lost virtualization");Require(grid.Background==tool.FindResource("TableBrush"),"Conflict table lost dark background");grid.SelectedIndex=0;CaptureTool(tool,"suite-merge-tool.png");
                var export=Children<Button>(tool).Single(b=>b.Content?.ToString()=="Exportar pack combinado…");Require(export.IsEnabled,"Valid merge not exportable");
                var picker=Children<ComboBox>(tool).Single();picker.SelectedItem=Presets.ByKey("club-small");Require(!export.IsEnabled&&grid.Items.Count==0,"Changed rule retained an old merge plan");
            } finally {tool.Close();}
        });
        await Check("Both sections fit the compact native window", async () => {
            window.Width = 760; window.Height = 680; await Task.Delay(350);
            Require(window.GenerateButton.IsVisible && window._configTab!.IsVisible && window.MainViewport.ActualHeight > 0, "Compact layout hid controls");
            Capture("suite-config-compact.png");
            window.Width = 1360; window.Height = 920;
        });
        await Check("Analyzer failure leaves Config FM available and supports retry", async () => {
            await window._analyzerService.StopAsync();
            window.ShowAnalyzerError("Prueba de recuperación: motor detenido.");
            window.SelectModule(false);
            Require(window._rows.Count == 6 && window.GenerateButton.IsEnabled, "Config unusable after analyzer stopped");
            window.SelectModule(true); await window.EnsureAnalyzerAsync();
            await Until(() => window._analyzerMessage!.Visibility == Visibility.Collapsed, 90);
            Require(window._analyzerService.ProcessId is not null, "Retry failed");
        });
        await Check("Analyzer Exit closes the suite and stops its owned process", async () => {
            var pid = window._analyzerService.ProcessId;
            await window._analyzer!.ExecuteScriptAsync("document.querySelector('[data-action=shutdown]').click()");
            await Until(() => window._closed);
            Require(window._analyzerService.ProcessId is null, "Backend still owned");
            if (pid.HasValue)
            {
                try { using var process = System.Diagnostics.Process.GetProcessById(pid.Value); Require(process.HasExited, "Backend survived stop"); }
                catch (ArgumentException) { }
            }
        });
        window._suiteCanClose = true; window._analyzer?.Dispose(); if (!window._closed) window.Close();
        var failures = results.Count(r => JsonSerializer.Serialize(r).Contains("\"passed\":false"));
        await File.WriteAllTextAsync(Path.Combine(output, "suite-test-results.json"), JsonSerializer.Serialize(new { passed = failures == 0, tests = results }, new JsonSerializerOptions { WriteIndented = true }));
        return failures == 0 ? 0 : 1;
    }
}
