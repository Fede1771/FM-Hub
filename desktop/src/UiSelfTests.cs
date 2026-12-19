using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using System.Diagnostics;
using System.Windows.Threading;

namespace FmGraphicsStudio;

public static class UiSelfTests
{
    // Exercises the real loading pipeline without generating or changing a pack's XML.
    public static async Task<int> CheckLoad(string folder, string output)
    {
        folder = Path.GetFullPath(folder);
        output = Path.GetFullPath(output);
        if (output.Equals(folder, StringComparison.OrdinalIgnoreCase) || output.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Guardá el informe fuera de la carpeta del pack.");
        Directory.CreateDirectory(output);
        var config = Path.Combine(folder, "config.xml");
        async Task<string?> Hash() => await Task.Run(() => File.Exists(config)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(config))) : null);
        var before = await Hash();
        var window = new MainWindow();
        // Realize the WPF visual tree off screen so the check includes grid layout and decoding.
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -10000;
        window.Top = -10000;
        window.Width = 1280;
        window.Height = 850;
        window.Show();
        var clock = Stopwatch.StartNew();
        var last = clock.Elapsed;
        var maximumGap = TimeSpan.Zero;
        var ticks = 0;
        var heartbeat = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(25) };
        heartbeat.Tick += (_, _) => {
            var now = clock.Elapsed;
            if (now - last > maximumGap) maximumGap = now - last;
            last = now; ticks++;
        };
        heartbeat.Start();
        try
        {
            await window.LoadFolder(folder);
            await window.WaitForSummaryAsync();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            window.UpdateLayout();
            await Task.Delay(100); // Let asynchronous thumbnails finish before the QA capture.
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window); // Include the fixed footer and the window background too.
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(output, "loaded-pack.png"))) encoder.Save(stream);
            await Task.Delay(50);
            var after = await Hash();
            var ready = ((Button)window.FindName("GenerateButton")).IsEnabled;
            var passed = before == after && ready && ticks > 0 && maximumGap < TimeSpan.FromSeconds(2);
            File.WriteAllText(Path.Combine(output, "load-performance.json"), JsonSerializer.Serialize(new {
                passed, readOnly = true, folder, configUnchanged = before == after, configSha256 = after,
                total = ((TextBlock)window.FindName("BadgeTotal")).Text,
                page = ((TextBlock)window.FindName("PageLabel")).Text,
                status = ((TextBlock)window.FindName("StatusLabel")).Text,
                visibleRows = ((DataGrid)window.FindName("RowsGrid")).Items.Count,
                elapsedSeconds = clock.Elapsed.TotalSeconds, dispatcherTicks = ticks,
                maximumDispatcherGapMs = maximumGap.TotalMilliseconds
            }, new JsonSerializerOptions { WriteIndented = true }));
            return passed ? 0 : 1;
        }
        finally { heartbeat.Stop(); window.Close(); }
    }

    public static async Task<int> Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var pack = Path.Combine(directory, "pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(pack, "nested"));
        void Png(string path)
        {
            var red = Path.GetFileName(path) == "1002.png" ? (byte)128 : (byte)255;
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] {0,128,red,255}, 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(path); encoder.Save(stream);
        }
        Png(Path.Combine(pack, "1001.png")); Png(Path.Combine(pack, "1002.png"));
        Png(Path.Combine(pack, "nested", "1003.png"));
        var tests = new List<object>();
        var failures = 0;
        async Task Test(string name, Func<Task> test)
        {
            try { await test(); tests.Add(new {name, passed = true}); }
            catch (Exception ex) { failures++; tests.Add(new {name, passed = false, error = ex.ToString()}); }
        }
        void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (!condition()) { if (DateTime.UtcNow > deadline) throw new TimeoutException(); await Task.Delay(20); }
        }
        var window = new MainWindow();
        T Control<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }
        var grid = Control<DataGrid>("RowsGrid");
        List<GraphicRow> Rows() => grid.ItemsSource.Cast<GraphicRow>().ToList();
        try
        {
            await Test("first run explains the next action and disables pack-wide changes", () => {
                Require(Control<Border>("EmptyState").Visibility == Visibility.Visible && Control<Button>("EmptyStateAction").Content.ToString() == "Elegir carpeta…", "First-run recovery missing");
                Require(!Control<Button>("ApplyAllButton").IsEnabled && !Control<Button>("GenerateButton").IsEnabled, "Actions enabled without a pack");
                return Task.CompletedTask;
            });
            await Test("shared text and focus colors retain contrast on interactive surfaces", () => {
                double Channel(byte value) { var c = value / 255d; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
                double Luminance(string key) { var c = ((SolidColorBrush)window.FindResource(key)).Color; return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B); }
                foreach (var (foreground, background, minimum) in new[] {
                    ("Muted", "TableBrush", 4.5), ("Muted", "MenuHoverBrush", 4.5),
                    ("TextBrush", "ControlBrush", 4.5), ("RuleTextBrush", "SelectionBrush", 4.5),
                    ("OnAccentBrush", "AccentBrush", 4.5), ("WarningBrush", "WindowBrush", 4.5),
                    ("AccentBrush", "SelectionBrush", 3d) })
                {
                    var a = Luminance(foreground); var b = Luminance(background);
                    var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                    Require(ratio >= minimum, $"{foreground}/{background} contrast is {ratio:F2}:1");
                }
                return Task.CompletedTask;
            });
            await Test("load real PNGs and render the selected preview", async () => {
                await window.LoadFolder(pack);
                await Until(() => Control<Image>("SelectedImage").Source is not null);
                Require(Rows().Count == 2 && Control<Image>("SelectedImage").Source is not null, "Load or decoder failed");
                Require(Control<TextBlock>("SaveStateText").Text.Contains("sin guardar"), "New mappings are not marked pending");
            });
            await Test("installed faces tool compares IDs and keeps export separate", async () => {
                var installed = Path.Combine(directory, "installed-faces");
                Directory.CreateDirectory(installed);
                File.Copy(Path.Combine(pack, "1002.png"), Path.Combine(installed, "face_1002.png"), true);
                window.Show();
                await Until(() => window.IsLoaded);
                window.CompareInstalledFaces_Click(window, new RoutedEventArgs());
                var tool = window.OwnedWindows.Cast<Window>().Single();
                try
                {
                    await Until(() => tool.IsLoaded);
                    var installedBox = Descendants<TextBox>(tool).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Carpeta de caras instaladas");
                    installedBox.Text = installed;
                    var compare = Descendants<Button>(tool).Single(button => button.Content?.ToString() == "Comparar");
                    Require(compare.IsEnabled, "Compare stayed disabled after choosing both folders");
                    compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var resultGrid = Descendants<DataGrid>(tool).Single();
                    await Until(() => resultGrid.Items.Count == 2);
                    Require(resultGrid.EnableRowVirtualization && resultGrid.Items.Cast<InstalledFace>().All(face => !face.Present), "Missing faces view is wrong");
                    var scope = Descendants<ComboBox>(tool).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Imágenes a preparar");
                    Require(scope.IsEnabled && Descendants<Button>(tool).Single(button => button.Content?.ToString() == "Preparar pack face_ID…").IsEnabled, "Export was not offered after comparison");
                    var filter = Descendants<ComboBox>(tool).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Filtrar resultado de la comparación");
                    filter.SelectedIndex = 1;
                    Require(resultGrid.Items.Count == 3, "Present faces disappeared from full view");
                    filter.SelectedIndex = 0;
                    tool.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)tool.ActualWidth, (int)tool.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(tool);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(Path.Combine(directory, "ui-installed-faces-tool.png"))) encoder.Save(stream);
                    tool.Width = 720; tool.Height = 540;
                    await Task.Delay(100);
                    Require(Descendants<ScrollViewer>(tool).First().ScrollableHeight > 0, "Compact comparison tool cannot scroll");
                }
                finally { tool.Close(); window.Hide(); }
            });
            await Test("no-result search offers recovery without changing included images", async () => {
                Control<TextBox>("SearchBox").Text = "no-such-file-xyz";
                await window.WaitForSummaryAsync();
                Require(Control<Border>("EmptyState").Visibility == Visibility.Visible && Control<TextBlock>("EmptyStateTitle").Text == "No hay coincidencias", "Empty search is unexplained");
                Require(Control<Button>("GenerateButton").IsEnabled, "Search incorrectly blocks full-pack generation");
                Control<Button>("EmptyStateAction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await window.WaitForSummaryAsync();
                Require(Rows().Count == 2 && Rows().All(r => r.Included) && Control<Border>("EmptyState").Visibility == Visibility.Collapsed, "Recovery changed inclusion or failed to reset search");
            });
            await Test("indexed PNG transparency is materialized after its stream is closed", () => {
                var path = Path.Combine(directory,"palette.png");
                // Fixed indexed PNG: opaque red then transparent black. Using an
                // independently encoded fixture avoids testing the WPF encoder.
                File.WriteAllBytes(path,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAMAAADD/I+4AAAABlBMVEX/AAAAAABBoxIDAAAAAnRSTlP/AOW3MEoAAAALSURBVHicY2BgBAAABAACv3o/SgAAAABJRU5ErkJggg=="));
                var preview=ThumbnailConverter.Load(path,2);
                Require(preview is not null && preview.Format==PixelFormats.Pbgra32,"Preview is not materialized");
                var pixels=new byte[8]; preview!.CopyPixels(pixels,8,0);
                Require(pixels[2]==255 && pixels[3]==255 && pixels[7]==0,"Palette or alpha lost: " + string.Join(",", pixels));
                return Task.CompletedTask;
            });
            await Test("rapid selection never publishes a stale asynchronous preview", async () => {
                grid.SelectedItem = Rows()[0]; grid.SelectedItem = Rows()[1];
                await Until(() => Control<Image>("SelectedImage").Source is BitmapSource);
                var image = (BitmapSource)Control<Image>("SelectedImage").Source;
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                Require(image.IsFrozen && pixels[2] == 128 && Control<TextBlock>("SelectedName").Text == "1002.png", "Old preview overwrote the latest selection");
            });
            await Test("choosing a preset does not rewrite the pack; apply selection changes only selected rows", () => {
                grid.SelectedItems.Clear(); grid.SelectedItem = Rows()[0];
                Control<RadioButton>("CategoryLogos").IsChecked = true;
                Require(Rows().All(r => r.Preset.Key == "face"), "Preset selection rewrote rows");
                Control<Button>("ApplySelectedButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(Rows()[0].Preset.Key == "club-normal" && Rows()[1].Preset.Key == "face", "Selection applied to wrong rows");
                return Task.CompletedTask;
            });
            await Test("recursive rescan keeps unsaved IDs, exclusions and presets", async () => {
                Rows()[0].ResourceId = "999"; Rows()[1].Included = false;
                Control<CheckBox>("RecursiveCheck").IsChecked = true;
                await Until(() => Rows().Count == 3 && Control<CheckBox>("RecursiveCheck").IsEnabled);
                await window.WaitForSummaryAsync();
                Require(Rows()[0].ResourceId == "999" && Rows()[0].Preset.Key == "club-normal" && !Rows()[1].Included, "Rescan discarded edits");
            });
            await Test("issue filter updates when an invalid row is corrected", async () => {
                Rows()[0].ResourceId = "";
                Control<Button>("BadgeIssuesBtn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await window.WaitForSummaryAsync();
                Require(CollectionViewSource.GetDefaultView(grid.ItemsSource).Cast<object>().Count() == 1, "Issue filter wrong");
                Rows()[0].ResourceId = "999";
                await window.WaitForSummaryAsync();
                Require(!CollectionViewSource.GetDefaultView(grid.ItemsSource).Cast<object>().Any(), "Corrected row remains in issue filter");
                Control<Button>("BadgeTotalBtn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await window.WaitForSummaryAsync();
            });
            await Test("UI saves a snapshot asynchronously and reloads its config", async () => {
                var images = Directory.GetFiles(pack, "*.png").ToDictionary(p => p, p => ConfigStamp.Capture(p));
                var button = Control<Button>("GenerateButton");
                Require(button.IsEnabled, "Valid pack cannot save");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => Control<Grid>("MainSurface").IsEnabled && File.Exists(Path.Combine(pack, "config.xml")));
                var config = MappingEngine.ReadConfig(Path.Combine(pack, "config.xml"));
                Require(config.Descendants("list").Elements("record").Count() == 2, "Wrong exported count");
                Require(Control<TextBlock>("StatusLabel").Text.Contains("generado"), "Success not reported");
                await window.WaitForSummaryAsync();
                Require(Control<TextBlock>("SaveStateText").Text == "Sin cambios pendientes", "Save did not clear pending state");
                Require(images.All(p => ConfigStamp.Capture(p.Key) == p.Value), "Saving modified an image fixture");
            });
            await Test("duplicate IDs disable generation and exclusions resolve them", async () => {
                Rows()[0].Preset = Rows()[2].Preset;
                Rows()[0].ResourceId = Rows()[2].ResourceId;
                await window.WaitForSummaryAsync();
                Require(!Control<Button>("GenerateButton").IsEnabled, "Duplicate accepted by UI");
                Rows()[2].Included = false;
                await window.WaitForSummaryAsync();
                Require(Control<Button>("GenerateButton").IsEnabled, "Excluded duplicate still blocks UI");
            });
            await Test("category controls expose only relevant variants and keep face icons unavailable", () => {
                Control<RadioButton>("CategoryKits").IsChecked=true;
                Control<ComboBox>("KitVariantBox").SelectedIndex=1;
                Require(window.CurrentPreset.Key=="kit-away" && Control<StackPanel>("LogoSelectors").Visibility==Visibility.Collapsed,"Kit selector wrong");
                Control<RadioButton>("CategoryLogos").IsChecked=true;
                Require(Control<ComboBox>("LogoVariantBox").Visibility==Visibility.Collapsed,"Legacy variants visible by default");
                Control<CheckBox>("LegacyVariantsCheck").IsChecked=true;
                Control<ComboBox>("LogoVariantBox").SelectedIndex=1;
                Require(window.CurrentPreset.Key=="club-small","Legacy variant not reachable");
                Control<CheckBox>("LegacyVariantsCheck").IsChecked=false;
                Require(window.CurrentPreset.Key=="club-normal","Hidden legacy variant still active");
                Control<RadioButton>("CategoryFaces").IsChecked=true;
                Require(window.CurrentPreset.Key=="face" && Control<ComboBox>("KitVariantBox").Visibility==Visibility.Collapsed,"Faces selector wrong");
                return Task.CompletedTask;
            });
            await Test("cancel remains accessible while saving and leaves the previous config intact", async () => {
                await window.WaitForSummaryAsync();
                var path = Path.Combine(pack, "config.xml");
                var before = ConfigStamp.Capture(path);
                Control<Button>("GenerateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var cancel = Control<Button>("CancelOperationButton");
                Require(cancel.IsEnabled && cancel.Visibility == Visibility.Visible, "Cancel was disabled with the main surface");
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => Control<Grid>("MainSurface").IsEnabled);
                await window.WaitForSummaryAsync();
                Require(ConfigStamp.Capture(path) == before && !Directory.GetFiles(pack, ".fmgs-*.tmp").Any(), "Cancel replaced the original config");
            });
            await Test("presentation distinguishes rule choice, reversible edits and generation options", async () => {
                var folder = Path.Combine(directory, "presentation-pack"); Directory.CreateDirectory(folder);
                Png(Path.Combine(folder, "1.png")); Png(Path.Combine(folder, "2.png"));
                File.WriteAllText(Path.Combine(folder, "config.xml"), MappingEngine.Build(Enumerable.Range(1, 2).Select(i => new GraphicRow {
                    FullPath = Path.Combine(folder, $"{i}.png"), RelativePath = $"{i}.png", ResourceId = i.ToString()
                }).ToList()).ToString());
                var ui = new MainWindow();
                T Part<T>(string name) where T : FrameworkElement => (T)ui.FindName(name);
                try
                {
                    await ui.LoadFolder(folder);
                    var state = Part<TextBlock>("SaveStateText");
                    Require(state.Text == "Sin cambios pendientes", "Imported XML is dirty");
                    Part<RadioButton>("CategoryLogos").IsChecked = true;
                    Require(state.Text == "Sin cambios pendientes" && Part<TextBlock>("RuleScopeText").Text.Contains("Clubes"), "Rule choice edited rows or is not visible");
                    var first = Part<DataGrid>("RowsGrid").ItemsSource.Cast<GraphicRow>().First();
                    first.ResourceId = "99"; await ui.WaitForSummaryAsync();
                    Require(state.Text == "1 imagen con cambios sin guardar", "ID edit not pending");
                    first.ResourceId = "1"; await ui.WaitForSummaryAsync();
                    Require(state.Text == "Sin cambios pendientes", "Reverted ID still pending");
                    Part<CheckBox>("MergeCheck").IsChecked = false; await ui.WaitForSummaryAsync();
                    Require(state.Text == "Opciones de generación sin guardar", "Merge change not pending");
                    Part<CheckBox>("MergeCheck").IsChecked = true; await ui.WaitForSummaryAsync();
                    Require(state.Text == "Sin cambios pendientes", "Reverted merge is dirty");
                    first.Included = false; await ui.WaitForSummaryAsync();
                    var before = state.Text;
                    Part<Button>("GenerateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Part<Button>("CancelOperationButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => Part<Grid>("MainSurface").IsEnabled); await ui.WaitForSummaryAsync();
                    Require(state.Text == before, "Cancelled save cleared pending edits");
                    await ui.LoadFolder(folder);
                    Require(state.Text == before && !Part<DataGrid>("RowsGrid").ItemsSource.Cast<GraphicRow>().First().Included, "Rescan lost pending exclusion");
                }
                finally { ui.Close(); }
            });
            await Test("600000 rows keep dispatcher responsive, filter across pages and export the entire pack", async () => {
                var largePack = Path.Combine(directory, "large-pack");
                Directory.CreateDirectory(largePack);
                await window.LoadFolder(largePack);
                var rows = await Task.Run(() => Enumerable.Range(1, 600000).Select(i => new GraphicRow {
                    FullPath = Path.Combine(largePack, $"face_{i}.png"), RelativePath = $"face_{i}.png", ResourceId = i.ToString()
                }).ToList());
                var clock = Stopwatch.StartNew();
                var last = clock.Elapsed;
                var maximumGap = TimeSpan.Zero;
                var ticks = 0;
                var heartbeat = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(25) };
                heartbeat.Tick += (_, _) => {
                    var now = clock.Elapsed;
                    if (now - last > maximumGap) maximumGap = now - last;
                    last = now; ticks++;
                };
                heartbeat.Start();
                try
                {
                    await window.DisplayRowsAsync(rows);
                    Require(Rows().Count == 250, "The grid materialized the entire pack");
                    Control<Button>("NextPageButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(Rows()[0].ResourceId == "251", "Second page is wrong");
                    // Search must include rows outside the page and discard obsolete searches.
                    Control<TextBox>("SearchBox").Text = "123";
                    Control<TextBox>("SearchBox").Text = "face_600000.png";
                    await window.WaitForSummaryAsync();
                    Require(Rows().Count == 1 && Rows()[0].ResourceId == "600000", "Full-pack search is stale or page-local");
                    Rows()[0].ResourceId = "1";
                    await window.WaitForSummaryAsync();
                    Require(!Control<Button>("GenerateButton").IsEnabled && rows[0].Problem == "Destino duplicado", "Off-page duplicate was missed");
                    Rows()[0].Included = false;
                    await window.WaitForSummaryAsync();
                    Require(Control<Button>("GenerateButton").IsEnabled && rows[0].IsValid, "Excluding the off-page duplicate did not clear it");
                    Rows()[0].ResourceId = "600000";
                    Rows()[0].Included = true;
                    Control<TextBox>("SearchBox").Text = "";
                    await window.WaitForSummaryAsync();
                    Control<RadioButton>("CategoryLogos").IsChecked = true;
                    Control<Button>("ApplyAllButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => Control<Grid>("MainSurface").IsEnabled);
                    await window.WaitForSummaryAsync();
                    Require(Rows().All(r => r.Preset.Key == "club-normal"), "Bulk preset did not update the displayed page");
                    Control<Button>("GenerateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => Control<Grid>("MainSurface").IsEnabled);
                    await window.WaitForSummaryAsync();
                    var exported = await Task.Run(() => StreamingConfig.ReadExisting(Path.Combine(largePack, "config.xml")));
                    var count = exported.Mappings.Count;
                    Require(exported.Error is null && exported.Mappings.Values.All(m => m.Preset.Key == "club-normal"), "Bulk rule was not applied across the full pack");
                    Require(count == 600000, $"Only {count} rows were exported");
                    Require(ticks > 10 && maximumGap < TimeSpan.FromSeconds(2), $"Dispatcher stalled for {maximumGap.TotalSeconds:F2}s ({ticks} ticks)");
                    File.WriteAllText(Path.Combine(directory, "large-pack-performance.json"), JsonSerializer.Serialize(new {
                        rows = count, elapsedSeconds = clock.Elapsed.TotalSeconds, dispatcherTicks = ticks,
                        maximumDispatcherGapMs = maximumGap.TotalMilliseconds, visibleRows = Rows().Count
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
                finally { heartbeat.Stop(); }
            });
            await Test("native layouts render empty, loaded and filtered states at compact and high-DPI sizes", async () => {
                await CheckPresentationLayout(Path.Combine(directory, "presentation-pack"), directory);
            });
        }
        finally { window.Close(); }
        File.WriteAllText(Path.Combine(directory, "ui-test-results.json"), JsonSerializer.Serialize(new {passed = failures == 0, tests}, new JsonSerializerOptions {WriteIndented = true}));
        return failures == 0 ? 0 : 1;
    }

    private static async Task CheckPresentationLayout(string folder, string output)
    {
        var ui = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        T Part<T>(string name) where T : FrameworkElement => (T)ui.FindName(name);
        async Task Capture(string name, double width, double height, double scale = 1)
        {
            ui.Width = width; ui.Height = height;
            await Task.Delay(60); ui.UpdateLayout();
            var generate = Part<Button>("GenerateButton");
            var point = generate.TranslatePoint(new Point(), ui);
            if (point.X < 0 || point.Y < 0 || point.X + generate.ActualWidth > ui.ActualWidth + 1 || point.Y + generate.ActualHeight > ui.ActualHeight + 1)
                throw new Exception($"Generate action clipped at {width}x{height}");
            if (Part<DataGrid>("RowsGrid").ActualHeight < 110) throw new Exception($"Table collapsed at {width}x{height}");
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ui.ActualWidth * scale), (int)Math.Ceiling(ui.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(ui);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, name + ".png")); encoder.Save(stream);
        }
        try
        {
            ui.Show();
            await Capture("ui-empty", 1220, 860);
            await ui.LoadFolder(folder);
            await Capture("ui-wide", 1220, 860);
            await Capture("ui-compact", 800, 680);
            if (Part<Expander>("CompactPreviewExpander").Visibility != Visibility.Visible) throw new Exception("Compact preview is unreachable");
            Part<Expander>("CompactPreviewExpander").IsExpanded = true;
            await Capture("ui-compact-preview", 800, 680);
            Part<Border>("PreviewPanel").BringIntoView(); await Task.Delay(30);
            await Capture("ui-compact-preview-scrolled", 800, 680);
            Part<Expander>("CompactPreviewExpander").IsExpanded = false;
            Part<ScrollViewer>("MainViewport").ScrollToTop();
            await Capture("ui-minimum", 720, 540);
            Part<RadioButton>("CategoryLogos").IsChecked = true;
            Part<Expander>("GenerationOptionsExpander").IsExpanded = true;
            Part<CheckBox>("LegacyVariantsCheck").IsChecked = true;
            await Capture("ui-compact-options", 720, 540);
            Part<CheckBox>("LegacyVariantsCheck").IsChecked = false;
            Part<Expander>("GenerationOptionsExpander").IsExpanded = false;
            Part<RadioButton>("CategoryFaces").IsChecked = true;
            await Capture("ui-scale-125", 1024, 720, 1.25);
            await Capture("ui-scale-150", 960, 720, 1.5);
            await Capture("ui-scale-200", 800, 600, 2);
            await Capture("ui-restored-wide", 1220, 860);
            if (Part<Border>("PreviewPanel").Parent != Part<Grid>("Workspace")) throw new Exception("Preview lost after restoring wide layout");
            Part<TextBox>("SearchBox").Text = "no-such-file"; await ui.WaitForSummaryAsync();
            await Capture("ui-no-results", 1220, 860);
            var empty = Path.Combine(output, "empty-pack"); Directory.CreateDirectory(empty);
            await ui.LoadFolder(empty);
            if (Part<TextBlock>("EmptyStateTitle").Text != "No encontramos imágenes compatibles") throw new Exception("Empty folder uses first-run copy");
            await Capture("ui-no-images", 800, 680);
        }
        finally { ui.Close(); }
    }
}
