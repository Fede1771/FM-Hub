using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace FmGraphicsStudio;

/// <summary>Owns only the analyzer process started by this window.</summary>
internal sealed class AnalyzerService
{
    private Process? _process;
    private string? _readyFile;
    private readonly object _startLock = new();
    private Task<Uri>? _starting;
    public Uri? Address { get; private set; }
    public int? ProcessId => _process is { HasExited: false } ? _process.Id : null;
    public event Action? UnexpectedExit;
    private bool _stopping;

    internal static string FindRoot()
    {
        var path = new DirectoryInfo(AppContext.BaseDirectory);
        while (path is not null)
        {
            if (File.Exists(Path.Combine(path.FullName, "app_desktop.py"))) return path.FullName;
            path = path.Parent;
        }
        return AppContext.BaseDirectory;
    }

    public static string DataDirectory => Environment.GetEnvironmentVariable("TOUCHLINE_DATA_DIR")
        ?? (File.Exists(Path.Combine(AppContext.BaseDirectory, "analyzer", "TouchlineBackend.exe"))
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Touchline", "data")
            : Path.Combine(FindRoot(), "data"));

    public Task<Uri> StartAsync(CancellationToken token)
    {
        if (_process is { HasExited: false } && Address is not null) return Task.FromResult(Address);
        lock (_startLock)
        {
            if (_starting is { IsCompleted: false } current) return current;
            var task = StartCoreAsync(token);
            _starting = task;
            return task;
        }
    }

    private async Task<Uri> StartCoreAsync(CancellationToken token)
    {
        try
        {
            if (_process is { HasExited: false } && Address is not null) return Address;
            await StopAsync();
            _stopping = false;
            var session = Path.Combine(DataDirectory, "host", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(session);
            _readyFile = Path.Combine(session, "ready.json");
            var sessionToken = Guid.NewGuid().ToString("N");
            var packaged = Path.Combine(AppContext.BaseDirectory, "analyzer", "TouchlineBackend.exe");
            var root = FindRoot();
            var start = new ProcessStartInfo
            {
                FileName = File.Exists(packaged) ? packaged : Path.Combine(root, ".venv", "Scripts", "python.exe"),
                WorkingDirectory = File.Exists(packaged) ? Path.GetDirectoryName(packaged)! : root,
                UseShellExecute = false, CreateNoWindow = true,
            };
            if (!File.Exists(start.FileName)) throw new FileNotFoundException("Falta el motor del Analizador. Volvé a instalar FM Hub.", start.FileName);
            if (!File.Exists(packaged)) { start.ArgumentList.Add("-B"); start.ArgumentList.Add(Path.Combine(root, "app_desktop.py")); }
            foreach (var arg in new[] { "--headless", "--port", "0", "--parent-pid", Environment.ProcessId.ToString(), "--ready-file", _readyFile }) start.ArgumentList.Add(arg);
            if (Environment.GetEnvironmentVariable("TOUCHLINE_SUITE_TEST") == "1") start.ArgumentList.Add("--no-sync");
            start.Environment["TOUCHLINE_DATA_DIR"] = DataDirectory;
            start.Environment["TOUCHLINE_HOST_SESSION"] = sessionToken;
            _process = Process.Start(start) ?? throw new IOException("No se pudo iniciar el Analizador.");
            _process.EnableRaisingEvents = true;
            _process.Exited += (_, _) => { if (!_stopping) UnexpectedExit?.Invoke(); };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            try
            {
                while (true)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (_process.HasExited) throw new IOException("El Analizador se cerró al iniciar. Revisá los registros en " + Path.Combine(DataDirectory, "logs"));
                    if (File.Exists(_readyFile))
                    {
                        using var ready = JsonDocument.Parse(await File.ReadAllTextAsync(_readyFile, timeout.Token));
                        var uri = new Uri(ready.RootElement.GetProperty("url").GetString()!);
                        // Windows venv launchers can delegate to a child python.exe;
                        // authenticate readiness with a per-launch token, not its launcher PID.
                        if (ready.RootElement.GetProperty("session").GetString() != sessionToken || uri.Host != "127.0.0.1" || uri.Scheme != "http")
                            throw new IOException("El motor del Analizador devolvió una dirección inválida.");
                        using var status = JsonDocument.Parse(await http.GetStringAsync(new Uri(uri, "api/status?probe=1"), timeout.Token));
                        if (status.RootElement.GetProperty("application").GetString() != "Touchline") throw new IOException("El servicio local no corresponde a FM Hub.");
                        Address = uri;
                        return uri;
                    }
                    await Task.Delay(25, timeout.Token);
                }
            }
            catch { await StopAsync(); throw; }
        }
        finally
        {
            lock (_startLock) { _starting = null; }
        }
    }

    public async Task StopAsync()
    {
        _stopping = true;
        var process = _process;
        if (process is null) return;
        try
        {
            if (!process.HasExited && Address is not null)
            {
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                    http.DefaultRequestHeaders.Add("X-FM-App", "1");
                    using var response = await http.PostAsync(new Uri(Address, "api/shutdown"), new StringContent("{}", Encoding.UTF8, "application/json"));
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) { }
            }
            if (!process.HasExited)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await process.WaitForExitAsync(deadline.Token); }
                catch (OperationCanceledException) { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
            }
        }
        finally
        {
            process.Dispose(); _process = null; Address = null;
            if (_readyFile is not null)
            {
                try { File.Delete(_readyFile); Directory.Delete(Path.GetDirectoryName(_readyFile)!); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                _readyFile = null;
            }
        }
    }
}
