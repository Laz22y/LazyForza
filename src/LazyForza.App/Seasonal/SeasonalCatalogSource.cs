using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace LazyForza.Seasonal;

/// <summary>Returns a complete validated snapshot. A provider owns transport and fallback policy.</summary>
public interface ISeasonalCatalogSource
{
    Task<SeasonalCatalog> LoadAsync(CancellationToken cancellationToken);
}

internal sealed class LocalSeasonalCatalogSource(string dataRoot) : ISeasonalCatalogSource
{
    internal const int MaximumBytes = 8 * 1024 * 1024;

    public Task<SeasonalCatalog> LoadAsync(CancellationToken cancellationToken) => Task.Run(
        () => ReadFile(Path.Combine(dataRoot, "Seasonal", "catalog.json")) ?? SeasonalCatalog.Bundled(),
        cancellationToken);

    internal static SeasonalCatalog? ReadFile(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return file.Length <= MaximumBytes ? SeasonalCatalog.Read(file) : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

internal sealed class HostedSeasonalCatalogSource(string dataRoot, HttpClient client) : ISeasonalCatalogSource
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(6);

    internal HostedSeasonalCatalogSource(string dataRoot) : this(dataRoot, SeasonalContents.Client) { }

    public Task<SeasonalCatalog> LoadAsync(CancellationToken cancellationToken) =>
        Task.Run(() => LoadCoreAsync(cancellationToken), cancellationToken);

    private async Task<SeasonalCatalog> LoadCoreAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(dataRoot, "Seasonal");
        var manual = LocalSeasonalCatalogSource.ReadFile(Path.Combine(folder, "catalog.json"));
        if (manual is not null) return manual;

        var bundled = SeasonalCatalog.Bundled();
        var cachePath = Path.Combine(folder, "catalog-cache.json");
        var cached = LocalSeasonalCatalogSource.ReadFile(cachePath);
        if (cached is not null && !Covers(cached, bundled)) cached = null;
        if (cached is not null && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) is var age &&
            age >= TimeSpan.Zero && age < RefreshInterval) return cached;

        var fallback = cached ?? bundled;
        foreach (var uri in SeasonalContents.Mirrors("catalog.json"))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(SeasonalContents.MirrorTimeout);
            try
            {
                var bytes = await SeasonalContents.DownloadAsync(client, uri, LocalSeasonalCatalogSource.MaximumBytes, timeout.Token).ConfigureAwait(false);
                using var stream = new MemoryStream(bytes, writable: false);
                var downloaded = SeasonalCatalog.Read(stream);
                if (!Covers(downloaded, fallback)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                SeasonalContents.SaveCache(cachePath, bytes);
                return downloaded;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException or
                FormatException or OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        return fallback;
    }

    private static bool Covers(SeasonalCatalog next, SeasonalCatalog previous)
    {
        var series = next.Series.Select(item => item.Number).ToHashSet();
        return next.Series[^1].Seasons[^1].End >= previous.Series[^1].Seasons[^1].End &&
            previous.Series.All(item => series.Contains(item.Number));
    }
}

internal static class SeasonalContents
{
    private const string RepositoryPath = "repos/Laz22y/LazyForza.Components/contents/seasonal/v1/";
    internal static readonly HttpClient Client = new();
    internal static readonly TimeSpan MirrorTimeout = TimeSpan.FromSeconds(3);

    internal static string[] Mirrors(string asset) =>
        [$"https://api.gitcode.com/api/v5/{RepositoryPath}{asset}?ref=main", $"https://api.github.com/{RepositoryPath}{asset}?ref=main"];

    internal static async Task<byte[]> DownloadAsync(HttpClient client, string uri, int maximumBytes, CancellationToken cancellationToken)
    {
        var maximumResponseBytes = 2 * maximumBytes;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("LazyForza-Playlist/1.0");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maximumResponseBytes)
            throw new InvalidDataException("Seasonal asset response is too large.");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > maximumResponseBytes) throw new InvalidDataException("Seasonal asset response is too large.");
            buffer.Write(chunk, 0, count);
        }
        buffer.Position = 0;
        using var document = await JsonDocument.ParseAsync(buffer, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("encoding", out var encoding) || encoding.ValueKind != JsonValueKind.String ||
            encoding.GetString() != "base64" ||
            !root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt32(out var length) || length <= 0 || length > maximumBytes)
            throw new InvalidDataException("Invalid seasonal asset response.");
        var decoded = Convert.FromBase64String(content.GetString()!);
        if (decoded.Length != length) throw new InvalidDataException("Seasonal asset size mismatch.");
        return decoded;
    }

    internal static void SaveCache(string path, byte[] bytes)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
