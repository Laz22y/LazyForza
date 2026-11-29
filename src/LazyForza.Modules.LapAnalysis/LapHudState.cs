using LazyForza.Domain;

namespace LazyForza.Modules.LapAnalysis;

public enum TrackMatchState
{
    Unknown,
    Candidate,
    Confirmed
}

public enum TrackLearningPhase
{
    WaitingForCompetition,
    WaitingForStartLine,
    CapturingReferenceLap,
    MatchingTrack,
    ComparingLaps
}

public sealed record LapHudState(
    DateTimeOffset UpdatedAt,
    TelemetrySourceKind Source,
    bool IsCompetitionActive,
    TrackLearningPhase Phase,
    string Status,
    string Instruction,
    TrackMatchState MatchState,
    double MatchConfidence,
    string TrackName,
    int CurrentSector,
    IReadOnlyList<SectorComparison> Sectors,
    double LearningProgress,
    int CompletedLaps,
    bool CurrentLapValid,
    bool ShowingPreviousLap = false)
{
    public Guid CompetitionSessionId { get; init; }
    public double CurrentLapSeconds { get; init; }
    public double? CumulativeHistoricalDeltaSeconds { get; init; }
    public bool CumulativeDeltaIsCompletedLap { get; init; }
    public bool ContinuousDeltaEnabled { get; init; }
    public double? ContinuousDeltaSeconds { get; init; }
    public Guid? DeltaReferenceLapId { get; init; }
    public LapDeltaComparison ActiveDeltaComparison { get; init; } = LapDeltaComparison.ClassBest;
    public bool MatchRejectionEligible { get; init; }
    public bool IsPointToPoint { get; init; }
    public int? CurrentLapNumber { get; init; }
    public bool HasLapTime { get; init; } = true;
    public double? PreviousLapSeconds { get; init; }
    public bool PreviousLapValid { get; init; } = true;
    public double? ReferenceLapSeconds { get; init; }
    public bool IsCurrentLapInvalidated { get; init; }
    /// <summary>Position within the displayed sector, from the unsmoothed route projection; absent before a route is available.</summary>
    public double? CurrentSectorProgress { get; init; }
}

internal static class LapHudDisplayTiming
{
    internal static double? SectorProgress(IReadOnlyList<SectorDefinition> sectors, int index, double position, bool completed)
    {
        if (index < 0 || index >= sectors.Count) return null;
        var sector = sectors[index];
        var length = sector.EndS - sector.StartS;
        if (!double.IsFinite(position) || !double.IsFinite(length) || length <= 0) return null;
        return completed ? 1 : Math.Clamp((position - sector.StartS) / length, 0, 1);
    }

    public static readonly TimeSpan CumulativeHistoricalDeltaDuration = TimeSpan.FromSeconds(2);

    public static TimeSpan CompletedLapHoldDuration(OverlayLayout layout) => TimeSpan.FromSeconds(
        Math.Clamp(layout.LapCompletedHoldSeconds, 0, 15));
}
