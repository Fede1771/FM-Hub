using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace FmGraphicsStudio;

public sealed record ImageDetails(BitmapSource? Image, int Width, int Height, long Bytes);

public sealed record ImageCacheSnapshot(int Entries, long PixelBytes, long BudgetBytes,
    long Hits, long Misses, long Decodes, long SharedLoads, long Evictions, long Invalidations, int InFlight);

public static class AsyncImageCache
{
    public const long MemoryBudgetBytes = 32L * 1024 * 1024;
    private const int Capacity = 2048;
    private static readonly SemaphoreSlim Slots = new(2);
    private static readonly object Sync = new();
    private readonly record struct FileStamp(long Length, long Modified);
    private sealed record CacheEntry(string Key, ImageDetails Details, long PixelBytes, FileStamp Stamp);
    private sealed class Flight(string key, string path, int width, FileStamp stamp, int generation)
    {
        internal readonly string Key = key, Path = path;
        internal readonly int Width = width, Generation = generation;
        internal readonly FileStamp Stamp = stamp;
        internal readonly CancellationTokenSource Stop = new();
        internal readonly TaskCompletionSource<ImageDetails?> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Waiters;
    }
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<CacheEntry> Recent = new();
    private static readonly Dictionary<string, Flight> Flights = new(StringComparer.OrdinalIgnoreCase);
    private static int _generation;
    private static long _bytes, _hits, _misses, _decodes, _shared, _evictions, _invalidations;

    public static ImageCacheSnapshot Snapshot()
    {
        lock (Sync) return new(Cache.Count, _bytes, MemoryBudgetBytes, _hits, _misses,
            _decodes, _shared, _evictions, _invalidations, Flights.Count);
    }

    public static void Clear()
    {
        Flight[] pending;
        lock (Sync)
        {
            Cache.Clear(); Recent.Clear(); _bytes = 0; _generation++;
            _hits = _misses = _decodes = _shared = _evictions = _invalidations = 0;
            pending = Flights.Values.ToArray(); Flights.Clear();
        }
        foreach (var flight in pending) Cancel(flight);
    }

    private static void Cancel(Flight flight)
    {
        try { flight.Stop.Cancel(); } catch (ObjectDisposedException) { }
    }

    private static FileStamp? Stamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new(info.Length, info.LastWriteTimeUtc.Ticks) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static void Remove(LinkedListNode<CacheEntry> node)
    {
        _bytes -= node.Value.PixelBytes;
        Cache.Remove(node.Value.Key); Recent.Remove(node);
    }

