using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FmGraphicsStudio;

public partial class MainWindow
{
    private FrameworkElement? _configSurface;
    private Grid? _analyzerSurface;
    private WebView2? _analyzer;
    private StackPanel? _analyzerMessage;
    private TextBlock? _analyzerStatus;
    private Button? _retryAnalyzer;
    private RadioButton? _analyzerTab, _configTab;
    private readonly AnalyzerService _analyzerService = new();
    private readonly CancellationTokenSource _hostLifetime = new();
    private Task? _analyzerLoading;
    private Task<CoreWebView2Environment>? _webViewEnvTask;
    private bool _suiteCanClose;
    private bool _suiteClosing;
    internal bool AnalyzerActive => _analyzerSurface?.Visibility == Visibility.Visible;

    private Task<CoreWebView2Environment> GetWebViewEnvironmentAsync()
    {
        if (_webViewEnvTask is { IsFaulted: false, IsCanceled: false } existing) return existing;
        var task = CoreWebView2Environment.CreateAsync(null, Path.Combine(AnalyzerService.DataDirectory, "suite-webview"));
        _webViewEnvTask = task;
        _ = task.ContinueWith(t => { if (ReferenceEquals(_webViewEnvTask, t)) _webViewEnvTask = null; },
            CancellationToken.None, TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    internal void EnableSuite(bool configFirst = false)
    {
        Title = "FMHub";
        Width = 1360; Height = 920; MinWidth = 720; MinHeight = 640;
        _configSurface = (FrameworkElement)Content;
        StandaloneBrand.Visibility = Visibility.Collapsed;
        Content = null;
        var host = new Grid();
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition());
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(18, 12, 18, 12) };
        var brand = new TextBlock { Text = "FM Hub", FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 28, 0) };
        DockPanel.SetDock(brand, Dock.Left); header.Children.Add(brand);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal };
        var style = new Style(typeof(RadioButton));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16, 10, 16, 10)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("ControlBrush")));
        style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("TextBrush")));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("BorderBrush")));
        var template = System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="RadioButton">
              <Border x:Name="Surface" CornerRadius="6" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}">
                <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="Center" RecognizesAccessKey="True"/>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsChecked" Value="True"><Setter TargetName="Surface" Property="Background" Value="{DynamicResource SelectionBrush}"/><Setter TargetName="Surface" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/><Setter Property="Foreground" Value="{DynamicResource AccentTextBrush}"/></Trigger>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Surface" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/></Trigger>
                <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Surface" Property="BorderThickness" Value="2"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        _analyzerTab = new RadioButton { Content = "_Analizador FM", GroupName = "Modules", Style = style, ContentTemplate = (DataTemplate)FindResource("IconLabelTemplate"), Margin = new Thickness(0, 0, 8, 0) };
        _configTab = new RadioButton { Content = "_Config FM", GroupName = "Modules", Style = style, ContentTemplate = (DataTemplate)FindResource("IconLabelTemplate") };
        FluentIcon.SetSymbol(_analyzerTab, "chartMultiple"); FluentIcon.SetSymbol(_configTab, "imageMultiple");
        AutomationProperties.SetName(_analyzerTab, "Analizador FM"); AutomationProperties.SetName(_configTab, "Config FM");
        _analyzerTab.Checked += (_, _) => SelectModule(true);
        _configTab.Checked += (_, _) => SelectModule(false);
        navigation.Children.Add(_analyzerTab); navigation.Children.Add(_configTab); header.Children.Add(navigation);
        var headerBorder = new Border { Background = ThemeBrush("WindowBrush"), BorderBrush = ThemeBrush("DividerBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
        host.Children.Add(headerBorder);
        Grid.SetRow(_configSurface, 1); host.Children.Add(_configSurface);
        _analyzerSurface = new Grid { Background = ThemeBrush("WindowBrush") };
        Grid.SetRow(_analyzerSurface, 1); host.Children.Add(_analyzerSurface);
        _analyzerMessage = new StackPanel { MaxWidth = 560, Margin = new Thickness(32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _analyzerMessage.Children.Add(new TextBlock { Text = "Analizador FM", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        _analyzerStatus = new TextBlock { Text = "Preparando el Analizador… Podés usar Config FM mientras se inicia.", TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrush("Muted"), Margin = new Thickness(0, 0, 0, 18) };
        _analyzerMessage.Children.Add(_analyzerStatus);
        _retryAnalyzer = new Button { Content = "Reintentar", HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _retryAnalyzer.Click += async (_, _) => await EnsureAnalyzerAsync();
        _analyzerMessage.Children.Add(_retryAnalyzer); _analyzerSurface.Children.Add(_analyzerMessage);
        Content = host;
        _analyzerService.UnexpectedExit += () => Dispatcher.BeginInvoke(() => ShowAnalyzerError("El Analizador se cerró. Podés reiniciarlo o continuar en Config FM."));
        Closing += Suite_Closing;
        PreviewKeyDown += (_, e) => {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D1) { _analyzerTab.IsChecked = true; e.Handled = true; }
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D2) { _configTab.IsChecked = true; e.Handled = true; }
        };
        Loaded += (_, _) => { if (AnalyzerActive) _analyzerLoading = EnsureAnalyzerAsync(); };
        if (configFirst) _configTab.IsChecked = true;
        else
        {
            _analyzerTab.IsChecked = true;
            try
            {
                CoreWebView2Environment.GetAvailableBrowserVersionString();
                var serverTask = _analyzerService.StartAsync(_hostLifetime.Token);
                _ = serverTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                _ = GetWebViewEnvironmentAsync();
            }
            catch (WebView2RuntimeNotFoundException) { }
        }
    }

    internal void SelectModule(bool analyzer)
    {
        if (_configSurface is null || _analyzerSurface is null) return;
        _configSurface.Visibility = analyzer ? Visibility.Collapsed : Visibility.Visible;
        _analyzerSurface.Visibility = analyzer ? Visibility.Visible : Visibility.Collapsed;
        AllowDrop = !analyzer;
        if (_analyzerTab!.IsChecked != analyzer) _analyzerTab.IsChecked = analyzer;
        if (_configTab!.IsChecked == analyzer) _configTab.IsChecked = !analyzer;
        if (analyzer && IsLoaded) _analyzerLoading = EnsureAnalyzerAsync();
        if (!analyzer) { UpdateResponsiveLayout(); UpdateSurfaceHeight(); }
    }

    private void ShowAnalyzerError(string message)
    {
        if (_suiteClosing || _closed) return;
        if (_analyzer is not null) _analyzer.Visibility = Visibility.Collapsed;
        _analyzerMessage!.Visibility = Visibility.Visible;
        _analyzerStatus!.Text = message;
        _retryAnalyzer!.Visibility = Visibility.Visible;
    }

    internal Task EnsureAnalyzerAsync() => _analyzerLoading is { IsCompleted: false }
        ? _analyzerLoading : (_analyzerLoading = InitializeAnalyzerAsync());

    private async Task InitializeAnalyzerAsync()
    {
        if (_suiteClosing || _closed || _analyzerSurface is null) return;
        if (_analyzer?.CoreWebView2 is not null && _analyzerService.ProcessId is not null && _analyzerMessage!.Visibility != Visibility.Visible) return;
        _retryAnalyzer!.Visibility = Visibility.Collapsed;
        _analyzerStatus!.Text = "Preparando el Analizador… Podés usar Config FM mientras se inicia.";
        try
        {
            // Check the runtime before starting a potentially expensive save restore.
            CoreWebView2Environment.GetAvailableBrowserVersionString();
            var serverTask = _analyzerService.StartAsync(_hostLifetime.Token);
            var envTask = GetWebViewEnvironmentAsync();
            if (_analyzer is not null) { _analyzerSurface.Children.Remove(_analyzer); _analyzer.Dispose(); }
            _analyzer = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(13, 19, 28) };
            _analyzerSurface.Children.Insert(0, _analyzer);
            var environment = await envTask;
            if (_hostLifetime.IsCancellationRequested) return;
            var webViewInitTask = _analyzer.EnsureCoreWebView2Async(environment);
            await Task.WhenAll(serverTask, webViewInitTask);
            var uri = await serverTask;
            if (_hostLifetime.IsCancellationRequested) return;
            _analyzer.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _analyzer.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            await _analyzer.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("""
                document.addEventListener('click', event => {
                    const target = event.target instanceof Element ? event.target.closest('[data-action="shutdown"]') : null;
                    if (target) {
                        event.preventDefault();
                        event.stopImmediatePropagation();
                        window.chrome.webview.postMessage('touchline-close');
                    }
                }, true);
                """);
            _analyzer.CoreWebView2.WebMessageReceived += (_, e) => {
                if (Uri.TryCreate(e.Source, UriKind.Absolute, out var source) && source.GetLeftPart(UriPartial.Authority) == uri.GetLeftPart(UriPartial.Authority)
                    && e.TryGetWebMessageAsString() == "touchline-close") Close();
            };
            _analyzer.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
            _analyzer.CoreWebView2.NavigationStarting += (_, e) => {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var destination) && destination.GetLeftPart(UriPartial.Authority) != uri.GetLeftPart(UriPartial.Authority))
                { e.Cancel = true; OpenExternal(e.Uri); }
            };
            var analyzerView = _analyzer;
            _analyzer.CoreWebView2.NavigationCompleted += async (_, e) => {
                if (!e.IsSuccess) {
                    ShowAnalyzerError("No se pudo cargar el Analizador. Reintentá para volver a abrirlo.");
                    return;
                }
                try {
                    for (var attempt = 0; attempt < 180; attempt++) {
                        if (_suiteClosing || _closed || !ReferenceEquals(_analyzer, analyzerView)) return;
                        var ready = await analyzerView.ExecuteScriptAsync(
                            "document.querySelector('#content') !== null && document.querySelector('#content .skeleton') === null");
                        if (ready == "true") { _analyzerMessage!.Visibility = Visibility.Collapsed; return; }
                        if (attempt == 10) _analyzerStatus!.Text = "Restaurando la última partida… El Analizador se abrirá cuando termine.";
                        await Task.Delay(500);
                    }
                    ShowAnalyzerError("El Analizador tardó demasiado en mostrar la partida. Reintentá la carga.");
                }
                catch (Exception) {
                    if (!_suiteClosing && !_closed && ReferenceEquals(_analyzer, analyzerView))
                        ShowAnalyzerError("No se pudo completar la carga del Analizador. Reintentá para recuperarlo.");
                }
            };
            _analyzer.CoreWebView2.ProcessFailed += (_, _) => ShowAnalyzerError("No se pudo mantener abierta la vista del Analizador. Reintentá para recuperarla.");
            _analyzer.Source = uri;
        }
        catch (OperationCanceledException) { if (!_suiteClosing) ShowAnalyzerError("El Analizador tardó demasiado en iniciar. Podés reintentar o usar Config FM."); }
        catch (WebView2RuntimeNotFoundException) { ShowAnalyzerError("Falta Microsoft Edge WebView2. Volvé a ejecutar el instalador de FM Hub para instalarlo; Config FM sigue disponible."); }
        catch (Exception ex) { ShowAnalyzerError("No se pudo iniciar el Analizador: " + ex.Message); }
    }

    private static void OpenExternal(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch (Win32Exception) { }
    }

    private async void Suite_Closing(object? sender, CancelEventArgs e)
    {
        if (_suiteCanClose) return;
        e.Cancel = true;
        if (_suiteClosing) return;
        RowsGrid.CommitEdit(); RowsGrid.CommitEdit();
        var pending = _validation.PendingCount > 0 || (_root is not null && (MergeCheck.IsChecked == true) != _savedMerge);
        if ((_busy || _saving || pending) && MessageBox.Show(this,
            _busy || _saving ? "Hay una operación de Config FM en curso. ¿Cancelar la operación y cerrar FM Hub?" : "Hay cambios de Config FM sin guardar. ¿Cerrar FM Hub y descartarlos?",
            "Cerrar FM Hub", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _suiteClosing = true;
        _hostLifetime.Cancel(); _scan?.Cancel(); _operation?.Cancel(); _summary?.Cancel(); _previewRequest?.Cancel();
        IsEnabled = false;
        try
        {
            if (_analyzerLoading is not null) await _analyzerLoading;
            _analyzer?.Dispose();
            await _analyzerService.StopAsync();
        }
        finally { _suiteCanClose = true; _ = Dispatcher.BeginInvoke(new Action(Close)); }
    }
}
