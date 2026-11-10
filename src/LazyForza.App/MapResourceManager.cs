using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using LazyForza.Maps;

namespace LazyForza.App;

internal sealed record MapResource(string Id, string FileName, long Bytes, string Sha256);

internal sealed class MapResourceManager(string root)
{
    public const string Repository = "Laz22y/LazyForza.Components";
    public const string ReleaseTag = "maps-fh6-japan-20261110";
    public static readonly MapResource Full = new("full", "fh6-japan-summer-webp92.lfzmap", 119010066,
        "E724D79E6E3A575E3643387604E715F647D76165EBC7F98F42B2038A96537B25");
    public static readonly MapResource Roads = new("roads", "fh6-japan-roads.lfzmap", 13532600,
        "1CEED8789084AE9D8A96378841EC32E5E36899C4D484E0B9CA72ABBC882CF0BE");
    public static IReadOnlyList<MapResource> Catalog { get; } = [Full, Roads];
    public string PathFor(MapResource resource) => Path.Combine(root, resource.FileName);
    public bool Installed(MapResource resource) => File.Exists(PathFor(resource));
    public MapResource? Preferred => Installed(Full) ? Full : Installed(Roads) ? Roads : null;
    public void Delete(MapResource resource)
    {
        if (!Catalog.Contains(resource)) throw new ArgumentException("Unknown map resource.", nameof(resource));
        File.Delete(PathFor(resource));
    }
    public MapPackage OpenVerified(MapResource resource)
    {
        using (var file = File.OpenRead(PathFor(resource)))
            if (file.Length != resource.Bytes || Convert.ToHexString(SHA256.HashData(file)) != resource.Sha256)
                throw new InvalidDataException(MapText.T("地图资源校验失败，请重新导入或下载。", "Map verification failed. Import or download the package again."));
        return new MapPackage(PathFor(resource));
    }

    public async Task<MapResource> ImportAsync(string path, CancellationToken token)
    {
        await using var source = File.OpenRead(path);
        var size = source.Length;
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(source, token));
        var resource = Catalog.SingleOrDefault(r => r.Bytes == size && r.Sha256 == hash)
            ?? throw new InvalidDataException(MapText.T("请选择已验证的日本地图资源。", "Select a supported Japan map package."));
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(PathFor(resource)), StringComparison.OrdinalIgnoreCase)) return resource;
        if (Installed(resource))
        {
            await using var installed = File.OpenRead(PathFor(resource));
            if (installed.Length == resource.Bytes && Convert.ToHexString(await SHA256.HashDataAsync(installed, token)) == resource.Sha256) return resource;
        }
        source.Position = 0;
        await InstallAsync(resource, source, null, token);
        return resource;
    }
    public async Task DownloadAsync(MapResource resource, bool githubFirst, IProgress<double>? progress, CancellationToken token)
    {
        using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LazyForza-Maps/1.0");
        var github = $"https://github.com/{Repository}/releases/download/{ReleaseTag}/{resource.FileName}";
        var gitcode = $"https://api.gitcode.com/api/v5/repos/{Repository}/releases/{ReleaseTag}/attach_files/{resource.FileName}/download";
        Exception? last = null;
        foreach (var url in githubFirst ? new[] { github, gitcode } : new[] { gitcode, github })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(20));
            try
            {
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new IOException(MapText.T("该来源尚未提供地图资源，可使用本地资源。", "This source has not published the map package. You can import a local package."));
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is { } length && length != resource.Bytes)
                    throw new InvalidDataException(MapText.T("地图资源大小不匹配。", "Map package size mismatch."));
                await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
                await InstallAsync(resource, source, progress, timeout.Token);
                return;
            }
            catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException)
            { token.ThrowIfCancellationRequested(); last = error; }
        }
        throw new IOException(MapText.T("地图资源下载失败。", "Map download failed.") + " " + last?.Message, last);
    }
    private async Task InstallAsync(MapResource resource, Stream source, IProgress<double>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            {
                var buffer = new byte[131072]; long total = 0;
                while (true)
                {
                    var count = await source.ReadAsync(buffer, token); if (count == 0) break;
                    total += count; if (total > resource.Bytes) throw new InvalidDataException("Map package exceeds expected size.");
                    hash.AppendData(buffer, 0, count); await output.WriteAsync(buffer.AsMemory(0, count), token);
                    progress?.Report((double)total / resource.Bytes);
                }
                if (total != resource.Bytes || Convert.ToHexString(hash.GetHashAndReset()) != resource.Sha256)
                    throw new InvalidDataException(MapText.T("地图资源校验失败，请重新下载。", "Map verification failed. Download the package again."));
                await output.FlushAsync(token); output.Flush(true);
            }
            using (var package = new MapPackage(temporary))
                if (package.Map.Id != "fh6-japan" || package.Map.Width != 26029 || package.Map.Height != 27987)
                    throw new InvalidDataException("Map coordinates do not match.");
            token.ThrowIfCancellationRequested();
            File.Move(temporary, PathFor(resource), true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

internal static class MapText
{
    public static string T(string chinese, string english) => AppLocalization.CurrentLanguage == "en" ? english : chinese;
}
