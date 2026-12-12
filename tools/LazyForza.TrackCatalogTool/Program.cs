using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using LazyForza.Domain;
using LazyForza.Storage;

if (args.Length < 2)
{
    Usage();
    return 1;
}

return args[0].ToLowerInvariant() switch
{
    "inventory" => Inventory(args[1]),
    "install" => Install(args[1]),
    "setting" when args.Length >= 3 => Setting(args[1], args[2]),
    "rank-prefix" when args.Length >= 3 && Guid.TryParse(args[2], out var targetId) =>
        RankPrefix(args[1], targetId),
    "export" when args.Length >= 4 => Export(args[1], args[2], args[3]),
    "append" when args.Length >= 5 => Append(args[1], args[2], args[3], args[4..].Select(Guid.Parse).ToArray()),
    "create-world" when args.Length == 7 => Append(args[1], args[3], args[4], [Guid.Parse(args[5])],
        new("0.0.0.0", DateTimeOffset.UtcNow, "fh6_udp_live", []) { WorldId = TrackWorld.Require(args[2]) }, args[6]),
    "append-online" when args.Length == 7 => Append(args[1], args[3], args[4], [Guid.Parse(args[5])], ReadUpdateFile(args[2]), args[6]),
    "prepare-release" when args.Length == 3 => PrepareRelease(args[1], args[2]),
    "verify" => Verify(args[1]),
    _ => InvalidUsage()
};

static int Inventory(string databasePath)
{
    using var store = new LazyForzaStore(databasePath);
    var tracks = store.ListTracks();
    Console.WriteLine($"Schema={store.SchemaVersion} Tracks={tracks.Count} Laps={store.CountLaps()}");
    foreach (var summary in tracks)
    {
        var loaded = store.LoadTrack(summary.Id);
        Console.WriteLine(
            $"{summary.Id}\t{loaded?.Track.Source}\t{summary.LayoutKind}\t{summary.CatalogKind}\t" +
            $"{summary.Length:0.0}m\t{loaded?.Track.Points.Count ?? 0} points\t{loaded?.Sectors.Count ?? 0} sectors\t" +
            $"{summary.Laps} laps\t{summary.Category ?? "-"}\t{summary.Name}");
    }

    return 0;
}

static int Install(string databasePath)
{
    using var store = new LazyForzaStore(databasePath);
    var beforeTracks = store.CountTracks();
    var beforeLaps = store.CountLaps();
    var result = PlaygroundOfficialTrackCatalog.EnsureImported(store);
    Console.WriteLine(
        $"Installed catalog {result.Version}: refreshed={result.ImportedTracks}, official={store.CountTracks(TrackCatalogKind.PlaygroundOfficial)}, " +
        $"tracks={beforeTracks}->{store.CountTracks()}, laps={beforeLaps}->{store.CountLaps()}");
    return 0;
}

static int Setting(string databasePath, string key)
{
    using var store = new LazyForzaStore(databasePath);
    Console.WriteLine($"{key}={store.GetAppSetting(key) ?? "<null>"}");
    return 0;
}

static int RankPrefix(string databasePath, Guid targetId)
{
    using var store = new LazyForzaStore(databasePath);
    var target = store.LoadTrack(targetId)?.Track
        ?? throw new InvalidOperationException($"Target track {targetId} was not found.");
    var targetPrefix = Prefix(target.Points, 350);
    var ranked = store.ListTracks("fh6_udp_live", target.WorldId)
        .Select(summary => (Summary: summary, Track: store.LoadTrack(summary.Id)?.Track))
        .Where(item => item.Track is not null)
        .Select(item => (
            item.Summary,
            StartMeters: Distance(target.Points[0], item.Track!.Points[0]),
            PrefixMeanMeters: MeanNearestDistance(targetPrefix, Prefix(item.Track.Points, 420))))
        .OrderBy(item => item.PrefixMeanMeters)
        .ThenBy(item => item.StartMeters)
        .Take(12)
        .ToArray();
    Console.WriteLine($"Prefix ranking for {target.Name} ({target.Id})");
    foreach (var candidate in ranked)
        Console.WriteLine(
            $"{candidate.PrefixMeanMeters,8:0.0}m mean\t{candidate.StartMeters,8:0.0}m start\t" +
            $"{candidate.Summary.Category}\t{candidate.Summary.Name}\t{candidate.Summary.Id}");
    return 0;
}

static IReadOnlyList<TrackPoint> Prefix(IReadOnlyList<TrackPoint> points, double maximumS)
{
    var prefix = points.Where(point => point.S <= maximumS).ToArray();
    return prefix.Length > 0 ? prefix : points.Take(Math.Min(points.Count, 80)).ToArray();
}

static double MeanNearestDistance(IReadOnlyList<TrackPoint> source, IReadOnlyList<TrackPoint> candidate)
{
    if (source.Count == 0 || candidate.Count == 0) return double.PositiveInfinity;
    var stride = Math.Max(1, source.Count / 50);
    var distances = new List<double>();
    for (var index = 0; index < source.Count; index += stride)
        distances.Add(candidate.Min(point => Distance(source[index], point)));
    return distances.Average();
}

