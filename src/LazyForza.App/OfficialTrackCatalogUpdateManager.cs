using System.IO;
using System.IO.Compression;
using System.Text.Json;
using LazyForza.Domain;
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
    private readonly string cacheDirectory;
    private readonly Dictionary<string, PlaygroundCatalogImportResult> activeCatalogs = [];
    private readonly Dictionary<string, OfficialTrackCatalogManifest> staged = [];

    private string CacheFile(string id) => Path.Combine(cacheDirectory, TrackWorld.Key("official-tracks", id) + ".zip");

    internal OfficialTrackCatalogUpdateManager(LazyForzaStore store, DataDirectoryService directories, OfficialTrackCatalogClient? client = null)
    {
        this.store = store;
        this.client = client ?? new();
        cacheDirectory = Path.Combine(directories.Root, "Cache");
    }

    internal PlaygroundCatalogImportResult? Active => activeCatalogs.GetValueOrDefault(TrackWorld.Japan);
    internal OfficialTrackCatalogManifest? Pending => staged.Values.FirstOrDefault();
    internal IReadOnlyDictionary<string, PlaygroundCatalogImportResult> Installed => activeCatalogs;
    internal IReadOnlyCollection<OfficialTrackCatalogManifest> Staged => staged.Values;

    internal PlaygroundCatalogImportResult ApplyAtStartup(out Exception? error)
    {
        error = null;
        staged.Clear();
        activeCatalogs.Clear();
        activeCatalogs[TrackWorld.Japan] = PlaygroundOfficialTrackCatalog.EnsureImported(store);
        foreach (var id in store.Worlds.EnabledWorlds())
        {
            if (id != TrackWorld.Japan && PlaygroundOfficialTrackCatalog.Installed(store, id) is { } installed)
                activeCatalogs[id] = installed;
            try { ApplyCache(id); }
            catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                error ??= exception;
            }
        }
        return activeCatalogs[TrackWorld.Japan];
    }

    private void ApplyCache(string worldId)
    {
        var cachePath = CacheFile(worldId);
        if (!File.Exists(cachePath)) return;
        using var zip = ZipFile.OpenRead(cachePath);
        var manifest = OfficialTrackCatalogManifest.Read(ReadEntry(zip, ManifestFile, 16 * 1024));
        if (manifest.WorldId != worldId) throw new InvalidDataException("Wrong cache for track world.");
        if (!IsNewer(manifest.Version, activeCatalogs.GetValueOrDefault(worldId)?.Version)) return;
        var document = ReadCatalog(manifest, ReadEntry(zip, CatalogFile, manifest.Bytes));
        activeCatalogs[worldId] = PlaygroundOfficialTrackCatalog.InstallUpdate(store, document);
    }

    private bool CanStage(OfficialTrackCatalogManifest offer) => store.Worlds.IsEnabled(offer.WorldId) &&
        IsNewer(offer.Version, activeCatalogs.GetValueOrDefault(offer.WorldId)?.Version) &&
        IsNewer(offer.Version, staged.GetValueOrDefault(offer.WorldId)?.Version);

    internal async Task<OfficialTrackCatalogManifest?> CheckAsync(CancellationToken token, string worldId = TrackWorld.Japan)
    {
        if (!store.Worlds.IsEnabled(worldId)) return null;
        var manifest = await client.CheckAsync(token, worldId).ConfigureAwait(false);
        return manifest is not null && CanStage(manifest) ? manifest : null;
    }

    internal bool IsIgnored(OfficialTrackCatalogManifest manifest) => store.GetAppSetting(TrackWorld.Key(IgnoredVersionSetting, manifest.WorldId)) == manifest.Version;
    internal void Ignore(OfficialTrackCatalogManifest manifest) => store.SetAppSetting(TrackWorld.Key(IgnoredVersionSetting, manifest.WorldId), manifest.Version);

    internal async Task StageAsync(OfficialTrackCatalogManifest manifest, CancellationToken token)
    {
        if (IsIgnored(manifest) || !CanStage(manifest))
            throw new InvalidOperationException("This track catalog revision is already installed, staged or ignored.");
        var bytes = await client.DownloadAsync(manifest, token).ConfigureAwait(false);
        var document = ReadCatalog(manifest, bytes);
        token.ThrowIfCancellationRequested();
        store.ValidatePlaygroundUpdate(document);
        var cachePath = CacheFile(manifest.WorldId);
        Directory.CreateDirectory(cacheDirectory);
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
            staged[manifest.WorldId] = manifest;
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
        if (document.WorldId != manifest.WorldId || document.Version != manifest.Version || document.Tracks.Count != manifest.TrackCount)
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
