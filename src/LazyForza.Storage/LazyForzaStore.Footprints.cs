using System.Text.Json;
using LazyForza.Domain;

namespace LazyForza.Storage;

public sealed partial class LazyForzaStore
{
    public void SaveFootprintSummary(FootprintSummary value) => database.Execute(
        $"INSERT INTO Footprints(Id,StartedAt,EndedAt,CarOrdinal,Payload) VALUES({Quote(value.Id.ToString())},{Quote(value.StartedAt.ToUniversalTime().ToString("O"))},{Quote(value.EndedAt.ToUniversalTime().ToString("O"))},{value.CarOrdinal},{Quote(JsonSerializer.Serialize(value))}) " +
        "ON CONFLICT(Id) DO UPDATE SET EndedAt=excluded.EndedAt,Payload=excluded.Payload;");

    public IReadOnlyList<FootprintSummary> ListFootprints(DateTimeOffset from, DateTimeOffset to, int? carOrdinal = null, string? worldId = null) =>
        database.QueryRows($"SELECT Payload FROM Footprints WHERE StartedAt < {Quote(to.ToUniversalTime().ToString("O"))} AND EndedAt >= {Quote(from.ToUniversalTime().ToString("O"))}" +
            (carOrdinal is null ? "" : $" AND CarOrdinal={carOrdinal.Value}") + " ORDER BY StartedAt;")
            .Select(row => JsonSerializer.Deserialize<FootprintSummary>(row[0]!)!)
            .Where(s => worldId is null || s.MapId == worldId).ToArray();
}
