namespace LazyForza.Modules.LapAnalysis;

// A snapshot changes only at a user-relevant transition. Trace samples, lap clocks and
// checkpoint counts continue to belong to the full wizard state.
public sealed record TrackEnrollmentProgress(TrackEnrollmentStep Step, int Count = 0, int Total = 0)
{
    public DateTimeOffset ChangedAt { get; } = DateTimeOffset.UtcNow;
}

public enum TrackEnrollmentStep
{
    Prepared, Learning, Rewound, Restarted, Incomplete, CircuitSaved, SprintSaved, RouteEnrolled, SaveFailed,
    TraceReady, FirstTrace, FirstTraceComplete, SecondTrace, TraceRejected,
    DirectionReady, Direction, ReferenceReady, WaitingForReference, Reference,
    ValidationReady, WaitingForValidation, Validation, ReferenceInterrupted, ValidationInterrupted, ValidationFailed,
    EstateSaved, RevisionReady, RevisionSaved, EstateFailed,
    PitReady, PitLane, PitGap, PitEntry, PitExit, PitCorners, PitReadyToSave, PitSaved
}
