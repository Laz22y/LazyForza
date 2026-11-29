using System.IO;
using System.Text.Json;
using LazyForza.Seasonal;

namespace LazyForza.SeasonalPreview;

public sealed class SeasonalUnitPreferences(string path)
{
    private sealed record Preferences(string Units);
    public SeasonalUnitSystem Read()
    {
        try
        {
            var preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if (Enum.TryParse<SeasonalUnitSystem>(preferences?.Units, true, out var units) && Enum.IsDefined(units)) return units;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return SeasonalUnitSystem.Metric;
    }
    public void Save(SeasonalUnitSystem units)
    {
        if (!Enum.IsDefined(units)) throw new ArgumentOutOfRangeException(nameof(units));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Preferences(units.ToString())));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
