using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FmGraphicsStudio;

public partial class MainWindow : Window
{
    private enum FilterMode { All, ReadyOnly, IssuesOnly, ExcludedOnly }

    private List<GraphicRow> _rows = [];
    private readonly RangeObservableCollection<GraphicRow> _pageRows = [];
    private const int PageSize = 250;
    private List<int> _matches = [];
    private int _page;
    private CancellationTokenSource? _summary;
    private Task _summaryTask = Task.CompletedTask;
    private bool _updating;
    private bool _summaryDirty;
    private bool _summaryValid;
    private int _invalid;
    private int _excluded;
    private string? _root;
    private ConfigStamp _existingStamp = ConfigStamp.Missing;
    private ValidationIndex _validation = new();
    private CancellationTokenSource? _operation;
    private bool _closed;
    private string? _previewPath;
    private ImageDetails? _previewDetails;
    private CancellationTokenSource? _previewRequest;
    private string? _configError;
    private bool _busy;
    private bool _refreshing;
    private bool _initialized;
    private bool _saving;
    private CancellationTokenSource? _scan;
    private Preset _currentPreset = Presets.All[0];
    private FilterMode _filterMode = FilterMode.All;
    private string _category = "face";

    public Preset CurrentPreset => _currentPreset;

    private IntPtr _bigIconHandle;
    private IntPtr _smallIconHandle;

    private const int WmSetIcon = 0x0080;
    private const int IconSmall = 0;
    private const int IconBig = 1;
    private const uint ImageIcon = 1;
    private const uint LrDefaultColor = 0x0000;
    private const int SmCxIcon = 11;
    private const int SmCyIcon = 12;
    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;
    private const int IdiApplication = 32512;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, IntPtr lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private void ApplyWindowIcon()
    {
        try
        {
            Icon = BitmapFrame.Create(
                new Uri("pack://application:,,,/Assets/fmhub.ico"),
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
        }
        catch
        {
            var fallback = Path.Combine(AppContext.BaseDirectory, "fmhub.ico");
            if (File.Exists(fallback))
            {
                Icon = BitmapFrame.Create(
                    new Uri(fallback),
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
            }
        }

        SourceInitialized += (_, _) =>
        {
            if (!OperatingSystem.IsWindows()) return;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            ReleaseNativeIcons();
            var hModule = GetModuleHandle(null);
            _bigIconHandle = LoadImage(hModule, new IntPtr(IdiApplication), ImageIcon, GetSystemMetrics(SmCxIcon), GetSystemMetrics(SmCyIcon), LrDefaultColor);
            _smallIconHandle = LoadImage(hModule, new IntPtr(IdiApplication), ImageIcon, GetSystemMetrics(SmCxSmIcon), GetSystemMetrics(SmCySmIcon), LrDefaultColor);

            if ((_bigIconHandle == IntPtr.Zero || _smallIconHandle == IntPtr.Zero) && Environment.ProcessPath is { Length: > 0 } exePath)
            {
                var large = new IntPtr[1];
                var small = new IntPtr[1];
                if (ExtractIconEx(exePath, 0, large, small, 1) > 0)
                {
                    if (_bigIconHandle == IntPtr.Zero) _bigIconHandle = large[0];
                    else if (large[0] != IntPtr.Zero) DestroyIcon(large[0]);

                    if (_smallIconHandle == IntPtr.Zero) _smallIconHandle = small[0];
                    else if (small[0] != IntPtr.Zero) DestroyIcon(small[0]);
                }
            }

            if (_bigIconHandle != IntPtr.Zero) SendMessage(hwnd, WmSetIcon, new IntPtr(IconBig), _bigIconHandle);
            if (_smallIconHandle != IntPtr.Zero) SendMessage(hwnd, WmSetIcon, new IntPtr(IconSmall), _smallIconHandle);
        };
    }

    private void ReleaseNativeIcons()
    {
        if (_bigIconHandle != IntPtr.Zero) { DestroyIcon(_bigIconHandle); _bigIconHandle = IntPtr.Zero; }
        if (_smallIconHandle != IntPtr.Zero) { DestroyIcon(_smallIconHandle); _smallIconHandle = IntPtr.Zero; }
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = "FMHub";
        ApplyWindowIcon();
        _initialized = true;
        RowsGrid.ItemsSource = _pageRows;
        Closed += (_, _) => { _closed = true; _scan?.Cancel(); _summary?.Cancel(); _operation?.Cancel(); _previewRequest?.Cancel(); ReleaseNativeIcons(); };

        UpdatePresetSelection(showStatus: false);
        UpdateFilterBadgeVisuals();
        CheckFm26PathAvailability();
        UpdateShellMenuButtonVisual();
        UpdatePresentation();
        Loaded += (_, _) => UpdateResponsiveLayout();
    }

    private void UpdateShellMenuButtonVisual()
    {
        if (ShellMenuBtn is not null)
        {
            var isReg = ShellIntegration.IsRegistered();
            ShellMenuBtn.ToolTip = isReg
                ? "Menú contextual de Windows ACTIVO (Clic para desinstalar)"
                : "Activar 'Configurar con FM Hub' en el menú de clic derecho de las carpetas de Windows";
            ShellMenuBtn.Opacity = isReg ? 1.0 : 0.75;
        }
    }

    private void CheckFm26PathAvailability()
    {
        var fm26Path = GetFm26GraphicsPath();
        if (Fm26ShortcutBtn is not null)
        {
            Fm26ShortcutBtn.ToolTip = Directory.Exists(fm26Path)
                ? $"Abrir directamente: {fm26Path}"
                : "Abre la carpeta de Football Manager 26 (la creará si aún no existe).";
        }
    }

    private static string GetFm26GraphicsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Sports Interactive", "Football Manager 26", "graphics");

    private static string GetFm26CachePath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sports Interactive", "Football Manager 26", "Caches");

    private static bool IsFm26Running()
    {
        try
        {
            var names = new[] { "fm", "fm26", "footballmanager" };
            return Process.GetProcesses().Any(p =>
            {
                using (p)
                try { return names.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase); }
                catch { return false; }
            });
        }
        catch { return false; }
    }

    private void Status(string text, bool error = false)
    {
        if (StatusLabel is null) return;
        StatusLabel.Text = text;
        StatusLabel.ToolTip = text;
        StatusLabel.Foreground = ThemeBrush(error ? "WarningBrush" : "Muted");
        StatusLabel.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.ContextMenu is null) return;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Elegí la carpeta del pack", Multiselect = false };
        if (_root is not null) picker.InitialDirectory = _root;
        if (picker.ShowDialog(this) == true) await LoadFolder(picker.FolderName);
    }

