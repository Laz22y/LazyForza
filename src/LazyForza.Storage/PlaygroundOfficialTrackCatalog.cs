using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using LazyForza.Domain;

namespace LazyForza.Storage;

public static class PlaygroundOfficialTrackCatalog
{
    public const string DisplayName = "Playground 官方赛事";
    internal const string CatalogVersionSetting = "tracks.playgroundOfficialCatalogVersion";
    internal const string CatalogNamesSetting = "tracks.playgroundOfficialCatalogEnglishNames";
    internal const string CatalogNamesByIdSetting = "tracks.playgroundOfficialEnglishNamesById";
    internal const string CatalogCountSetting = "tracks.playgroundOfficialCatalogCount";
    private const string ResourceName = "LazyForza.Storage.Assets.PlaygroundOfficialTracks.json.gz";
    private const int MaximumCatalogBytes = 96 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static PlaygroundCatalogImportResult EnsureImported(LazyForzaStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var document = LoadEmbedded();
        var installedVersion = store.GetAppSetting(CatalogVersionSetting);
        var installedCount = store.CountTracks(TrackCatalogKind.PlaygroundOfficial, TrackWorld.Japan);
        var expectedCount = int.TryParse(store.GetAppSetting(CatalogCountSetting), out var count) ? count : document.Tracks.Count;
        if (Version.TryParse(installedVersion, out var version) && version >= Version.Parse(document.Version) &&
            installedCount >= Math.Max(expectedCount, document.Tracks.Count))
        {
            return new PlaygroundCatalogImportResult(installedVersion!, installedCount, 0);
        }

        return store.ImportPlaygroundCatalog(document, online: false);
    }

    public static PlaygroundCatalogImportResult InstallUpdate(LazyForzaStore store, PlaygroundTrackCatalogDocument document) =>
        store.ImportPlaygroundCatalog(document, online: true);

    public static PlaygroundCatalogImportResult? Installed(LazyForzaStore store, string worldId)
    {
        var revision = store.GetAppSetting(TrackWorld.Key(CatalogVersionSetting, worldId));
        var count = store.CountTracks(TrackCatalogKind.PlaygroundOfficial, worldId);
        return Version.TryParse(revision, out _) && count > 0 &&
            int.TryParse(store.GetAppSetting(TrackWorld.Key(CatalogCountSetting, worldId)), out var expected) && count >= expected
            ? new(revision, count, 0) { WorldId = worldId } : null;
    }

    public static IReadOnlyDictionary<string, string> GetEnglishNames(LazyForzaStore store, string worldId = TrackWorld.Japan)
    {
        if (store.GetAppSetting(TrackWorld.Key(CatalogNamesSetting, worldId)) is { } json)
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(); }
            catch (JsonException) { }
        }
        return new Dictionary<string, string>();
    }

    public static IReadOnlyDictionary<Guid, string> GetEnglishNamesById(LazyForzaStore store, string worldId)
    {
        if (store.GetAppSetting(TrackWorld.Key(CatalogNamesByIdSetting, worldId)) is { } json)
        {
            try { return JsonSerializer.Deserialize<Dictionary<Guid, string>>(json) ?? new(); }
            catch (JsonException) { }
        }
        return new Dictionary<Guid, string>();
    }

    public static PlaygroundTrackCatalogDocument LoadEmbedded()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded track catalog resource: {ResourceName}");
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<PlaygroundTrackCatalogDocument>(gzip, JsonOptions)
            ?? throw new InvalidOperationException("The embedded Playground official track catalog is empty or invalid.");
    }

    public static PlaygroundTrackCatalogDocument ReadUpdate(Stream source)
    {
        using var gzip = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true);
        using var contents = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = gzip.Read(buffer)) != 0)
        {
            if (contents.Length + read > MaximumCatalogBytes) throw new InvalidDataException("Expanded track catalog is too large.");
            contents.Write(buffer, 0, read);
        }
        var document = JsonSerializer.Deserialize<PlaygroundTrackCatalogDocument>(
            contents.GetBuffer().AsSpan(0, checked((int)contents.Length)), JsonOptions);
        if (document?.Tracks is not { Count: > 0 and <= 512 } || !TrackWorld.IsKnown(document.WorldId) ||
            !Version.TryParse(document.Version, out var revision) || revision.Revision < 1 ||
            document.Tracks.Any(entry => entry is null || !ValidEntry(entry) || entry.Track.WorldId != document.WorldId) ||
            document.Tracks.Select(entry => entry.Track.Id).Distinct().Count() != document.Tracks.Count)
            throw new InvalidDataException("Invalid official track catalog snapshot.");
        return document;
    }

    private static bool ValidEntry(PlaygroundTrackCatalogEntry entry)
    {
        if (entry.Track is not { CatalogKind: TrackCatalogKind.PlaygroundOfficial, Source: "fh6_udp_live",
                TimingKind: TrackTimingKind.GameEvent, IsRecordOnly: false, Points.Count: >= 4 } track ||
            track.Id == Guid.Empty || string.IsNullOrWhiteSpace(track.Name) || track.Name.Length > 128 ||
            track.Name.Contains('|') || string.IsNullOrWhiteSpace(track.Category) || track.Category.Length > 40 ||
            entry.EnglishName is { Length: > 128 } || !Enum.IsDefined(track.LayoutKind) ||
            !double.IsFinite(track.LengthMeters) || track.LengthMeters <= 0 || !double.IsFinite(track.MatchingToleranceMeters) ||
            entry.Sectors is not { Count: > 0 }) return false;

        return track.Points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z) &&
                double.IsFinite(p.S) && double.IsFinite(p.TangentX) && double.IsFinite(p.TangentZ)) &&
            entry.Sectors.All(s => s is not null && s.TrackId == track.Id && double.IsFinite(s.StartS) &&
                double.IsFinite(s.EndS) && s.StartS >= 0 && s.EndS > s.StartS && s.EndS <= track.LengthMeters + 0.1 &&
                Enum.IsDefined(s.FeatureType)) &&
            entry.Sectors.Select(s => (s.SectorSchemaVersion, s.Index)).Distinct().Count() == entry.Sectors.Count;
    }
}

public sealed record PlaygroundCatalogImportResult(string Version, int TotalTracks, int ImportedTracks)
{
    public string WorldId { get; init; } = TrackWorld.Japan;
}

public sealed record PlaygroundTrackCatalogDocument(
    string Version,
    DateTimeOffset GeneratedAt,
    string Source,
    IReadOnlyList<PlaygroundTrackCatalogEntry> Tracks)
{
    public string WorldId { get; init; } = TrackWorld.Japan;
}

public sealed record PlaygroundTrackCatalogEntry(
    TrackTemplate Track,
    IReadOnlyList<SectorDefinition> Sectors)
{
    public string? EnglishName { get; init; }
}