static double Distance(TrackPoint left, TrackPoint right)
{
    var dx = left.X - right.X;
    var dy = left.Y - right.Y;
    var dz = left.Z - right.Z;
    return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
}

static int Export(string databasePath, string outputPath, string catalogVersion)
{
    if (!Regex.IsMatch(catalogVersion, @"^\d{4}\.\d{2}\.\d{2}\.\d+$"))
        throw new ArgumentException(
            $"Catalog version must use YYYY.MM.DD.revision format: {catalogVersion}",
            nameof(catalogVersion));

    using var store = new LazyForzaStore(databasePath);
    var entries = store.ListTracks("fh6_udp_live", TrackWorld.Japan)
        .Select(summary => store.LoadTrack(summary.Id)
            ?? throw new InvalidOperationException($"Track {summary.Id} could not be loaded."))
        .Select(loaded =>
        {
            var (category, displayName) = ResolveOfficialIdentity(loaded.Track);
            return new PlaygroundTrackCatalogEntry(
                loaded.Track with
                {
                    Name = displayName,
                    CatalogKind = TrackCatalogKind.PlaygroundOfficial,
                    Category = category
                },
                loaded.Sectors);
        })
        .OrderBy(entry => entry.Track.Category, StringComparer.Ordinal)
        .ThenBy(entry => entry.Track.Name, StringComparer.Ordinal)
        .ToArray();

    if (entries.Length == 0)
        throw new InvalidOperationException("No fh6_udp_live tracks were found; refusing to produce an empty catalog.");
    if (entries.Select(entry => entry.Track.Id).Distinct().Count() != entries.Length)
        throw new InvalidOperationException("The official catalog contains duplicate track IDs.");

    var document = new PlaygroundTrackCatalogDocument(
        catalogVersion,
        DateTimeOffset.UtcNow,
        "Player-recorded FH6 Playground official events (excluding Showcase and Wristband events)",
        entries);
    var fullOutputPath = Path.GetFullPath(outputPath);
    Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
    using (var file = File.Create(fullOutputPath))
    using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
    {
        JsonSerializer.Serialize(gzip, document);
    }

    Console.WriteLine(
        $"Exported {entries.Length} tracks, {entries.Sum(entry => entry.Track.Points.Count):N0} points and " +
        $"{entries.Sum(entry => entry.Sectors.Count):N0} sectors to {fullOutputPath}");
    return Verify(fullOutputPath);
}

static int Append(string databasePath, string outputPath, string catalogVersion, Guid[] trackIds,
    PlaygroundTrackCatalogDocument? baseDocument = null, string? englishName = null)
{
    if (!Regex.IsMatch(catalogVersion, @"^\d{4}\.\d{2}\.\d{2}\.\d+$"))
        throw new ArgumentException("Catalog version must use YYYY.MM.DD.revision format.");
    using var store = new LazyForzaStore(databasePath);
    var existing = baseDocument ?? PlaygroundOfficialTrackCatalog.LoadEmbedded();
    if (baseDocument is not null && (Version.Parse(catalogVersion) <= Version.Parse(existing.Version) || string.IsNullOrWhiteSpace(englishName)))
        throw new ArgumentException("Online append needs a newer catalog revision and an English route name.");
    var entries = existing.Tracks.ToList();
    foreach (var id in trackIds.Distinct())
    {
        if (entries.Any(entry => entry.Track.Id == id)) throw new InvalidOperationException($"Track already exists: {id}");
        var saved = store.LoadTrack(id) ?? throw new InvalidOperationException($"Track not found: {id}");
        if (saved.Track.WorldId != existing.WorldId) throw new InvalidDataException("Cannot mix track worlds.");
        if (saved.Track.Source != "fh6_udp_live" || saved.Track.IsRecordOnly || saved.Track.TimingKind != TrackTimingKind.GameEvent)
            throw new InvalidOperationException("Only explicitly selected, enrolled live game routes can enter the official catalog.");
        var (category, name) = ResolveOfficialIdentity(saved.Track);
        entries.Add(new(saved.Track with { Name = name, Category = category, CatalogKind = TrackCatalogKind.PlaygroundOfficial }, saved.Sectors)
            { EnglishName = englishName?.Trim() });
    }
    var document = existing with { Version = catalogVersion, GeneratedAt = DateTimeOffset.UtcNow, Tracks = entries };
    var fullPath = Path.GetFullPath(outputPath);
    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
    using (var file = File.Create(fullPath))
    using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize)) JsonSerializer.Serialize(gzip, document);
    return Verify(fullPath);
}

static PlaygroundTrackCatalogDocument ReadUpdateFile(string path)
{
    using var file = File.OpenRead(path);
    return PlaygroundOfficialTrackCatalog.ReadUpdate(file);
}

