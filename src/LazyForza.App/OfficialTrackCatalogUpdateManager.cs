using System.IO;
using System.IO.Compression;
using System.Text.Json;
using LazyForza.Storage;
using LazyForza.Update;

namespace LazyForza.App;

internal sealed class OfficialTrackCatalogUpdateManager : IDisposable
{
    private const string IgnoredVersionSetting = "tracks.ignoredPlaygroundCatalogVersion";
    private const string ManifestFile = "manifest.json";
    private const string CatalogFile = "PlaygroundOfficialTracks.json.gz";
    private readonly LazyForzaStore store;
    private readonly OfficialTrackCatalogClient client;
    private readonly string cachePath;

    internal OfficialTrackCatalogUpdateManager(LazyForzaStore store, DataDirectoryService directories, OfficialTrackCatalogClient? client = null)
    {
        this.store = store;
        this.client = client ?? new();
        cachePath = Path.Combine(directories.Root, "Cache", "official-tracks.zip");
    }

    internal PlaygroundCatalogImportResult? Active { get; private set; }
    internal OfficialTrackCatalogManifest? Pending { get; private set; }

    internal PlaygroundCatalogImportResult ApplyAtStartup(out Exception? error)
    {
        error = null;
        Pending = null;
        var active = PlaygroundOfficialTrackCatalog.EnsureImported(store);
        Active = active;
        if (!File.Exists(cachePath)) return active;

        try
        {
            using var zip = ZipFile.OpenRead(cachePath);
            var manifest = OfficialTrackCatalogManifest.Read(ReadEntry(zip, ManifestFile, 16 * 1024));
            if (IsNewer(manifest.Version, active.Version))
            {
                var document = ReadCatalog(manifest, ReadEntry(zip, CatalogFile, manifest.Bytes));
                active = PlaygroundOfficialTrackCatalog.InstallUpdate(store, document);
                Active = active;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            error = exception;
        }
        return active;
    }

    internal async Task<OfficialTrackCatalogManifest?> CheckAsync(CancellationToken token)
    {
        var manifest = await client.CheckAsync(token).ConfigureAwait(false);
        return manifest is not null && IsNewer(manifest.Version, Active?.Version) && IsNewer(manifest.Version, Pending?.Version)
            ? manifest : null;
    }

    internal bool IsIgnored(OfficialTrackCatalogManifest manifest) => store.GetAppSetting(IgnoredVersionSetting) == manifest.Version;
    internal void Ignore(OfficialTrackCatalogManifest manifest) => store.SetAppSetting(IgnoredVersionSetting, manifest.Version);

    internal async Task StageAsync(OfficialTrackCatalogManifest manifest, CancellationToken token)
    {
        if (IsIgnored(manifest) || !IsNewer(manifest.Version, Active?.Version) || !IsNewer(manifest.Version, Pending?.Version))
            throw new InvalidOperationException("This track catalog revision is already installed, staged or ignored.");
        var bytes = await client.DownloadAsync(manifest, token).ConfigureAwait(false);
        var document = ReadCatalog(manifest, bytes);
        token.ThrowIfCancellationRequested();
        store.ValidatePlaygroundUpdate(document);
        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        var temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                using (var output = zip.CreateEntry(ManifestFile, CompressionLevel.NoCompression).Open())
                    JsonSerializer.Serialize(output, manifest);
                await using var outputCatalog = zip.CreateEntry(CatalogFile, CompressionLevel.NoCompression).Open();
                await outputCatalog.WriteAsync(bytes, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, cachePath, overwrite: true);
            Pending = manifest;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static PlaygroundTrackCatalogDocument ReadCatalog(OfficialTrackCatalogManifest manifest, byte[] bytes)
    {
        manifest.Verify(bytes);
        using var stream = new MemoryStream(bytes, writable: false);
        var document = PlaygroundOfficialTrackCatalog.ReadUpdate(stream);
        if (document.Version != manifest.Version || document.Tracks.Count != manifest.TrackCount)
            throw new InvalidDataException("Official track catalog does not match the announced revision or track count.");
        return document;
    }

    private static byte[] ReadEntry(ZipArchive zip, string name, int limit)
    {
        var entry = zip.GetEntry(name);
        if (entry is null || entry.Length <= 0 || entry.Length > limit)
            throw new InvalidDataException("Invalid staged track catalog package.");
        using var stream = entry.Open();
        var bytes = new byte[checked((int)entry.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Staged track catalog exceeds its stated size.");
        return bytes;
    }

    private static bool IsNewer(string candidate, string? current) =>
        !Version.TryParse(current, out var version) || Version.Parse(candidate) > version;

    public void Dispose() => client.Dispose();
}
