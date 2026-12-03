using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace LazyForza.Seasonal;

internal sealed class SeasonalCoverSource(string dataRoot, bool allowRemote, CancellationToken lifetime = default, HttpClient? client = null)
{
    private const int MaximumBytes = 256 * 1024;
    private readonly SemaphoreSlim downloads = new(2);
    private readonly ConcurrentDictionary<(int Number, string Hash), Lazy<Task<BitmapSource?>>> requests = new();

    internal async Task<BitmapSource?> LoadAsync(SeasonalSeries series)
    {
        if (series.CoverHash is not { } hash || lifetime.IsCancellationRequested) return null;
        var key = (series.Number, hash);
        var request = requests.GetOrAdd(key, item => new(() => Task.Run(() => LoadCoreAsync(item.Number, item.Hash))));
        var image = await request.Value.ConfigureAwait(false);
        if (image is null) requests.TryRemove(new(key, request));
        return image;
    }

    private async Task<BitmapSource?> LoadCoreAsync(int number, string hash)
    {
        var name = FormattableString.Invariant($"S{number:00}");
        var cache = Path.Combine(dataRoot, "Seasonal", "covers", name + ".jpg");
        if (ReadCached(cache, hash) is { } cached) return cached;
        if (!allowRemote) return null;

        try
        {
            await downloads.WaitAsync(lifetime).ConfigureAwait(false);
            try
            {
                foreach (var uri in SeasonalContents.Mirrors($"covers/{name}-{hash}.jpg"))
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                    timeout.CancelAfter(SeasonalContents.MirrorTimeout);
                    try
                    {
                        var bytes = await SeasonalContents.DownloadAsync(client ?? SeasonalContents.Client, uri, MaximumBytes, timeout.Token).ConfigureAwait(false);
                        if (Decode(bytes, hash) is not { } image) continue;
                        lifetime.ThrowIfCancellationRequested();
                        SeasonalContents.SaveCache(cache, bytes);
                        return image;
                    }
                    catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException or FormatException or OperationCanceledException)
                    {
                        lifetime.ThrowIfCancellationRequested();
                    }
                }
            }
            finally { downloads.Release(); }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        return null;
    }

    private static BitmapSource? ReadCached(string path, string hash)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 0 or > MaximumBytes) return null;
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return Decode(bytes, hash);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static BitmapSource? Decode(byte[] bytes, string hash)
    {
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), hash, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
            if (frame.PixelWidth != 768 || frame.PixelHeight != 432) return null;
            var image = new CachedBitmap(frame, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is FormatException or IOException or ArgumentException or NotSupportedException or InvalidOperationException or COMException)
        {
            return null;
        }
    }
}
