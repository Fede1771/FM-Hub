using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FmGraphicsStudio;

public partial class MainWindow
{
    private bool _savedMerge = true;
    private bool? _compactLayout;

    private Brush ThemeBrush(string key) => (Brush)FindResource(key);

    private int _mismatchCachedCount = -1;
    private string _mismatchCachedPreset = "";
    private bool _hasRuleMismatchCache;

    private bool HasRuleMismatch()
    {
        if (_rows.Count == 0 || _root is null) return false;
        if (_mismatchCachedCount == _rows.Count && _mismatchCachedPreset == _currentPreset.Key)
            return _hasRuleMismatchCache;
        _mismatchCachedCount = _rows.Count;
        _mismatchCachedPreset = _currentPreset.Key;
        _hasRuleMismatchCache = _rows.Any(r => r.Preset.Key != _currentPreset.Key);
        return _hasRuleMismatchCache;
    }

    internal void InvalidatePresetMismatchCache() => _mismatchCachedCount = -1;

    private void UpdatePresentation()
    {
        if (!_initialized) return;
        var working = _busy || _saving;
        var hasFolder = _root is not null;
        var hasRows = _rows.Count > 0;
        var hasRuleMismatch = hasFolder && hasRows && HasRuleMismatch();
        if (working) GenerateButton.IsEnabled = false;
        FolderBar.Visibility = hasFolder ? Visibility.Visible : Visibility.Collapsed;
        FilterToolbar.Visibility = hasFolder && hasRows ? Visibility.Visible : Visibility.Collapsed;
        PagerBar.Visibility = hasFolder && hasRows ? Visibility.Visible : Visibility.Collapsed;
        GenerationOptionsExpander.Visibility = hasFolder ? Visibility.Visible : Visibility.Collapsed;
        FooterBar.Visibility = hasFolder || working ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateFm26Action.Visibility = !hasFolder ? Visibility.Visible : Visibility.Collapsed;
        OpenPackFolderMenuItem.IsEnabled = hasFolder;
        OpenXmlMenuItem.IsEnabled = hasFolder;
        PreviewXmlMenuItem.IsEnabled = hasFolder;
        ApplyAllButton.IsEnabled = hasFolder && hasRows && !working && !_updating;
        ApplyAllButton.Visibility = hasRuleMismatch ? Visibility.Visible : Visibility.Collapsed;
        ApplyAllButton.ToolTip = $"Aplicar {_currentPreset.Name} a las {_rows.Count:N0} imágenes del pack, incluidas las excluidas. No guarda el XML.";
        if (!hasFolder)
        {
            RuleScopeText.Text = _currentPreset.Key == "face" ? "" : $"Se aplicará al cargar: {_currentPreset.Name}";
        }
        else if (hasRuleMismatch)
        {
            RuleScopeText.Text = $"Regla elegida: {_currentPreset.Name}. Pulsá Aplicar al pack para actualizar todas las filas.";
        }
        else
        {
            RuleScopeText.Text = hasRows ? $"Pack configurado como {_currentPreset.Name}." : "";
        }
        RuleScopeText.Visibility = string.IsNullOrEmpty(RuleScopeText.Text) ? Visibility.Collapsed : Visibility.Visible;

        var optionsChanged = _root is not null && (MergeCheck.IsChecked == true) != _savedMerge;
        var pending = _validation.PendingCount;
        SaveStateText.Foreground = ThemeBrush(working ? "TextBrush" : pending > 0 || optionsChanged ? "WarningBrush" : "AccentTextBrush");
        SaveStateIcon.Kind = working ? "arrowSync" : pending > 0 || optionsChanged ? "warning" : _root is null ? "folderOpen" : "checkmarkCircle";
        SaveStateText.Text = working ? "Operación en curso"
            : _root is null ? "Elegí una carpeta para empezar"
            : _rows.Count == 0 ? "Carpeta sin imágenes compatibles"
            : pending > 0 ? $"{pending:N0} {(pending == 1 ? "imagen" : "imágenes")} con cambios sin guardar"
            : optionsChanged ? "Opciones de generación sin guardar"
            : "Sin cambios pendientes";

        var reason = working ? "Podés cancelar la operación con el botón Cancelar o con Esc."
            : _updating ? "Actualizando la validación del pack…"
            : _root is null ? "Las imágenes originales se conservan."
            : _rows.Count == 0 ? "Elegí una carpeta con PNG, JPG, JPEG o WebP."
            : MergeCheck.IsChecked == true && _configError is not null ? "El XML anterior no se pudo leer. Revisalo o desactivá Conservar otros mapeos."
            : _invalid > 0 ? $"Corregí o excluí las {_invalid:N0} imágenes con problemas para generar."
            : _rows.Count == _excluded ? "Incluí al menos una imagen para generar."
            : "Generar guarda todas las imágenes incluidas, también las de otras páginas y filtros. (Ctrl+S)";
        GenerationHintText.Text = reason;
        GenerateButton.ToolTip = reason;
        AutomationProperties.SetHelpText(GenerateButton, reason);
        UpdateEmptyState();
        UpdatePreviewVisibility();
    }

