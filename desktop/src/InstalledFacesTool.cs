using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace FmGraphicsStudio;

public partial class MainWindow
{
    internal void CompareInstalledFaces_Click(object sender, RoutedEventArgs e)
    {
        var body = new StackPanel { Margin = new Thickness(20) };
        var heading = CopyText("Comparar caras instaladas");
        heading.FontSize = (double)FindResource("FontHeading");
        heading.FontWeight = FontWeights.SemiBold;
        body.Children.Add(heading);
        body.Children.Add(CopyText("Compará los nombres ID.png o face_ID.png del pack con face_ID.png en la carpeta instalada. Se leen los archivos en disco; las ediciones de IDs sin guardar no intervienen."));
        var window = ToolWindow("Comparar caras instaladas", body);

        var source = new TextBox { IsReadOnly = true, Text = _root ?? "" };
        var installed = new TextBox { IsReadOnly = true };
        source.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Text") { Source = source });
        installed.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Text") { Source = installed });
        AutomationProperties.SetName(source, "Carpeta del pack para comparar");
        AutomationProperties.SetName(installed, "Carpeta de caras instaladas");
        var chooseSource = new Button { Content = "Elegir pack…" };
        var chooseInstalled = new Button { Content = "Elegir caras instaladas…" };
        var compare = new Button { Content = "Comparar", IsEnabled = source.Text.Length > 0 };
        var cancel = new Button { Content = "Cancelar operación", IsEnabled = false };
        var summary = CopyText("Elegí las dos carpetas y pulsá Comparar.");
        var status = CopyText("");
        var search = new TextBox { IsEnabled = false };
        AutomationProperties.SetName(search, "Buscar ID o archivo en el resultado");
        var show = new ComboBox { Width = 180, IsEnabled = false };
        show.Items.Add("Solo faltantes");
        show.Items.Add("Todas las imágenes");
        show.SelectedIndex = 0;
        AutomationProperties.SetName(show, "Filtrar resultado de la comparación");
        var filters = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
        filters.Children.Add(show);
        filters.Children.Add(new TextBlock { Text = "Buscar ID o archivo", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        search.Width = 240;
        search.Margin = new Thickness(8, 0, 0, 0);
        filters.Children.Add(search);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, Height = 220,
            CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.None,
            EnableRowVirtualization = true, EnableColumnVirtualization = true,
            Background = (Brush)FindResource("TableBrush"),
            Foreground = (Brush)FindResource("TextBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush")
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "ID", Binding = new Binding(nameof(InstalledFace.Id)), Width = 125 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Archivo del pack", Binding = new Binding(nameof(InstalledFace.SourceName)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Nombre esperado", Binding = new Binding(nameof(InstalledFace.ExpectedName)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Estado", Binding = new Binding(nameof(InstalledFace.Status)), Width = 115 });
        AutomationProperties.SetName(grid, "Resultado de comparación de caras");
        var previous = new Button { Content = "Anterior", IsEnabled = false };
        var next = new Button { Content = "Siguiente", IsEnabled = false };
        var pageLabel = CopyText("Página 1 de 1 · 0 resultados");
        var paging = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
        paging.Children.Add(previous);
        paging.Children.Add(pageLabel);
        paging.Children.Add(next);

        var saveList = new Button { Content = "Guardar lista de faltantes…", IsEnabled = false };
        var scope = new ComboBox { Width = 195, IsEnabled = false };
        scope.Items.Add("Solo las faltantes");
        scope.Items.Add("Todo el pack");
        scope.SelectedIndex = 0;
        AutomationProperties.SetName(scope, "Imágenes a preparar");
        var export = new Button { Content = "Preparar pack face_ID…", IsEnabled = false };
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(saveList);
        scope.Margin = new Thickness(12, 0, 8, 0);
        actions.Children.Add(scope);
        actions.Children.Add(export);

        void AddPicker(string label, TextBox box, Button button)
        {
            body.Children.Add(CopyText(label));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            box.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(box);
            body.Children.Add(row);
        }
        AddPicker("Carpeta del pack", source, chooseSource);
        AddPicker("Carpeta de caras instaladas", installed, chooseInstalled);
        var topActions = new WrapPanel();
        topActions.Children.Add(compare);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        topActions.Children.Add(cancel);
        body.Children.Add(topActions);
        body.Children.Add(summary);
        body.Children.Add(status);
        body.Children.Add(CopyText("El pack preparado se guarda en una carpeta nueva. Los PNG se copian sin cambios; JPG y WEBP se intentan codificar como PNG sin recortar ni redimensionar."));
        body.Children.Add(actions);
        body.Children.Add(filters);
        body.Children.Add(grid);
        body.Children.Add(paging);

        InstalledFacesResult? result = null;
        CancellationTokenSource? operation = null;
        List<InstalledFace> filtered = [];
        var page = 0;
        const int pageSize = 250;

        void RefreshExport()
        {
            export.IsEnabled = operation is null && result is not null &&
                (scope.SelectedIndex == 0 ? result.MissingCount > 0 : result.Images.Count > 0);
        }
        void RefreshPage()
        {
            if (result is null) { grid.ItemsSource = null; filtered = []; page = 0; }
            else
            {
                var query = search.Text.Trim();
                filtered = result.Images.Where(image =>
                    (show.SelectedIndex == 1 || !image.Present) &&
                    (query.Length == 0 || image.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     image.SourceName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
            }
            var pages = Math.Max(1, (filtered.Count + pageSize - 1) / pageSize);
            page = Math.Clamp(page, 0, pages - 1);
            grid.ItemsSource = filtered.Skip(page * pageSize).Take(pageSize).ToList();
            pageLabel.Text = $"Página {page + 1} de {pages} · {filtered.Count:N0} resultados";
            previous.IsEnabled = page > 0;
            next.IsEnabled = page + 1 < pages;
        }
        void ResetResult()
        {
            result = null;
            summary.Text = "Elegí las dos carpetas y pulsá Comparar.";
            status.Text = "";
            search.Text = "";
            search.IsEnabled = show.IsEnabled = scope.IsEnabled = saveList.IsEnabled = false;
            compare.IsEnabled = source.Text.Length > 0 && installed.Text.Length > 0;
            RefreshPage();
            RefreshExport();
        }
        void Working(bool busy)
        {
            chooseSource.IsEnabled = chooseInstalled.IsEnabled = compare.IsEnabled = !busy;
            search.IsEnabled = show.IsEnabled = scope.IsEnabled = !busy && result is not null;
            saveList.IsEnabled = !busy && result?.MissingCount > 0;
            cancel.IsEnabled = busy;
            RefreshExport();
        }
        chooseSource.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Elegí el pack de caras" };
            if (picker.ShowDialog(window) == true) source.Text = picker.FolderName;
        };
        chooseInstalled.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Elegí la carpeta de caras instaladas" };
            if (picker.ShowDialog(window) == true) installed.Text = picker.FolderName;
        };
        source.TextChanged += (_, _) => ResetResult();
        installed.TextChanged += (_, _) => ResetResult();
        compare.Click += async (_, _) =>
        {
            if (operation is not null) return;
            var sourcePath = source.Text;
            var installedPath = installed.Text;
            var cts = new CancellationTokenSource();
            operation = cts;
            result = null;
            Working(true);
            RefreshPage();
            summary.Text = "Comparando IDs…";
            status.Text = "";
            try
            {
                result = await Task.Run(() => InstalledFaces.Compare(sourcePath, installedPath, cts.Token));
                summary.Text = $"{result.Images.Count:N0} imágenes con ID · {result.PresentCount:N0} presentes · {result.MissingCount:N0} faltantes";
                status.Text = result.Skipped > 0 || result.Warnings.Count > 0
                    ? $"Se omitieron {result.Skipped:N0} archivos sin nombre ID.png o face_ID.png. Avisos: {result.Warnings.Count:N0}." +
                      (result.Warnings.Count > 0 ? " " + result.Warnings[0] : "")
                    : "Comparación terminada. No se modificaron las carpetas.";
                page = 0;
                RefreshPage();
            }
            catch (OperationCanceledException) { summary.Text = "Comparación cancelada."; RefreshPage(); }
            catch (Exception ex) { summary.Text = "No se pudo comparar: " + ex.Message; RefreshPage(); }
            finally { operation = null; cts.Dispose(); Working(false); }
        };
        cancel.Click += (_, _) => operation?.Cancel();
        show.SelectionChanged += (_, _) => { page = 0; RefreshPage(); };
        var searchDebounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        searchDebounce.Tick += (_, _) => { searchDebounce.Stop(); page = 0; RefreshPage(); };
        search.TextChanged += (_, _) => { searchDebounce.Stop(); searchDebounce.Start(); };
        window.Closed += (_, _) => searchDebounce.Stop();
        scope.SelectionChanged += (_, _) => RefreshExport();
        previous.Click += (_, _) => { page--; RefreshPage(); };
        next.Click += (_, _) => { page++; RefreshPage(); };
        saveList.Click += async (_, _) =>
        {
            if (result is null || operation is not null) return;
            var picker = new SaveFileDialog { Title = "Guardar lista de caras faltantes", Filter = "Texto|*.txt", DefaultExt = ".txt", FileName = "caras_faltantes.txt" };
            if (picker.ShowDialog(window) != true) return;
            try
            {
                InstalledFaces.RequireOutputOutsideInputs(picker.FileName, result);
                var lines = result.Images.Where(image => !image.Present).Select(image => image.ExpectedName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
                await File.WriteAllLinesAsync(picker.FileName, lines, new UTF8Encoding(false));
                status.Text = "Lista guardada en " + picker.FileName;
            }
            catch (Exception ex) { status.Text = "No se pudo guardar la lista: " + ex.Message; }
        };
        export.Click += async (_, _) =>
        {
            if (result is null || operation is not null) return;
            var picker = new OpenFolderDialog { Title = "Elegí dónde crear el pack face_ID" };
            if (picker.ShowDialog(window) != true) return;
            var comparison = result;
            var missingOnly = scope.SelectedIndex == 0;
            var cts = new CancellationTokenSource();
            operation = cts;
            Working(true);
            status.Text = "Preparando pack…";
            var progress = new Progress<PackProgress>(p => status.Text = p.Total is int total
                ? $"{p.Phase}: {p.Processed:N0} de {total:N0}"
                : $"{p.Phase}: {p.Processed:N0}");
            try
            {
                var path = await Task.Run(() => InstalledFaces.Export(comparison, missingOnly, picker.FolderName, cts.Token, progress));
                status.Text = "Pack con face_ID.png y config.xml guardado en " + path;
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { operation = null; cts.Dispose(); Working(false); }
        };
        window.Closing += (_, args) =>
        {
            if (operation is null) return;
            operation.Cancel();
            args.Cancel = true;
            status.Text = "Cancelando. Volvé a cerrar cuando termine la operación.";
        };
        RefreshPage();
        window.Show();
    }
}