static int PrepareRelease(string catalogPath, string outputDirectory)
{
    using var source = File.OpenRead(catalogPath);
    if (source.Length is < 1 or > 16 * 1024 * 1024)
        throw new InvalidDataException("Compressed catalog size is outside the limit for the online client.");
    var gzip = new byte[checked((int)source.Length)];
    source.ReadExactly(gzip);
    using var snapshot = new MemoryStream(gzip, writable: false);
    var catalog = PlaygroundOfficialTrackCatalog.ReadUpdate(snapshot);
    if (catalog.Version.Length < 12 || !DateOnly.TryParseExact(catalog.Version[..10], "yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out _) || catalog.Version[10] != '.')
        throw new InvalidDataException("Catalog revision must use YYYY.MM.DD.revision format.");
    Directory.CreateDirectory(outputDirectory);
    var fileName = "PlaygroundOfficialTracks.json.gz";
    var manifest = new
    {
        schemaVersion = catalog.WorldId == TrackWorld.Japan ? 1 : 2,
        worldId = catalog.WorldId,
        version = catalog.Version,
        trackCount = catalog.Tracks.Count,
        bytes = gzip.Length,
        sha256 = Convert.ToHexString(SHA256.HashData(gzip))
    };
    File.WriteAllBytes(Path.Combine(outputDirectory, fileName), gzip);
    File.WriteAllText(Path.Combine(outputDirectory, "manifest.json"),
        JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    var tag = catalog.WorldId == TrackWorld.Japan ? "official-tracks" : $"official-tracks-{catalog.WorldId}";
    Console.WriteLine($"Prepared {tag}-{catalog.Version}: {catalog.Tracks.Count} tracks, {fileName}, SHA-256 {manifest.sha256}");
    return 0;
}

static (string Category, string DisplayName) ResolveOfficialIdentity(TrackTemplate track)
{
    if (track.CatalogKind == TrackCatalogKind.PlaygroundOfficial &&
        !string.IsNullOrWhiteSpace(track.Category) &&
        !track.Name.Contains('|'))
    {
        return (track.Category.Trim(), track.Name.Trim());
    }

    return SplitOfficialName(track.Name);
}

static int Verify(string inputPath)
{
    using var file = File.OpenRead(inputPath);
    using var gzip = new GZipStream(file, CompressionMode.Decompress);
    var document = JsonSerializer.Deserialize<PlaygroundTrackCatalogDocument>(gzip)
        ?? throw new InvalidOperationException("Catalog deserialization returned null.");
    var duplicateIds = document.Tracks
        .GroupBy(entry => entry.Track.Id)
        .Where(group => group.Count() > 1)
        .Select(group => group.Key)
        .ToArray();
    var invalidTracks = document.Tracks
        .Where(entry =>
            entry.Track.WorldId != document.WorldId || !TrackWorld.IsKnown(document.WorldId) ||
            entry.Track.CatalogKind != TrackCatalogKind.PlaygroundOfficial ||
            string.IsNullOrWhiteSpace(entry.Track.Category) ||
            entry.Track.Points.Count < 4 ||
            entry.Sectors.Count == 0)
        .Select(entry => entry.Track.Name)
        .ToArray();
    if (duplicateIds.Length > 0 || invalidTracks.Length > 0)
        throw new InvalidOperationException(
            $"Catalog validation failed. Duplicate IDs={duplicateIds.Length}; invalid tracks={string.Join(", ", invalidTracks)}");

    Console.WriteLine(
        $"Verified version {document.Version}: {document.Tracks.Count} tracks, " +
        $"{document.Tracks.Sum(entry => entry.Track.Points.Count):N0} points, " +
        $"{document.Tracks.Sum(entry => entry.Sectors.Count):N0} sectors.");
    foreach (var group in document.Tracks.GroupBy(entry => entry.Track.Category).OrderBy(group => group.Key))
        Console.WriteLine($"{group.Key}: {group.Count()}");
    return 0;
}

static (string Category, string DisplayName) SplitOfficialName(string name)
{
    var separator = name.IndexOf('|');
    if (separator < 0) return ("其他", name.Trim());
    var category = name[..separator].Trim();
    var displayName = name[(separator + 1)..].Trim();
    return (
        string.IsNullOrWhiteSpace(category) ? "其他" : category,
        string.IsNullOrWhiteSpace(displayName) ? name.Trim() : displayName);
}

static int InvalidUsage()
{
    Usage();
    return 1;
}

static void Usage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool inventory <lazyforza.db>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool install <lazyforza.db>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool setting <lazyforza.db> <key>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool rank-prefix <lazyforza.db> <track-id>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool export <lazyforza.db> <catalog.json.gz> <YYYY.MM.DD.revision>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool append <snapshot.db> <catalog.json.gz> <YYYY.MM.DD.revision> <track-id> [track-id...]");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool create-world <snapshot.db> <fh6-dlc1|fh6-dlc2> <output.json.gz> <YYYY.MM.DD.revision> <track-id> <english-name>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool append-online <snapshot.db> <published-base.json.gz> <output.json.gz> <YYYY.MM.DD.revision> <track-id> <english-name>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool prepare-release <catalog.json.gz> <output-directory>");
    Console.Error.WriteLine("  LazyForza.TrackCatalogTool verify <catalog.json.gz>");
}
