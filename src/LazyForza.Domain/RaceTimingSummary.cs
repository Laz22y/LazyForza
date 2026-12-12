namespace LazyForza.Domain;

public sealed record RaceSectorLoss(int Index, int Count, double Seconds, bool AgainstHistory);

public sealed record RaceStageTiming(bool PointToPoint, double Seconds, bool NewRecord);

/// <summary>Completed-event timing, independent of the lifetime of the lap HUD and its reference.</summary>
public sealed record RaceTimingSummary(
    string TrackName, TrackLayoutKind Layout, int ValidLaps, double LastSeconds, double BestSeconds,
    int CarClass, int PerformanceIndex, LapDeltaComparison Comparison, double? ReferenceSeconds,
    double? TheoreticalSeconds, IReadOnlyList<double> RecentSeconds, RaceSectorLoss? LargestLoss)
{
    public bool PointToPoint => Layout == TrackLayoutKind.PointToPoint;
    public double TimeSeconds => PointToPoint ? LastSeconds : BestSeconds;

    // Compare the same millisecond values the driver sees. A sub-millisecond tie isn't a record.
    public double? DeltaSeconds => ReferenceSeconds is { } reference
        ? (Math.Round(TimeSeconds * 1000) - Math.Round(reference * 1000)) / 1000 : null;
    public bool NewRecord => DeltaSeconds < 0;
}
