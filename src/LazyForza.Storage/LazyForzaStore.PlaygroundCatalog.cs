using System.Text.Json;
using LazyForza.Domain;

namespace LazyForza.Storage;

public sealed partial class LazyForzaStore
{
    public void ValidatePlaygroundUpdate(PlaygroundTrackCatalogDocument document)
    {
        lock (lapLibraryGate) CheckPlaygroundUpdate(document);
    }

    internal PlaygroundCatalogImportResult ImportPlaygroundCatalog(PlaygroundTrackCatalogDocument document, bool online)
    {
        lock (lapLibraryGate)
        {
            if (online) CheckPlaygroundUpdate(document);
            string Key(string key) => TrackWorld.Key(key, document.WorldId);
            var existingIds = online ? ListTracks().Select(track => track.Id).ToHashSet() : [];
            var commands = new List<string>();
            foreach (var entry in document.Tracks)
            {
                var track = entry.Track;
                var category = track.Category?.Trim();
                if (existingIds.Contains(track.Id))
                {
                    // Keep the installed geometry, sectors and revision used by existing laps.
                    var condition = $"Id={Quote(track.Id.ToString())}";
                    commands.Add($"UPDATE TrackTemplates SET Name={Quote(track.Name)},Category={Quote(category)}," +
                        $"CatalogKind='PlaygroundOfficial' WHERE {condition};");
                }
                else
                {
                    commands.Add(BuildTrackSql(track with { CatalogKind = TrackCatalogKind.PlaygroundOfficial, Category = category }, entry.Sectors));
                }
            }

            var translated = document.Tracks.Where(entry => !string.IsNullOrWhiteSpace(entry.EnglishName)).ToArray();
            var byId = translated.ToDictionary(entry => entry.Track.Id, entry => entry.EnglishName!);
            commands.Add(CatalogSettingSql(Key(PlaygroundOfficialTrackCatalog.CatalogNamesByIdSetting), JsonSerializer.Serialize(byId)));
            // Older installations and text-only labels still resolve unambiguous names within the current world.
            var names = translated
                .GroupBy(entry => entry.Track.Name, StringComparer.Ordinal)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.First().EnglishName!, StringComparer.Ordinal);
            commands.Add(CatalogSettingSql(Key(PlaygroundOfficialTrackCatalog.CatalogNamesSetting), JsonSerializer.Serialize(names)));
            commands.Add(CatalogSettingSql(Key(PlaygroundOfficialTrackCatalog.CatalogCountSetting),
                document.Tracks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            commands.Add(CatalogSettingSql(Key(PlaygroundOfficialTrackCatalog.CatalogVersionSetting), document.Version));
            database.ExecuteTransaction(commands);
            return new(document.Version, document.Tracks.Count, document.Tracks.Count) { WorldId = document.WorldId };
        }
    }

    private void CheckPlaygroundUpdate(PlaygroundTrackCatalogDocument document)
    {
        if (!TrackWorld.IsKnown(document.WorldId) || document.Tracks.Count == 0 ||
            document.Tracks.Any(e => e.Track.WorldId != document.WorldId))
            throw new InvalidDataException("Official catalog world mismatch.");
        var installedVersion = PlaygroundOfficialTrackCatalog.Installed(this, document.WorldId)?.Version;
        if (!Version.TryParse(document.Version, out var candidate) ||
            (Version.TryParse(installedVersion, out var installed) && candidate <= installed))
            throw new InvalidDataException("The official track catalog is not newer than the installed revision.");

        var entries = document.Tracks.ToDictionary(entry => entry.Track.Id);
        foreach (var summary in ListTracks())
        {
            if (!entries.TryGetValue(summary.Id, out var entry))
            {
                if (summary.WorldId == document.WorldId && summary.CatalogKind == TrackCatalogKind.PlaygroundOfficial)
                    throw new InvalidDataException($"The update omits official route {summary.Name}.");
                continue;
            }
            if (summary.WorldId != document.WorldId)
                throw new InvalidDataException("An existing track ID cannot move between worlds.");
            // Stable ID promotion is safe only when prior lap and sector references still describe this route.
            var previous = LoadTrack(summary.Id);
            if (previous is null || LapTrackRevision.Create(previous.Value.Track) != LapTrackRevision.Create(entry.Track) ||
                !previous.Value.Sectors.SequenceEqual(entry.Sectors.OrderBy(sector => sector.Index)))
                throw new InvalidDataException($"The update changes the recorded layout for {summary.Name}.");
        }
    }

    private static string CatalogSettingSql(string key, string value) =>
        $"INSERT INTO AppSettings(Key,Value,UpdatedAt) VALUES({Quote(key)},{Quote(value)},{Quote(DateTimeOffset.UtcNow.ToString("O"))}) " +
        "ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value,UpdatedAt=excluded.UpdatedAt;";
}
