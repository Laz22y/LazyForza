using System.Text.Json;
using LazyForza.Domain;

namespace LazyForza.Storage;

/// <summary>Immutable for a running session. Browsing a map never changes the driving world.</summary>
public sealed record WorldSettings(string DrivingWorldId = TrackWorld.Japan, bool EnableDlc1 = false, bool EnableDlc2 = false)
{
    public bool IsEnabled(string id) => id switch
    {
        TrackWorld.Japan => true,
        TrackWorld.Dlc1 => EnableDlc1,
        TrackWorld.Dlc2 => EnableDlc2,
        _ => false
    };

    public IEnumerable<string> EnabledWorlds()
    {
        yield return TrackWorld.Japan;
        if (EnableDlc1) yield return TrackWorld.Dlc1;
        if (EnableDlc2) yield return TrackWorld.Dlc2;
    }
}

public sealed partial class LazyForzaStore
{
    private const string WorldsKey = "tracks.worldSettings";
    public WorldSettings Worlds { get; }
    public string DrivingWorldId => Worlds.DrivingWorldId;

    private WorldSettings ReadWorldSettings()
    {
        if (GetAppSetting(WorldsKey) is { } json)
        {
            try
            {
                var value = JsonSerializer.Deserialize<WorldSettings>(json);
                if (value is not null && value.IsEnabled(value.DrivingWorldId)) return value;
            }
            catch (JsonException) { }
        }
        return new();
    }

    public void SetWorldsForNextStartup(WorldSettings settings)
    {
        if (!settings.IsEnabled(settings.DrivingWorldId))
            throw new ArgumentException("Driving world must be enabled.", nameof(settings));
        SetAppSetting(WorldsKey, JsonSerializer.Serialize(settings));
    }

    public IReadOnlyList<TrackSummary> DrivingTracks(string? source = null) => ListTracks(source, DrivingWorldId);
}