    public static async Task<ImageDetails?> Load(string path, int width, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (string.IsNullOrWhiteSpace(path)) return null;
        string fullPath;
        try { fullPath = System.IO.Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        var key = width + "|" + fullPath;
        int generation;
        lock (Sync)
        {
            generation = _generation;
            if (Cache.TryGetValue(key, out var warm))
            {
                Recent.Remove(warm); Recent.AddFirst(warm); _hits++;
                return warm.Value.Details;
            }
        }
        // File metadata can be slow on removable/network drives; never read it on the UI thread.
        var stamp = await Task.Run(() => Stamp(fullPath), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        Flight? flight = null;
        var start = false;
        lock (Sync)
        {
            if (generation != _generation) throw new OperationCanceledException("Image cache was cleared.");
            if (Cache.TryGetValue(key, out var node))
            {
                if (stamp is not null && node.Value.Stamp == stamp)
                {
                    Recent.Remove(node); Recent.AddFirst(node); _hits++;
                    return node.Value.Details;
                }
                Remove(node); _invalidations++;
            }
            if (stamp is null) return null;
            _misses++;
            var flightKey = _generation + "|" + key + "|" + stamp.Value.Length + "|" + stamp.Value.Modified;
            if (Flights.TryGetValue(flightKey, out flight) && !flight.Stop.IsCancellationRequested)
                _shared++;
            else
            {
                flight = new(flightKey, fullPath, width, stamp.Value, _generation);
                Flights[flightKey] = flight; start = true;
            }
            flight.Waiters++;
        }
        if (start) _ = DecodeAndPublish(flight!);
        try { return await flight!.Completion.Task.WaitAsync(token).ConfigureAwait(false); }
        finally
        {
            bool dispose;
            lock (Sync)
            {
                flight!.Waiters--;
                // Publish cancellation before another reader can join this flight.
                // Otherwise a replacement reader can join in the gap and be canceled too.
                if (flight.Waiters == 0 && !flight.Completion.Task.IsCompleted) Cancel(flight);
                dispose = flight.Waiters == 0 && flight.Completion.Task.IsCompleted;
            }
            if (dispose) flight.Stop.Dispose();
        }
    }

    private static async Task DecodeAndPublish(Flight flight)
    {
        var acquired = false;
        try
        {
            var token = flight.Stop.Token;
            await Slots.WaitAsync(token).ConfigureAwait(false); acquired = true;
            token.ThrowIfCancellationRequested();
            lock (Sync) { if (flight.Generation == _generation) _decodes++; }
            var details = await Task.Run(() => Decode(flight.Path, flight.Width), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var unchanged = await Task.Run(() => Stamp(flight.Path) == flight.Stamp, token).ConfigureAwait(false);
            if (!unchanged) details = null;
            if (details?.Image is { } image)
            {
                var pixelBytes = checked(((long)image.PixelWidth * image.Format.BitsPerPixel + 7) / 8 * image.PixelHeight);
                lock (Sync)
                {
                    if (flight.Generation == _generation && !token.IsCancellationRequested && pixelBytes <= MemoryBudgetBytes)
                    {
                        var key = flight.Width + "|" + flight.Path;
                        if (Cache.TryGetValue(key, out var previous)) Remove(previous);
                        var node = Recent.AddFirst(new CacheEntry(key, details, pixelBytes, flight.Stamp));
                        Cache[key] = node; _bytes += pixelBytes;
                        while (_bytes > MemoryBudgetBytes || Cache.Count > Capacity)
                        { Remove(Recent.Last!); _evictions++; }
                    }
                }
            }
            flight.Completion.TrySetResult(details);
        }
        catch (OperationCanceledException) { flight.Completion.TrySetCanceled(); }
        catch (Exception ex) { flight.Completion.TrySetException(ex); }
        finally
        {
            if (acquired) Slots.Release();
            bool dispose;
            lock (Sync)
            {
                if (Flights.TryGetValue(flight.Key, out var current) && ReferenceEquals(current, flight)) Flights.Remove(flight.Key);
                dispose = flight.Waiters == 0;
            }
            if (dispose) flight.Stop.Dispose();
        }
    }

    private static ImageDetails? Decode(string path, int width)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            var originalWidth = frame.PixelWidth; var originalHeight = frame.PixelHeight;
            stream.Position = 0;
            return new(ThumbnailConverter.Load(stream, width, originalWidth, originalHeight), originalWidth, originalHeight, stream.Length);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
}

public sealed class AsyncThumbnail : Image
{
    public static readonly DependencyProperty FilePathProperty = DependencyProperty.Register(nameof(FilePath), typeof(string),
        typeof(AsyncThumbnail), new PropertyMetadata(null, (d, _) => ((AsyncThumbnail)d).Reload()));
    public string? FilePath { get => (string?)GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }
    private CancellationTokenSource? _request;

    public AsyncThumbnail()
    {
        Loaded += (_, _) => Reload();
        Unloaded += (_, _) => { _request?.Cancel(); Source = null; };
    }

    private async void Reload()
    {
        _request?.Cancel(); Source = null;
        if (!IsLoaded || string.IsNullOrEmpty(FilePath)) return;
        using var request = new CancellationTokenSource(); _request = request;
        try
        {
            var details = await AsyncImageCache.Load(FilePath, 40, request.Token);
            if (!request.IsCancellationRequested && ReferenceEquals(_request, request) && IsLoaded) Source = details?.Image;
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(_request, request)) _request = null; }
    }
}
