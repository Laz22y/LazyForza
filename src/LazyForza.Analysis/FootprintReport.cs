using LazyForza.Domain;

namespace LazyForza.Analysis;

public enum FootprintPeriod { Day, Week, Month, Year, Custom }

/// <summary>Calendar dates in the recording's local time; End is exclusive.</summary>
public sealed record FootprintRange(DateOnly Start, DateOnly End, FootprintPeriod Period)
{
    public static FootprintRange Create(FootprintPeriod period, DateOnly anchor, DateOnly? customEnd = null)
    {
        var start = period switch
        {
            FootprintPeriod.Week => anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7),
            FootprintPeriod.Month => new(anchor.Year, anchor.Month, 1),
            FootprintPeriod.Year => new(anchor.Year, 1, 1),
            _ => anchor
        };
        var end = period switch
        {
            FootprintPeriod.Week => start.AddDays(7),
            FootprintPeriod.Month => start.AddMonths(1),
            FootprintPeriod.Year => start.AddYears(1),
            FootprintPeriod.Custom => (customEnd ?? anchor).AddDays(1),
            _ => start.AddDays(1)
        };
        if (end <= start) throw new ArgumentException("The end date must follow the start date.");
        return new(start, end, period);
    }

    public bool Contains(DateOnly date) => date >= Start && date < End;
    public bool MonthlyBuckets => Period == FootprintPeriod.Year || End.DayNumber - Start.DayNumber > 62;
    // UTC query bounds include every legal recorded UTC offset, including after a timezone change.
    public DateTimeOffset QueryFrom => new DateTimeOffset(Start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(-14);
    public DateTimeOffset QueryTo => new DateTimeOffset(End.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(14);
}

public sealed record FootprintBucket(DateOnly Start, DateOnly End, double DistanceMeters, double MovingSeconds, bool HasRecords, bool IsFuture);
public sealed record FootprintVehicle(int Ordinal, double DistanceMeters, double MovingSeconds);
public sealed record FootprintInterval(DateTime Start, DateTime End);

/// <summary>Uses recorded totals, never remeasures simplified map geometry or snaps to roads.</summary>
public sealed record FootprintReport(FootprintRange Range, DateOnly Through, IReadOnlyList<FootprintSummary> Records,
    double DistanceMeters, double MovingSeconds, int ActiveDays, IReadOnlyList<FootprintVehicle> Vehicles,
    IReadOnlyList<FootprintBucket> Buckets, IReadOnlyList<FootprintInterval> Intervals)
{
    public static DateOnly LocalDate(FootprintSummary summary) => DateOnly.FromDateTime(LocalStart(summary));
    private static DateTime LocalStart(FootprintSummary summary) => summary.StartedAt.ToOffset(TimeSpan.FromMinutes(summary.UtcOffsetMinutes)).DateTime;
    public static bool IsUsable(FootprintSummary summary, string worldId = TrackWorld.Japan) => TrackWorld.IsKnown(worldId) && summary.MapId == worldId && summary.Source == TelemetrySourceKind.Live &&
        summary.UtcOffsetMinutes is >= -840 and <= 840 && summary.EndedAt >= summary.StartedAt &&
        double.IsFinite(summary.DistanceMeters) && summary.DistanceMeters >= 0 && double.IsFinite(summary.MovingSeconds) && summary.MovingSeconds >= 0 &&
        (summary.DistanceMeters > 0 || summary.MovingSeconds > 0);

    public static FootprintReport Create(IEnumerable<FootprintSummary> summaries, FootprintRange range, DateOnly today,
        string worldId = TrackWorld.Japan)
    {
        var records = summaries.Where(s => IsUsable(s, worldId))
            .Where(s => range.Contains(LocalDate(s)) && LocalDate(s) <= today)
            .GroupBy(s => s.Id).Select(g => g.MaxBy(s => s.EndedAt)!).OrderBy(s => s.StartedAt).ToArray();
        var vehicles = records.GroupBy(s => s.CarOrdinal).Select(g => new FootprintVehicle(g.Key, g.Sum(s => s.DistanceMeters), g.Sum(s => s.MovingSeconds)))
            .OrderByDescending(v => v.DistanceMeters).ThenByDescending(v => v.MovingSeconds).ThenBy(v => v.Ordinal).ToArray();
        var byDay = records.GroupBy(LocalDate).ToDictionary(g => g.Key, g => g.ToArray());
        var buckets = new List<FootprintBucket>();
        for (var date = range.Start; date < range.End;)
        {
            var next = range.MonthlyBuckets ? new DateOnly(date.Year, date.Month, 1).AddMonths(1) : date.AddDays(1);
            if (next > range.End) next = range.End;
            var items = byDay.Where(g => g.Key >= date && g.Key < next).SelectMany(g => g.Value).ToArray();
            buckets.Add(new(date, next, items.Sum(s => s.DistanceMeters), items.Sum(s => s.MovingSeconds), items.Length > 0, date > today));
            date = next;
        }
        var intervals = new List<FootprintInterval>();
        foreach (var record in records.OrderBy(LocalStart))
        {
            var interval = new FootprintInterval(LocalStart(record), record.EndedAt.ToOffset(TimeSpan.FromMinutes(record.UtcOffsetMinutes)).DateTime);
            if (interval.End <= interval.Start) continue;
            if (intervals.Count > 0 && interval.Start.Date == intervals[^1].Start.Date && interval.Start <= intervals[^1].End.AddSeconds(2))
                intervals[^1] = intervals[^1] with { End = interval.End > intervals[^1].End ? interval.End : intervals[^1].End };
            else intervals.Add(interval);
        }
        var through = range.End.AddDays(-1) < today ? range.End.AddDays(-1) : today;
        return new(range, through, records, records.Sum(s => s.DistanceMeters), records.Sum(s => s.MovingSeconds), byDay.Count, vehicles, buckets, intervals);
    }
}
