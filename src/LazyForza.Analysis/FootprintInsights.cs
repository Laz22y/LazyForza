using LazyForza.Domain;

namespace LazyForza.Analysis;

public sealed record FootprintDay(DateOnly Date, double DistanceMeters, double MovingSeconds, int Vehicles);
public sealed record FootprintSession(DateTimeOffset Start, DateTimeOffset End, int UtcOffsetMinutes, int CarOrdinal, double DistanceMeters, double MovingSeconds);
public sealed record FootprintShare(int Key, double DistanceMeters, double MovingSeconds);
public sealed record FootprintStreak(DateOnly Start, DateOnly End, int Days);

/// <summary>Calendar and vehicle insights derived from original recording totals, not drawing samples.</summary>
public sealed record FootprintInsights(IReadOnlyList<FootprintDay> Days, FootprintStreak? LongestStreak,
    IReadOnlyList<FootprintSession> Sessions, FootprintSummary? FastestRecord, IReadOnlyList<double> HourlySeconds,
    IReadOnlyList<FootprintShare> Classes, IReadOnlyList<FootprintShare> Drivetrains)
{
    public static FootprintInsights Create(FootprintReport report)
    {
        var records = report.Records;
        var days = records.GroupBy(FootprintReport.LocalDate).OrderBy(g => g.Key)
            .Select(g => new FootprintDay(g.Key, g.Sum(r => r.DistanceMeters), g.Sum(r => r.MovingSeconds), g.Select(r => r.CarOrdinal).Distinct().Count())).ToArray();
        FootprintStreak? longest = null;
        for (var i = 0; i < days.Length;)
        {
            var first = i;
            while (++i < days.Length && days[i].Date.DayNumber == days[i - 1].Date.DayNumber + 1) { }
            if (longest is null || i - first > longest.Days) longest = new(days[first].Date, days[i - 1].Date, i - first);
        }
        var sessions = new List<FootprintSession>();
        foreach (var record in records.OrderBy(r => r.StartedAt))
        {
            var session = new FootprintSession(record.StartedAt, record.EndedAt, record.UtcOffsetMinutes, record.CarOrdinal, record.DistanceMeters, record.MovingSeconds);
            if (sessions.Count > 0 && sessions[^1] is var previous && previous.CarOrdinal == session.CarOrdinal && previous.UtcOffsetMinutes == session.UtcOffsetMinutes &&
                session.Start >= previous.End && session.Start - previous.End <= TimeSpan.FromSeconds(2))
                sessions[^1] = previous with { End = session.End, DistanceMeters = previous.DistanceMeters + session.DistanceMeters, MovingSeconds = previous.MovingSeconds + session.MovingSeconds };
            else sessions.Add(session);
        }
        var hours = new double[24];
        foreach (var record in records)
        {
            var start = record.StartedAt.ToOffset(TimeSpan.FromMinutes(record.UtcOffsetMinutes));
            var end = record.EndedAt.ToOffset(start.Offset);
            var seconds = (end - start).TotalSeconds;
            if (seconds <= 0) continue;
            // A chunk spans at most five minutes. Apportion only its measured moving time at hour boundaries.
            var factor = Math.Clamp(record.MovingSeconds / seconds, 0, 1);
            while (start < end)
            {
                var next = new DateTimeOffset(start.Year, start.Month, start.Day, start.Hour, 0, 0, start.Offset).AddHours(1);
                if (next > end) next = end;
                hours[start.Hour] += (next - start).TotalSeconds * factor; start = next;
            }
        }
        FootprintShare[] Shares(Func<FootprintSummary, int> key, Func<int, bool> known) => records.Where(r => known(key(r))).GroupBy(key)
            .Select(g => new FootprintShare(g.Key, g.Sum(r => r.DistanceMeters), g.Sum(r => r.MovingSeconds)))
            .Where(g => g.DistanceMeters > 0).OrderByDescending(g => g.DistanceMeters).ThenBy(g => g.Key).ToArray();
        return new(days, longest, sessions, records.Where(r => double.IsFinite(r.MaximumSpeed) && r.MaximumSpeed > 0).MaxBy(r => r.MaximumSpeed),
            hours, Shares(r => r.CarClass, PerformanceClassCatalog.IsKnown), Shares(r => r.DrivetrainType, key => key is >= 0 and <= 2));
    }
}

/// <summary>Availability uses the same eligibility and recorded local-date rules as reports.</summary>
public sealed class FootprintDateIndex
{
    private readonly SortedSet<DateOnly> dates;
    public FootprintDateIndex(IEnumerable<FootprintSummary> summaries, DateOnly today, string worldId = TrackWorld.Japan) =>
        dates = new(summaries.Where(s => FootprintReport.IsUsable(s, worldId))
        .Select(FootprintReport.LocalDate).Where(d => d <= today));
    public bool HasRecords(DateOnly date, int mode, bool week = false)
    {
        var range = FootprintRange.Create(mode == 2 ? FootprintPeriod.Year : mode == 1 ? FootprintPeriod.Month : week ? FootprintPeriod.Week : FootprintPeriod.Day, date);
        return dates.GetViewBetween(range.Start, range.End.AddDays(-1)).Count != 0;
    }
}

public sealed record FootprintElevation(double ClimbMeters, double Minimum, double Maximum)
{
    public static FootprintElevation? Measure(IReadOnlyList<FootprintPoint> points)
    {
        double low = 0, peak = 0, climb = 0, minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
        FootprintPoint? previous = null;
        foreach (var point in points)
        {
            var p = point.Position;
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) { Finish(); previous = null; continue; }
            if (previous is { } last)
            {
                var seconds = (point.ElapsedMilliseconds - (double)last.ElapsedMilliseconds) / 1000;
                var dx = p.X - (double)last.Position.X; var dy = p.Y - (double)last.Position.Y; var dz = p.Z - (double)last.Position.Z;
                if (seconds <= 0 || seconds > 5 || Math.Sqrt(dx * dx + dy * dy + dz * dz) > (Math.Max(point.Speed, last.Speed) * 1.8 + 30) * seconds)
                { Finish(); previous = null; }
            }
            minimum = Math.Min(minimum, p.Y); maximum = Math.Max(maximum, p.Y);
            if (previous is null) low = peak = p.Y;
            else if (p.Y > peak) peak = p.Y;
            else if (peak - p.Y >= 2) { Finish(); low = peak = p.Y; }
            else if (peak - low < 2 && p.Y < low) low = peak = p.Y;
            previous = point;
        }
        Finish();
        return double.IsFinite(minimum) ? new(climb, minimum, maximum) : null;
        void Finish() { if (peak - low >= 2) climb += peak - low; low = peak; }
    }
}
