using System.IO;
using LazyForza.Domain;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LazyForza.Seasonal;

public sealed record SeasonalEvent
{
    public string? ActivityId { get; init; }
    public required string Type { get; init; }
    public required string Name { get; init; }
    public string Requirement { get; init; } = "";
    public string Reward { get; init; } = "";
    public string RewardKind { get; init; } = "info";
    public int? Points { get; init; }
    public int? Threshold { get; init; }
    public string Target { get; init; } = "";
    public string Restriction { get; init; } = "";
    public string RaceType { get; init; } = "";
    public string WorldId { get; init; } = TrackWorld.Japan;
    public Guid[]? RouteIds { get; init; }
    public string[] Routes { get; init; } = [];
    public string[] Chapters { get; init; } = [];
    public string SourceRequirement { get; init; } = "";
    public string? EnglishName { get; init; }
    public string? EnglishReward { get; init; }
    public string? EnglishRestriction { get; init; }
    public string[]? EnglishRoutes { get; init; }
    public string[]? EnglishChapters { get; init; }

    internal SeasonalActivityKey? ProgressKey { get; init; }
    internal DateTimeOffset AvailableFrom { get; init; }

    internal SeasonalEvent Localized(bool english) => english ? this with
    {
        Name = EnglishName ?? Name, Reward = EnglishReward ?? Reward,
        Restriction = EnglishRestriction ?? Restriction,
        Requirement = Type == "Weekly Challenge" && Chapters.Length > 0 ? (EnglishChapters ?? Chapters)[0] :
            SourceRequirement.Length == 0 ? Requirement : SourceRequirement,
        Routes = EnglishRoutes ?? Routes, Chapters = EnglishChapters ?? Chapters
    } : this;
}

public sealed record SeasonSchedule(DateTimeOffset Start, DateTimeOffset End, SeasonalEvent[] Events);
public sealed record SeasonalSeries(int Number, string Name, SeasonSchedule[] Seasons, SeasonalEvent[] Shared, string? EnglishName = null)
{
    [JsonInclude]
    internal JsonElement CoverSha256 { get; init; }

    internal string? CoverHash => CoverSha256.ValueKind == JsonValueKind.String &&
        CoverSha256.GetString() is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit) ? hash.ToLowerInvariant() : null;

    internal string Title(bool english) => english ? EnglishName ?? Name : Name;
}

public sealed record SeasonBoard(DateTimeOffset Start, DateTimeOffset End, SeasonalEvent[] Events, SeasonalEvent[] Shared);

public sealed class SeasonalCatalog
{
    private sealed record Document(int SchemaVersion, SeasonalSeries[] Series);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        Converters = { new ScheduleTimeConverter() }
    };
    private sealed class ScheduleTimeConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: >= 20 } value &&
                (value.EndsWith('Z') || value[^6] is '+' or '-') && reader.TryGetDateTimeOffset(out var time))
                return time;
            throw new JsonException("A seasonal boundary requires an ISO 8601 timestamp with an explicit offset.");
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }
    public IReadOnlyList<SeasonalSeries> Series { get; }
    private SeasonalCatalog(SeasonalSeries[] series) => Series = Array.AsReadOnly(series);

    public static SeasonalCatalog Read(Stream stream)
    {
        var data = JsonSerializer.Deserialize<Document>(stream, Options);
        if (data is not { SchemaVersion: 1, Series.Length: > 0 } ||
            data.Series.Any(s => s is null || s.Number < 1 || string.IsNullOrWhiteSpace(s.Name) ||
                s.Seasons.Length != 4 || s.Seasons.Any(w => w is null || w.Start == default || w.Start >= w.End || !ValidEvents(w.Events)) ||
                s.Seasons.Zip(s.Seasons.Skip(1)).Any(pair => pair.First.End != pair.Second.Start) || !ValidEvents(s.Shared, shared: true)) ||
            data.Series.Select(s => s.Number).Distinct().Count() != data.Series.Length)
            throw new InvalidDataException("Invalid seasonal catalog or unsupported schema version.");
        var series = data.Series.OrderBy(s => s.Seasons[0].Start).ToArray();
        if (series.Zip(series.Skip(1)).Any(pair => pair.First.Seasons[^1].End > pair.Second.Seasons[0].Start))
            throw new InvalidDataException("Overlapping playlist series.");
        return new(series);
    }

    private static bool ValidEvents(SeasonalEvent[] events, bool shared = false) => events.All(e => e is not null &&
        !string.IsNullOrWhiteSpace(e.Type) && !string.IsNullOrWhiteSpace(e.Name) && e.Points is not < 0 && e.Threshold is not < 0 &&
        ValidPoints(e) && (e.Type != "Monthly Rivals" || shared) &&
        TrackWorld.IsKnown(e.WorldId) && (e.RouteIds is null || (e.RouteIds.Length == e.Routes.Length &&
            !e.RouteIds.Contains(Guid.Empty) && e.RouteIds.Distinct().Count() == e.RouteIds.Length)) &&
        !e.Routes.Any(string.IsNullOrWhiteSpace) && !e.Chapters.Any(string.IsNullOrWhiteSpace) &&
        (e.EnglishRoutes is null || e.EnglishRoutes.Length == e.Routes.Length && !e.EnglishRoutes.Any(string.IsNullOrWhiteSpace)) &&
        (e.EnglishChapters is null || e.EnglishChapters.Length == e.Chapters.Length && !e.EnglishChapters.Any(string.IsNullOrWhiteSpace))) &&
        !events.Where(e => e.IsActivity() && !string.IsNullOrWhiteSpace(e.ActivityId))
            .GroupBy(e => e.ActivityId!.Trim(), StringComparer.Ordinal).Any(group => group.Skip(1).Any());

    private static bool ValidPoints(SeasonalEvent item) => item.Type switch
    {
        "Season Reward" or "Series Reward" => item.Threshold is > 0,
        "Monthly Rivals" => item.Points is > 0 && item.Points.Value % 4 == 0,
        _ => !item.IsActivity() || item.Points is > 0
    };

    public (SeasonalSeries Series, int Season) SelectAt(DateTimeOffset now)
    {
        var series = Series.LastOrDefault(s => s.Seasons[0].Start <= now) ?? Series[0];
        return (series, Math.Max(0, Array.FindLastIndex(series.Seasons, w => w.Start <= now)));
    }

    internal (SeasonalSeries Series, int Season)? ActiveAt(DateTimeOffset now)
    {
        var selection = SelectAt(now);
        var week = selection.Series.Seasons[selection.Season];
        return now >= week.Start && now < week.End ? selection : null;
    }

    internal static SeasonalCatalog Bundled()
    {
        using var data = typeof(SeasonalCatalog).Assembly.GetManifestResourceStream("LazyForza.Seasonal.Catalog")
            ?? throw new InvalidDataException("Bundled seasonal catalog missing.");
        return Read(data);
    }
}