    private async void Fm26Graphics_Click(object sender, RoutedEventArgs e)
    {
        var fmPath = GetFm26GraphicsPath();
        try
        {
            if (!Directory.Exists(fmPath)) Directory.CreateDirectory(fmPath);
            await LoadFolder(fmPath);
        }
        catch (Exception ex)
        {
            Status("No se pudo abrir la carpeta de FM26: " + ex.Message, error: true);
        }
    }

    private void CleanFm26Cache_Click(object sender, RoutedEventArgs e)
    {
        if (IsFm26Running())
        {
            MessageBox.Show(this, "Cerrá Football Manager antes de limpiar su caché.", "FM26 abierto", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var cachePath = GetFm26CachePath();
        try
        {
            if (Directory.Exists(cachePath))
            {
                if (MessageBox.Show(this, $"Se eliminarán archivos temporales de esta carpeta:\n{cachePath}\n\n¿Continuar?", "Limpiar caché de FM26", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                var result = CacheCleaner.Clean(cachePath);
                var message = $"Caché: {result.Deleted} archivos eliminados; {result.Skipped} elementos omitidos o inaccesibles.";
                Status(message, result.Skipped > 0);
                MessageBox.Show(this, message, "Caché de FM26", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                Status("No se encontró caché de FM26 pendiente en el sistema.", error: false);
                MessageBox.Show(this, $"No hay una carpeta de caché pendiente en:\n{cachePath}\n\nFM26 aún no ha creado caché o ya fue limpiada.", "Caché no encontrada", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            Status($"Error al limpiar caché de FM26: {ex.Message}", error: true);
            MessageBox.Show(this, $"No se pudo limpiar la caché de FM26:\n{ex.Message}\n\nSi el juego está abierto, cerralo e intentá nuevamente.", "Error al limpiar caché", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShellMenu_Click(object sender, RoutedEventArgs e)
    {
        var isReg = ShellIntegration.IsRegistered();
        if (!isReg)
        {
            var res = MessageBox.Show(this,
                "¿Deseás agregar 'Configurar con FM Hub' al menú del clic derecho de las carpetas en Windows?\n\nEsto te permitirá abrir cualquier carpeta de gráficos haciendo clic derecho directamente en el Explorador de archivos.",
                "Integración con Windows", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                if (ShellIntegration.Register())
                {
                    Status("✓ Menú contextual de Windows registrado con éxito.");
                    UpdateShellMenuButtonVisual();
                    MessageBox.Show(this, "Se agregó 'Configurar con FM Hub' al clic derecho de las carpetas de Windows.", "Integración exitosa", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else Status("No se pudo registrar en el menú contextual.", error: true);
            }
        }
        else
        {
            var res = MessageBox.Show(this,
                "El menú contextual ya está activo en Windows.\n\n¿Deseás remover la opción 'Configurar con FM Hub' del clic derecho?",
                "Remover Menú Contextual", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                if (ShellIntegration.Unregister())
                {
                    Status("✓ Menú contextual removido de Windows.");
                    UpdateShellMenuButtonVisual();
                    MessageBox.Show(this, "Se removió la integración del clic derecho.", "Menú removido", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else Status("No se pudo remover del menú contextual.", error: true);
            }
        }
    }

    public async Task LoadFolder(string path)
    {
        if (_saving || (_busy && _scan is null)) return;
        path = Path.GetFullPath(path);
        _scan?.Cancel();
        _summary?.Cancel();
        var scan = new CancellationTokenSource();
        _scan = scan;
        var oldRows = string.Equals(_root, path, StringComparison.OrdinalIgnoreCase) ? _rows : null;
        if (oldRows is null) _savedMerge = true;
        _root = null;
        _previewPath = null;
        _previewDetails = null;
        _previewRequest?.Cancel();
        AsyncImageCache.Clear();
        if (FolderPathBox is not null) FolderPathBox.Text = path;

        var preset = _currentPreset;
        var recursive = RecursiveCheck.IsChecked == true;

        _busy = true;
        RowsGrid.IsReadOnly = true;
        RecursiveCheck.IsEnabled = false;
        GenerateButton.IsEnabled = false;
        CancelOperationButton.Visibility = Visibility.Visible;
        Status("Leyendo config y preparando tandas de 100.000 imágenes…");
        UpdatePresentation();

        try
        {
            var retainedRows = oldRows is null ? null : await SnapshotRows(oldRows, scan.Token);
            var completeRowsPublished = false;
            IProgress<List<GraphicRow>> firstBatch = new Progress<List<GraphicRow>>(preview =>
            {
                if (_closed || completeRowsPublished || !ReferenceEquals(_scan, scan) || scan.IsCancellationRequested) return;
                _rows = preview;
                _matches = Enumerable.Range(0, preview.Count).ToList();
                _page = 0;
                EmptyState.Visibility = Visibility.Collapsed;
                BadgeTotal.Text = "Primera tanda";
                BadgeReady.Text = "Validando pack…";
                BadgeIssuesBtn.Visibility = Visibility.Collapsed;
                BadgeExcludedBtn.Visibility = Visibility.Collapsed;
                ShowPage();
                PageLabel.Text = "Primeras imágenes · carga por tandas en curso…";
            });
            var progress = new Progress<PackProgress>(value =>
            {
                if (ReferenceEquals(_scan, scan) && !scan.IsCancellationRequested) ShowProgress(value);
            });
            var loaded = await Task.Run(() =>
            {
                var retained = retainedRows?.ToDictionary(r => r.FullPath, StringComparer.OrdinalIgnoreCase);
                var config = StreamingConfig.ReadExisting(Path.Combine(path, "config.xml"), scan.Token);
                void Prepare(GraphicRow row)
                {
                    if (retained is not null && retained.TryGetValue(row.FullPath, out var edited))
                    {
                        row.ResourceId = edited.ResourceId;
                        row.Preset = edited.Preset;
                        row.Included = edited.Included;
                        row.OriginalTarget = edited.OriginalTarget;
                    }
                    else if (config.Mappings.TryGetValue(row.Source, out var previous))
                    {
                        row.ResourceId = previous.ResourceId;
                        row.Preset = previous.Preset;
                        row.OriginalTarget = previous.Preset.Target(previous.ResourceId);
                    }
                }
                var sentPreview = false;
                var result = MappingEngine.Scan(path, recursive, preset, scan.Token, prepareRow: Prepare, batchProgress: progress,
                    batchCompleted: batch =>
                    {
                        if (sentPreview) return;
                        sentPreview = true;
                        firstBatch.Report(batch.Take(PageSize).Select(row => { var copy = row.Snapshot(); copy.Problem = row.Problem; return copy; }).ToList());
                    });
                return (result, config.Stamp, config.Error, mappingCount: config.Mappings.Count);
            }, scan.Token);
            if (scan.IsCancellationRequested || !ReferenceEquals(_scan, scan)) return;
            completeRowsPublished = true;
            _root = path;
            _existingStamp = loaded.Stamp;
            _configError = loaded.Error;
            var result = loaded.result;
            Status("Preparando la tabla del pack…");
            await DisplayRowsAsync(result.Rows, result.Validation);
            if (scan.IsCancellationRequested || !ReferenceEquals(_scan, scan)) return;

            var msg = result.Warnings.Count > 0
                ? $"{result.Warnings.Count:N0} avisos: " + string.Join(" · ", result.Warnings.Take(5))
                : $"{_rows.Count:N0} imágenes cargadas.";
            if (loaded.mappingCount > 0)
                msg += $" (Se recuperaron {loaded.mappingCount:N0} IDs de config.xml previo).";

            Status(msg, result.Warnings.Count > 0);
            if (_configError is not null) Status(_configError, true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!scan.IsCancellationRequested)
            {
                Status(ex.Message, true);
                _rows = [];
                _validation = new();
                _matches = [];
                ShowPage();
                MessageBox.Show(this, ex.Message, "No se pudo abrir la carpeta", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_scan, scan))
            {
                _busy = false;
                RowsGrid.IsReadOnly = false;
                RecursiveCheck.IsEnabled = true;
                CancelOperationButton.Visibility = Visibility.Collapsed;
                if (_root is null || _summaryDirty) RefreshSummary();
                else UpdateGenerateAvailability();
            }
            scan.Dispose();
            if (ReferenceEquals(_scan, scan)) _scan = null;
        }
    }

    // Keep dispatcher work bounded even when a pack contains hundreds of thousands of rows.
    private static async Task<List<GraphicRow>> SnapshotRows(List<GraphicRow> rows, CancellationToken token)
    {
        var copy = new List<GraphicRow>(rows.Count);
        for (var start = 0; start < rows.Count; start += 1000)
        {
            token.ThrowIfCancellationRequested();
            var end = Math.Min(start + 1000, rows.Count);
            for (var i = start; i < end; i++) copy.Add(rows[i].Snapshot());
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        token.ThrowIfCancellationRequested();
        return copy;
    }

    private async Task<List<MappingRecord>> SnapshotMappings(CancellationToken token)
    {
        var copy = new List<MappingRecord>(_rows.Count);
        for (var start = 0; start < _rows.Count; start += 1000)
        {
            token.ThrowIfCancellationRequested();
            var end = Math.Min(start + 1000, _rows.Count);
            for (var i = start; i < end; i++) copy.Add(MappingRecord.FromRow(_rows[i]));
            if (end % MappingEngine.BatchSize == 0 || end == _rows.Count) ShowProgress(new("Preparando", end, _rows.Count));
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        token.ThrowIfCancellationRequested();
        return copy;
    }

    private void ShowProgress(PackProgress value)
    {
        var total = value.Total is int count ? $" de {count:N0}" : "";
        Status($"{value.Phase} · tanda {value.Batch:N0} · {value.Processed:N0}{total} imágenes");
    }

    private CancellationTokenSource BeginOperation()
    {
        _operation?.Cancel();
        var operation = new CancellationTokenSource();
        _operation = operation;
        CancelOperationButton.Visibility = Visibility.Visible;
        UpdatePresentation();
        return operation;
    }

    private void EndOperation(CancellationTokenSource operation)
    {
        if (!ReferenceEquals(_operation, operation)) return;
        _operation = null;
        CancelOperationButton.Visibility = Visibility.Collapsed;
    }

    private void CancelOperation_Click(object sender, RoutedEventArgs e)
    {
        _scan?.Cancel();
        _operation?.Cancel();
        Status("Cancelando…");
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is GraphicRow row && (e.PropertyName is nameof(GraphicRow.ResourceId) or nameof(GraphicRow.Included) or nameof(GraphicRow.Preset)))
        {
            _validation.Update(row);
            if (!_refreshing) RefreshSummary();
        }
    }

    internal Task WaitForSummaryAsync() => _summaryTask;

    internal async Task DisplayRowsAsync(List<GraphicRow> rows, ValidationIndex? validation = null)
    {
        if (validation is null)
        {
            validation = await Task.Run(() =>
            {
                var index = new ValidationIndex();
                foreach (var batch in rows.Chunk(MappingEngine.BatchSize)) index.AddRange(batch);
                return index;
            });
        }
        _rows = rows;
        _validation = validation;
        _page = 0;
        _summaryTask = RefreshSummaryAsync(debounce: false);
        await _summaryTask;
    }

    private readonly record struct SearchEntry(string FileName, string Id, string Target, bool Included, bool Valid);

    private void RefreshSummary()
    {
        if (!_initialized || _refreshing || _saving || GenerateButton is null) return;
        if (_busy) { _summaryDirty = true; return; }
        _summaryDirty = false;
        _summaryTask = RefreshSummaryAsync();
    }

    private async Task RefreshSummaryAsync(bool debounce = true)
    {
        _summary?.Cancel();
        using var summary = new CancellationTokenSource();
        _summary = summary;
        var token = summary.Token;
        var rows = _rows;
        var mode = _filterMode;
        var text = SearchBox.Text.Trim();
        _updating = true;
        _summaryValid = false;
        var published = false;
        GenerateButton.IsEnabled = false;
        UpdatePresentation();
        try
        {
            if (debounce) await Task.Delay(200, token);
            SearchEntry[]? entries = null;
            if (text.Length > 0 || mode != FilterMode.All)
            {
                entries = new SearchEntry[rows.Count];
                for (var start = 0; start < rows.Count; start += 1000)
                {
                    token.ThrowIfCancellationRequested();
                    for (var i = start; i < Math.Min(start + 1000, rows.Count); i++)
                    {
                        var row = rows[i];
                        entries[i] = new(text.Length > 0 ? row.FileName : "", text.Length > 0 ? row.ResourceId : "",
                            text.Length > 0 ? row.Target : "", row.Included, row.IsValid);
                    }
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
            }
            var matches = await Task.Run(() =>
            {
                if (entries is null) return Enumerable.Range(0, rows.Count).ToList();
                var found = new List<int>();
                for (var i = 0; i < entries.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = entries[i];
                    if (mode == FilterMode.IssuesOnly && (!entry.Included || entry.Valid)) continue;
                    if (mode == FilterMode.ReadyOnly && (!entry.Included || !entry.Valid)) continue;
                    if (mode == FilterMode.ExcludedOnly && entry.Included) continue;
                    if (text.Length == 0 || entry.FileName.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || entry.Id.Contains(text, StringComparison.OrdinalIgnoreCase) || entry.Target.Contains(text, StringComparison.OrdinalIgnoreCase)) found.Add(i);
                }
                return found;
            }, token);
            token.ThrowIfCancellationRequested();
            _matches = matches;
            _invalid = _validation.InvalidCount;
            _excluded = _validation.ExcludedCount;
            BadgeTotal.Text = $"{rows.Count:N0} imágenes";
            BadgeReady.Text = $"{rows.Count - _excluded - _invalid:N0} listas";
            BadgeIssues.Text = $"{_invalid:N0} problemas";
            BadgeIssuesBtn.Visibility = _invalid > 0 ? Visibility.Visible : Visibility.Collapsed;
            BadgeExcluded.Text = $"{_excluded:N0} excluidas";
            BadgeExcludedBtn.Visibility = _excluded > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowPage();
            _summaryValid = true;
            published = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status("No se pudo actualizar el pack: " + ex.Message, true); }
        finally
        {
            if (ReferenceEquals(_summary, summary))
            {
                _summary = null;
                _updating = false;
                // Failed/cancelled results must never enable a save based on stale counters.
                if (published && !token.IsCancellationRequested) UpdateGenerateAvailability();
            }
        }
    }

    private void UpdateGenerateAvailability()
    {
        GenerateButton.IsEnabled = _summaryValid && !_busy && !_saving && !_updating && _root is not null
            && _rows.Count > _excluded && _invalid == 0 && !(MergeCheck.IsChecked == true && _configError is not null);
        UpdatePresentation();
    }

    private void ShowPage()
    {
        if (CollectionViewSource.GetDefaultView(_pageRows) is IEditableCollectionView editable && (editable.IsEditingItem || editable.IsAddingNew)) return;
        var selected = RowsGrid.SelectedItem as GraphicRow;
        _page = Math.Clamp(_page, 0, Math.Max(0, (_matches.Count - 1) / PageSize));
        var pageRows = _matches.Skip(_page * PageSize).Take(PageSize).Select(i => _rows[i]).ToList();
        if (!_pageRows.SequenceEqual(pageRows))
        {
            foreach (var row in _pageRows) row.PropertyChanged -= RowChanged;
            _pageRows.ReplaceAll(pageRows);
            foreach (var row in _pageRows) row.PropertyChanged += RowChanged;
            RowsGrid.SelectedItem = selected is not null && _pageRows.Contains(selected) ? selected : _pageRows.FirstOrDefault();
        }
        PageLabel.Text = $"Página {_page + 1:N0} de {Math.Max(1, (_matches.Count + PageSize - 1) / PageSize):N0} · {_matches.Count:N0} resultados";
        PreviousPageButton.IsEnabled = _page > 0;
        NextPageButton.IsEnabled = (_page + 1) * PageSize < _matches.Count;
        UpdateImage();
    }

    private void Page_Click(object sender, RoutedEventArgs e)
    {
        RowsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        RowsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_updating || _busy) return;
        _page += ReferenceEquals(sender, NextPageButton) ? 1 : -1;
        ShowPage();
    }

    private void FilterBadge_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        _filterMode = tag switch
        {
            "Ready" => FilterMode.ReadyOnly,
            "Issues" => FilterMode.IssuesOnly,
            "Excluded" => FilterMode.ExcludedOnly,
            _ => FilterMode.All
        };
        UpdateFilterBadgeVisuals();
        _page = 0;
        RefreshSummary();
    }

    private void UpdateFilterBadgeVisuals()
    {
        var activeBrush = ThemeBrush("AccentBrush");
        var normalBrush = ThemeBrush("BorderBrush");
        var activeBg = ThemeBrush("SelectionBrush");
        var normalBg = ThemeBrush("FilterBrush");

        if (BadgeTotalBtn is not null)
        {
            BadgeTotalBtn.BorderBrush = _filterMode == FilterMode.All ? activeBrush : normalBrush;
            BadgeTotalBtn.Background = _filterMode == FilterMode.All ? activeBg : normalBg;
        }
        if (BadgeReadyBtn is not null)
        {
            BadgeReadyBtn.BorderBrush = _filterMode == FilterMode.ReadyOnly ? activeBrush : normalBrush;
            BadgeReadyBtn.Background = _filterMode == FilterMode.ReadyOnly ? activeBg : normalBg;
        }
        if (BadgeIssuesBtn is not null)
        {
            BadgeIssuesBtn.BorderBrush = _filterMode == FilterMode.IssuesOnly ? ThemeBrush("WarningBrush") : ThemeBrush("WarningBorderBrush");
            BadgeIssuesBtn.Background = _filterMode == FilterMode.IssuesOnly ? activeBg : normalBg;
        }
        if (BadgeExcludedBtn is not null)
        {
            BadgeExcludedBtn.BorderBrush = _filterMode == FilterMode.ExcludedOnly ? activeBrush : normalBrush;
            BadgeExcludedBtn.Background = _filterMode == FilterMode.ExcludedOnly ? activeBg : normalBg;
        }
        foreach (var (button, mode) in new[] { (BadgeTotalBtn, FilterMode.All), (BadgeReadyBtn, FilterMode.ReadyOnly),
                     (BadgeIssuesBtn, FilterMode.IssuesOnly), (BadgeExcludedBtn, FilterMode.ExcludedOnly) })
            if (button is not null) AutomationProperties.SetItemStatus(button, _filterMode == mode ? "Filtro activo" : "");
    }

    private void Category_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized || sender is not RadioButton radio || radio.Tag is not string category) return;
        _category = category;
        UpdatePresetSelection();
    }

    private void PresetSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized) UpdatePresetSelection();
    }

    private void LegacyVariants_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (LegacyVariantsCheck.IsChecked != true) LogoVariantBox.SelectedIndex = 0;
        UpdatePresetSelection();
    }

    private void UpdatePresetSelection(bool showStatus = true)
    {
        string Tag(ComboBox box, string fallback) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;
        FaceRuleHint.Visibility = _category == "face" ? Visibility.Visible : Visibility.Collapsed;
        LogoSelectors.Visibility = _category == "logo" ? Visibility.Visible : Visibility.Collapsed;
        KitVariantBox.Visibility = _category == "kit" ? Visibility.Visible : Visibility.Collapsed;
        LogoVariantBox.Visibility = LegacyVariantsCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var key = _category switch {
            "logo" => Tag(LogoEntityBox,"club") + "-" + (LegacyVariantsCheck.IsChecked == true ? Tag(LogoVariantBox,"normal") : "normal"),
            "kit" => "kit-" + Tag(KitVariantBox,"home"),
            _ => "face"
        };
        _currentPreset = Presets.ByKey(key);
        InvalidatePresetMismatchCache();
        ApplyAllButton.ToolTip = "Aplicar " + _currentPreset.Name + " a todas las imágenes del pack";
        UpdatePresentation();
        if (showStatus && _rows.Count > 0 && !_busy && !_refreshing)
            Status("Regla elegida. Usá Aplicar al pack o el clic derecho sobre las filas seleccionadas.");
    }

    private async void ApplyAll_Click(object sender, RoutedEventArgs e) => await ApplyAllCore(showStatus: true);

    private async Task ApplyAllCore(bool showStatus)
    {
        if (_rows.Count == 0)
        {
            Status("Cargá una carpeta de imágenes primero.", error: true);
            return;
        }

        if (_busy || _saving) return;
        var preset = _currentPreset;
        _summary?.Cancel();
        using var operation = BeginOperation();
        _busy = true;
        MainSurface.IsEnabled = false;
        UpdatePresentation();
        try
        {
            var copy = await SnapshotRows(_rows, operation.Token);
            var validation = await Task.Run(() =>
            {
                var index = new ValidationIndex();
                var count = 0;
                foreach (var batch in copy.Chunk(MappingEngine.BatchSize))
                {
                    operation.Token.ThrowIfCancellationRequested();
                    foreach (var row in batch) row.Preset = preset;
                    index.AddRange(batch, operation.Token);
                    count += batch.Length;
                }
                return index;
            }, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            await DisplayRowsAsync(copy, validation);
            InvalidatePresetMismatchCache();
        }
        catch (OperationCanceledException) { Status("Aplicación de regla cancelada. Se conservó el pack anterior."); return; }
        finally
        {
            _busy = false;
            MainSurface.IsEnabled = true;
            EndOperation(operation);
            RefreshSummary();
        }

        if (showStatus)
            Status($"✓ Regla '{_currentPreset.Name}' aplicada a todo el pack ({_rows.Count:N0} imágenes).");
    }

    private void ApplySelected_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _saving) return;
        var selected = RowsGrid.SelectedItems.Cast<GraphicRow>().ToList();
        if (selected.Count == 0)
        {
            Status("Seleccioná una o varias filas de la tabla para aplicar la regla.", error: true);
            return;
        }

        EditRows(() => { foreach (var row in selected) row.Preset = _currentPreset; });
        InvalidatePresetMismatchCache();
        Status($"✓ Regla '{_currentPreset.Name}' aplicada a {selected.Count:N0} imágenes seleccionadas.");
    }

    private async void Recursive_Changed(object sender, RoutedEventArgs e)
    {
        if (_root is not null && !_busy) await LoadFolder(_root);
    }

    private void Merge_Changed(object sender, RoutedEventArgs e)
    {
        if (_rows is not null) RefreshSummary();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        _page = 0;
        RefreshSummary();
    }

    private void Rows_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            RowsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            RefreshSummary();
        }));
    }

    private void Rows_PreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e)
    {
        // Template columns create their editor after BeginEdit. Move keyboard
        // input into that editor so Ctrl+A selects the ID, rather than all rows.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            static TextBox? FindEditor(DependencyObject node)
            {
                if (node is TextBox editor) return editor;
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                    if (FindEditor(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
                return null;
            }
            if (RowsGrid.IsKeyboardFocusWithin && FindEditor(e.EditingElement) is { IsVisible: true } editor)
            {
                editor.Focus();
                editor.SelectAll();
            }
        }));
    }

    private void Rows_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateImage();
        UpdatePreviewVisibility();
    }

    private void RowsGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (_busy || _saving) return;
        if (e.OriginalSource is TextBox) return;
        // Alternar inclusión/exclusión con la barra espaciadora
        if (e.Key == Key.F2 && RowsGrid.SelectedItem is GraphicRow row)
        {
            RowsGrid.CurrentCell = new DataGridCellInfo(row, RowsGrid.Columns[2]);
            RowsGrid.BeginEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && RowsGrid.SelectedItems.Count > 0)
        {
            var selected = RowsGrid.SelectedItems.Cast<GraphicRow>().ToList();
            var targetState = !selected[0].Included;
            EditRows(() => { foreach (var row in selected) row.Included = targetState; });
            e.Handled = true;
        }
        else if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            PasteIdsFromClipboard();
            e.Handled = true;
        }
    }

    private void PasteIds_Click(object sender, RoutedEventArgs e) => PasteIdsFromClipboard();

    private void PasteIdsFromClipboard()
    {
        if (!Clipboard.ContainsText())
        {
            Status("El portapapeles no contiene texto.", error: true);
            return;
        }
        var text = Clipboard.GetText();
        if (string.IsNullOrWhiteSpace(text)) return;

        var tokens = text.Split(new[] { '\r', '\n', ',', '\t', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var ids = new List<string>();
        foreach (var t in tokens)
        {
            if (!Regex.IsMatch(t, "^[0-9]+$") || !t.Any(c => c != '0'))
            {
                Status("Pegá solo IDs numéricos positivos separados por espacios, comas o saltos de línea. No se modificó ninguna fila.", error: true);
                return;
            }
            ids.Add(t);
        }
        if (ids.Count == 0)
        {
            Status("No se encontraron números válidos de ID en el portapapeles.", error: true);
            return;
        }

        var viewRows = CollectionViewSource.GetDefaultView(_pageRows).OfType<GraphicRow>();
        var selectedSet = RowsGrid.SelectedItems.OfType<GraphicRow>().ToHashSet();
        var selected = viewRows.Where(selectedSet.Contains).ToList();
        if (selected.Count == 0)
        {
            var view = CollectionViewSource.GetDefaultView(_pageRows);
            selected = view.OfType<GraphicRow>().Take(ids.Count).ToList();
        }

        var count = Math.Min(selected.Count, ids.Count);
        EditRows(() => { for (int i = 0; i < count; i++) selected[i].ResourceId = ids[i]; });
        Status($"✓ Se asignaron {count} IDs secuenciales desde el portapapeles.");
    }

    private void EditRows(Action edit)
    {
        _refreshing = true;
        try { edit(); }
        finally { _refreshing = false; RefreshSummary(); }
    }

    private async void UpdateImage()
    {
        if (SelectedImage is null || _closed) return;
        if (RowsGrid.SelectedItem is not GraphicRow row)
        {
            _previewRequest?.Cancel();
            _previewPath = null;
            _previewDetails = null;
            SelectedImage.Source = null;
            PreviewPlaceholder.Visibility = Visibility.Visible;
            SelectedName.Text = "Seleccioná una imagen de la tabla";
            SelectedTarget.Text = "Su destino aparecerá acá.";
            SelectedRuleName.Text = "Regla: -";
            SelectedDimensionsText.Text = "";
            return;
        }
        SelectedName.Text = row.FileName;
        SelectedTarget.Text = row.Target;
        SelectedRuleName.Text = $"Regla: {row.Preset.Name}";
        if (string.Equals(_previewPath, row.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            if (_previewDetails is not null) ShowImageDetails(row, _previewDetails);
            return;
        }
        _previewRequest?.Cancel();
        using var request = new CancellationTokenSource();
        _previewRequest = request;
        _previewPath = row.FullPath;
        _previewDetails = null;
        SelectedImage.Source = null;
        PreviewPlaceholder.Visibility = Visibility.Visible;
        SelectedDimensionsText.Text = "";
        try
        {
            var details = await AsyncImageCache.Load(row.FullPath, 200, request.Token);
            if (_closed || request.IsCancellationRequested || !ReferenceEquals(_previewRequest, request)) return;
            _previewDetails = details;
            SelectedImage.Source = details?.Image;
            PreviewPlaceholder.Visibility = details?.Image is null ? Visibility.Visible : Visibility.Collapsed;
            if (details is not null && RowsGrid.SelectedItem is GraphicRow selected) ShowImageDetails(selected, details);
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(_previewRequest, request)) _previewRequest = null; }
    }

    private void ShowImageDetails(GraphicRow row, ImageDetails details)
    {
        var size = details.Bytes >= 1024 * 1024 ? $"{details.Bytes / (1024f * 1024f):F1} MB" : $"{details.Bytes / 1024f:F0} KB";
        var ratio = details.Height == 0 ? 1 : (double)details.Width / details.Height;
        var unusual = row.Preset.Entity == "person" && (ratio < 0.6 || ratio > 1.4);
        SelectedDimensionsText.Text = $"{details.Width} × {details.Height} px · {size}" + (unusual ? " (⚠️ Proporción inusual)" : "");
        SelectedDimensionsText.Foreground = ThemeBrush(unusual ? "WarningBrush" : "Muted");
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_root is not null && Directory.Exists(_root))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_root}\"") { UseShellExecute = true });
        }
    }

    private void OpenXmlFile_Click(object sender, RoutedEventArgs e)
    {
        if (_root is not null)
        {
            var xmlPath = Path.Combine(_root, "config.xml");
            if (File.Exists(xmlPath))
            {
                Process.Start(new ProcessStartInfo(xmlPath) { UseShellExecute = true });
            }
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (AnalyzerActive) return;
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (AnalyzerActive) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        if (paths.Length == 1 && Directory.Exists(paths[0])) await LoadFolder(paths[0]);
        else Status("Arrastrá una sola carpeta para mantener las rutas del pack.", true);
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _busy) return;
        CancellationTokenSource? operation = null;
        try
        {
            RowsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            RowsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            _saving = true;
            _summary?.Cancel();
            MainSurface.IsEnabled = false;
            operation = BeginOperation();
            Status("Preparando vista previa del XML…");
            var copy = await SnapshotMappings(operation.Token);
            var merge = MergeCheck.IsChecked == true;
            if (merge && _configError is not null) throw new InvalidDataException(_configError);
            var root = _root;
            if (root is null) return;
            var stamp = _existingStamp;
            var text = await Task.Run(() => StreamingConfig.Preview(Path.Combine(root, "config.xml"), copy, merge, stamp, operation.Token));
            Status("Vista previa preparada. Al guardar se incluyen todos los mapeos.");
            var previewBackground = TryFindResource("TableBrush") as Brush;
            if (previewBackground is null)
            {
                var fallback = new SolidColorBrush(Color.FromRgb(16, 23, 33));
                fallback.Freeze();
                previewBackground = fallback;
            }
            var previewForeground = TryFindResource("RuleTextBrush") as Brush;
            if (previewForeground is null)
            {
                var fallback = new SolidColorBrush(Color.FromRgb(159, 223, 193));
                fallback.Freeze();
                previewForeground = fallback;
            }
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Padding = new Thickness(16),
                Background = previewBackground,
                Foreground = previewForeground,
                BorderThickness = new Thickness(0)
            };
            new Window
            {
                Title = "Vista previa · config.xml",
                Owner = this,
                Width = 900,
                Height = 620,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Background,
                Content = box
            }.ShowDialog();
        }
        catch (OperationCanceledException) { Status("Vista previa cancelada."); }
        catch (Exception ex)
        {
            Status(ex.Message, true);
            MessageBox.Show(this, ex.Message, "Vista previa", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally
        {
            if (operation is not null) { EndOperation(operation); operation.Dispose(); }
            _saving = false;
            MainSurface.IsEnabled = true;
            RefreshSummary();
        }
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _busy) return;
        CancellationTokenSource? operation = null;
        try
        {
            RowsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            RowsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            if (_root is null) return;

            _saving = true;
            _summary?.Cancel();
            MainSurface.IsEnabled = false;
            GenerateButton.IsEnabled = false;
            Status("Preparando config.xml…");
            UpdatePresentation();
            operation = BeginOperation();
            var rowsCopy = await SnapshotMappings(operation.Token);
            var merge = MergeCheck.IsChecked == true;
            var expected = _existingStamp;
            var root = _root;

            Status("Guardando config.xml en disco...");
            var progress = new Progress<PackProgress>(value =>
            {
                if (ReferenceEquals(_operation, operation) && !operation.IsCancellationRequested) ShowProgress(value);
            });
            var saved = await Task.Run(() =>
            {
                var backup = StreamingConfig.Save(root, rowsCopy, merge, expected, operation.Token, progress);
                // Once replacement succeeds, finish bookkeeping even if cancellation arrives late.
                return (backup, stamp: ConfigStamp.Capture(Path.Combine(root, "config.xml")));
            });
            var backup = saved.backup;
            _existingStamp = saved.stamp;
            _configError = null;
            for (var start = 0; start < _rows.Count; start += 1000)
            {
                for (var i = start; i < Math.Min(start + 1000, _rows.Count); i++)
                    _validation.MarkSaved(_rows[i]);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }

            _savedMerge = merge;
            var count = rowsCopy.Count(r => r.Included);
            var successMsg = $"config.xml generado exitosamente con {count:N0} mapeos.";
            if (backup is not null) successMsg += $" (Copia anterior: {Path.GetFileName(backup)})";

            if (IsFm26Running())
            {
                successMsg += "\nFM26 está en ejecución: recordá reiniciar el juego para que Unity cargue los gráficos nuevos.";
            }

            Status(successMsg);

            StatusLabel.Foreground = ThemeBrush("AccentTextBrush");
        }
        catch (OperationCanceledException) { Status("Generación cancelada. No se reemplazó config.xml."); }
        catch (Exception ex)
        {
            Status(ex.Message, true);
            MessageBox.Show(this, ex.Message, "No se pudo generar el XML", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSummary();
        }
        finally
        {
            if (operation is not null) { EndOperation(operation); operation.Dispose(); }
            _saving = false;
            MainSurface.IsEnabled = true;
            RefreshSummary();
        }
    }
}