    private void UpdateEmptyState()
    {
        EmptyState.Visibility = _matches.Count == 0 && !_busy ? Visibility.Visible : Visibility.Collapsed;
        if (_root is null)
        {
            EmptyStateTitle.Text = "Tu próximo pack empieza acá";
            EmptyStateDescription.Text = "Arrastrá una carpeta de imágenes o usá Elegir carpeta.";
            EmptyStateAction.Content = "Elegir carpeta…";
        }
        else if (_rows.Count == 0)
        {
            EmptyStateTitle.Text = "No encontramos imágenes compatibles";
            EmptyStateDescription.Text = "Elegí otra carpeta o activá Incluir subcarpetas en Opciones de generación. Se omiten iconfaces y archivos disponibles solo en la nube.";
            EmptyStateAction.Content = "Elegir otra carpeta…";
        }
        else
        {
            EmptyStateTitle.Text = "No hay coincidencias";
            EmptyStateDescription.Text = "Probá con otro nombre o ID, o quitá la búsqueda y los filtros para volver al pack completo.";
            EmptyStateAction.Content = "Mostrar todas las imágenes";
        }
    }

    private void EmptyStateAction_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null || _rows.Count == 0) Browse_Click(sender, e);
        else
        {
            _filterMode = FilterMode.All;
            SearchBox.Text = "";
            _page = 0;
            UpdateFilterBadgeVisuals();
            RefreshSummary();
            SearchBox.Focus();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (AnalyzerActive) return;
        if (e.Key == Key.Escape && (_busy || _saving))
        {
            CancelOperation_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || !MainSurface.IsEnabled || _busy) return;
        if (e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.O) { Browse_Click(sender, e); e.Handled = true; }
        else if (e.Key == Key.S && GenerateButton.IsEnabled) { Generate_Click(sender, e); e.Handled = true; }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveLayout();

    private void MainViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSurfaceHeight();
    private void GenerationOptions_Changed(object sender, RoutedEventArgs e) => UpdateSurfaceHeight();

    private void UpdateSurfaceHeight()
    {
        if (!_initialized || MainViewport.ActualHeight == 0) return;
        // Bound the star-sized DataGrid inside the outer scroll viewport. The
        // footer stays fixed while extra controls scroll on small Windows desks.
        var minimum = 480 + (_compactLayout == true && CompactPreviewExpander.IsExpanded ? 200 : 0)
            + (GenerationOptionsExpander.IsExpanded ? 160 : 0);
        MainSurface.Height = Math.Max(minimum, MainViewport.ActualHeight - MainSurface.Margin.Top - MainSurface.Margin.Bottom);
    }

    private void UpdatePreviewVisibility()
    {
        if (!_initialized) return;
        var compact = _compactLayout ?? (ActualWidth > 0 && (ActualWidth < 1080 || ActualHeight < 720));
        var hasSelection = _root is not null && _rows.Count > 0 && RowsGrid.SelectedItem is GraphicRow;
        if (!hasSelection)
        {
            PreviewGapColumn.Width = new GridLength(0);
            PreviewColumn.Width = new GridLength(0);
            CompactPreviewExpander.Visibility = Visibility.Collapsed;
            PreviewPanel.Visibility = Visibility.Collapsed;
            return;
        }
        PreviewGapColumn.Width = new GridLength(compact ? 0 : 16);
        PreviewColumn.Width = new GridLength(compact ? 0 : 242);
        PreviewHeading.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactPreviewExpander.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        PreviewPanel.Visibility = !compact || CompactPreviewExpander.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CompactPreview_Changed(object sender, RoutedEventArgs e)
    {
        UpdatePreviewVisibility();
        UpdateSurfaceHeight();
    }

    private void UpdateResponsiveLayout()
    {
        if (!_initialized || ActualWidth == 0) return;
        var compact = ActualWidth < 1080 || ActualHeight < 720;
        if (_compactLayout == compact)
        {
            UpdatePreviewVisibility();
            return;
        }
        _compactLayout = compact;
        PreviewContentGrid.ColumnDefinitions.Clear();
        Grid.SetRow(PreviewPanel, compact ? 2 : 0);
        Grid.SetColumn(PreviewPanel, compact ? 0 : 2);
        Grid.SetColumnSpan(PreviewPanel, compact ? 3 : 1);
        PreviewPanel.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        if (compact)
        {
            PreviewContentGrid.ColumnDefinitions.Add(new() { Width = new GridLength(130) });
            PreviewContentGrid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        }
        Grid.SetRow(PreviewImageArea, compact ? 0 : 1);
        Grid.SetRowSpan(PreviewImageArea, compact ? 6 : 1);
        PreviewImageArea.Height = compact ? 120 : double.NaN;
        PreviewImageArea.Margin = compact ? new Thickness(0, 0, 16, 0) : new Thickness(0, 0, 0, 18);
        var details = new FrameworkElement[] { SelectedName, SelectedDimensionsText, SelectedRuleName, TechnicalTargetExpander };
        for (var i = 0; i < details.Length; i++)
        {
            Grid.SetColumn(details[i], compact ? 1 : 0);
            Grid.SetRow(details[i], compact ? i : i + 2);
        }
        for (var i = 0; i < PreviewContentGrid.RowDefinitions.Count; i++)
            PreviewContentGrid.RowDefinitions[i].Height = !compact && i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        TechnicalTargetExpander.Margin = new Thickness(0, compact ? 8 : 24, 0, 0);
        UpdatePreviewVisibility();
        UpdateSurfaceHeight();
    }
}
