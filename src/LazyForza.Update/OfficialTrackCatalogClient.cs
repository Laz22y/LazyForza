using System.Globalization;
using LazyForza.Domain;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace LazyForza.Update;

public sealed record OfficialTrackCatalogManifest(int SchemaVersion, string Version, int TrackCount, int Bytes, string Sha256)
{
    public string WorldId { get; init; } = TrackWorld.Japan;

    public string ReleaseTag() => WorldId == TrackWorld.Japan ? $"official-tracks-{Version}" :
        $"official-tracks-{TrackWorld.Require(WorldId)}-{Version}";

    internal const int MaximumBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static OfficialTrackCatalogManifest Read(byte[] json)
    {
        var manifest = JsonSerializer.Deserialize<OfficialTrackCatalogManifest>(json, JsonOptions);
        if (manifest is null || !TrackWorld.IsKnown(manifest.WorldId) ||
            manifest.SchemaVersion != (manifest.WorldId == TrackWorld.Japan ? 1 : 2) || !ValidVersion(manifest.Version) ||
            manifest.TrackCount is < 1 or > 512 || manifest.Bytes is < 1 or > MaximumBytes ||
            manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid official track catalog manifest.");
        return manifest with { Sha256 = manifest.Sha256.ToUpperInvariant() };
    }

    private static bool ValidVersion(string? value) => value is { Length: >= 12 } && value[10] == '.' &&
        DateOnly.TryParseExact(value[..10], "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
        int.TryParse(value.AsSpan(11), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) && revision > 0;

    public void Verify(byte[] bytes)
    {
        if (bytes.Length != Bytes || Convert.ToHexString(SHA256.HashData(bytes)) != Sha256)
            throw new InvalidDataException("Official track catalog size or checksum does not match its manifest.");
    }
}

public sealed class OfficialTrackCatalogClient : IDisposable
{
    private const string Repository = "Laz22y/LazyForza.Components";
    // The Japan feed and release tags remain readable by v1 clients.
    private static string ManifestPath(string worldId) => TrackWorld.Require(worldId) switch
    {
        TrackWorld.Japan => "track-catalog/v1/manifest.json",
        TrackWorld.Dlc1 => "track-catalog/v2/dlc1/manifest.json",
        _ => "track-catalog/v2/dlc2/manifest.json"
    };
    private const string FileName = "PlaygroundOfficialTracks.json.gz";
    private const int ManifestLimit = 16 * 1024;
    private readonly HttpClient http;

    public OfficialTrackCatalogClient(HttpMessageHandler? handler = null)
    {
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LazyForza-track-catalog/1.0");
    }

    public async Task<OfficialTrackCatalogManifest?> CheckAsync(CancellationToken token, string worldId = TrackWorld.Japan)
    {
        var path = ManifestPath(worldId);
        var mirrors = await Task.WhenAll(
            ReadMirrorAsync($"https://api.gitcode.com/api/v5/repos/{Repository}/contents/{path}?ref=main", gitCode: true, token),
            ReadMirrorAsync($"https://raw.githubusercontent.com/{Repository}/main/{path}", gitCode: false, token)).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var versions = mirrors.Select(mirror => mirror.Manifest).OfType<OfficialTrackCatalogManifest>().Where(m => m.WorldId == worldId)
            .OrderByDescending(manifest => Version.Parse(manifest.Version)).ToArray();
        if (versions.Length == 0)
        {
            if (mirrors.Any(mirror => mirror.Manifest is not null)) throw new InvalidDataException("Unexpected track catalog world.");
            if (mirrors.Any(mirror => mirror.Error is null)) return null; // no manifest published yet
            throw new IOException("Official track catalog mirrors could not be reached.", mirrors[0].Error);
        }
        if (versions.Length == 2 && Version.Parse(versions[0].Version) == Version.Parse(versions[1].Version) && versions[0] != versions[1])
            throw new InvalidDataException("Mirrors disagree on the contents of the same track catalog revision.");
        return versions[0];
    }

    private async Task<(OfficialTrackCatalogManifest? Manifest, Exception? Error)> ReadMirrorAsync(
        string url, bool gitCode, CancellationToken token)
    {
        try
        {
            var bytes = await DownloadAsync(url, gitCode ? 2 * ManifestLimit : ManifestLimit, 6, token).ConfigureAwait(false);
            if (gitCode)
            {
                using var json = JsonDocument.Parse(bytes);
                if (!json.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("Invalid GitCode track catalog manifest response.");
                bytes = Convert.FromBase64String(content.GetString()!);
                if (bytes.Length > ManifestLimit) throw new InvalidDataException("GitCode track catalog manifest is too large.");
            }
            return (OfficialTrackCatalogManifest.Read(bytes), null);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound) { return (null, null); }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or
            FormatException or InvalidOperationException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return (null, error);
        }
    }

    public async Task<byte[]> DownloadAsync(OfficialTrackCatalogManifest manifest, CancellationToken token)
    {
        var tag = Uri.EscapeDataString(manifest.ReleaseTag());
        Exception? last = null;
        foreach (var url in new[]
        {
            $"https://api.gitcode.com/api/v5/repos/{Repository}/releases/{tag}/attach_files/{FileName}/download",
            $"https://github.com/{Repository}/releases/download/{tag}/{FileName}"
        })
        {
            try
            {
                var bytes = await DownloadAsync(url, manifest.Bytes, 45, token).ConfigureAwait(false);
                manifest.Verify(bytes);
                return bytes;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                last = error;
            }
        }
        throw new IOException("Official track catalog could not be downloaded or verified.", last);
    }

    private async Task<byte[]> DownloadAsync(string url, int limit, int timeoutSeconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Track catalog response exceeds its size limit.");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Track catalog response exceeds its size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    public void Dispose() => http.Dispose();
}