public static class ThumbnailConverter
{
    public static BitmapSource? Load(string path, int width)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Load(stream, width);
        }
        catch { return null; }
    }

    internal static BitmapSource? Load(Stream stream, int width, int originalWidth = 0, int originalHeight = 0)
    {
        try
        {
            if (originalWidth <= 0 || originalHeight <= 0)
            {
                var position = stream.Position;
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                originalWidth = decoder.Frames[0].PixelWidth; originalHeight = decoder.Frames[0].PixelHeight;
                stream.Position = position;
            }
            // Bound the longest side and keep tiny originals at their native resolution.
            var scale = Math.Min(1.0, (double)width / Math.Max(originalWidth, originalHeight));
            var targetWidth = Math.Max(1, (int)Math.Round(originalWidth * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(originalHeight * scale));
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.None;
            if (originalHeight > originalWidth) image.DecodePixelHeight = targetHeight;
            else image.DecodePixelWidth = targetWidth;
            image.StreamSource = stream;
            image.EndInit();
            // Materialize palette/transparency pixels while the stream is open.
            // The renderer must not depend on a delayed, disposed PNG stream.
            var converted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            var stride = checked(converted.PixelWidth * 4);
            var pixels = new byte[checked(stride * converted.PixelHeight)];
            converted.CopyPixels(pixels, stride, 0);
            var materialized = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight,
                converted.DpiX, converted.DpiY, PixelFormats.Pbgra32, null, pixels, stride);
            materialized.Freeze();
            return materialized;
        }
        catch { return null; }
    }
}
