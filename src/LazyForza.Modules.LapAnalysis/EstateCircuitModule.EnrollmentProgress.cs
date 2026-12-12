using static LazyForza.Modules.LapAnalysis.TrackEnrollmentStep;

namespace LazyForza.Modules.LapAnalysis;

public sealed partial class EstateCircuitModule
{
    private volatile TrackEnrollmentProgress? enrollmentProgress;
    public TrackEnrollmentProgress? EnrollmentProgress => enrollmentProgress;

    private void UpdateEnrollmentProgress(EstateCircuitState next)
    {
        if (!next.IsEnrollmentActive && next.Phase != EstateCircuitPhase.Ready) return;
        var previous = enrollmentProgress;
        if (previous is not null && state.Phase == next.Phase) return;
        enrollmentProgress = next.Phase switch
        {
            EstateCircuitPhase.Idle when previous?.Step == SecondTrace => new(TraceRejected),
            EstateCircuitPhase.Idle when next.FirstTraceSamples > 0 => new(FirstTraceComplete),
            EstateCircuitPhase.Idle => new(TraceReady),
            EstateCircuitPhase.CapturingFirstTrace => new(FirstTrace),
            EstateCircuitPhase.CapturingSecondTrace => new(SecondTrace),
            EstateCircuitPhase.AwaitingDirection => new(DirectionReady),
            EstateCircuitPhase.CapturingDirection => new(Direction),
            EstateCircuitPhase.StartFinishReadyToSave => new(RevisionReady),
            EstateCircuitPhase.AwaitingReferenceLap => new(ReferenceReady),
            EstateCircuitPhase.WaitingForReferenceStart when previous?.Step == Reference => new(ReferenceInterrupted),
            EstateCircuitPhase.WaitingForReferenceStart when previous?.Step == Validation => new(ValidationInterrupted),
            EstateCircuitPhase.WaitingForReferenceStart => new(next.TrackId.HasValue ? WaitingForValidation : WaitingForReference),
            EstateCircuitPhase.CapturingReferenceLap => new(Reference),
            EstateCircuitPhase.ValidatingLap => new(Validation, Total: next.TotalCheckpoints),
            EstateCircuitPhase.ValidationFailed when previous is null => new(ValidationReady),
            EstateCircuitPhase.ValidationFailed => new(ValidationFailed, next.PassedCheckpoints, next.TotalCheckpoints),
            EstateCircuitPhase.Ready => new(startFinishEditTrackId.HasValue ? RevisionSaved : EstateSaved),
            EstateCircuitPhase.Faulted => new(EstateFailed),
            _ => null
        };
    }

    private void UpdatePitProgress(EstatePitCapturePhase phase)
    {
        // Settings-only edits need no driving. Retained geometry must not generate new capture steps.
        if (pitEditScope == EstatePitEditScope.Settings) return;
        var previous = enrollmentProgress;
        var step = phase switch
        {
            EstatePitCapturePhase.Idle when previous?.Step == PitLane => PitGap,
            EstatePitCapturePhase.Idle => PitReady,
            EstatePitCapturePhase.CapturingLane => PitLane,
            EstatePitCapturePhase.ReadyToSave => PitReadyToSave,
            EstatePitCapturePhase.Saved => PitSaved,
            _ when pitEntryGate is null && pitEditScope.HasFlag(EstatePitEditScope.EntryGate) => PitEntry,
            _ when pitExitGate is null && pitEditScope.HasFlag(EstatePitEditScope.ExitGate) => PitExit,
            _ => PitCorners
        };
        var corners = step == PitCorners ? pitServiceCorners.Count : 0;
        if (previous?.Step != step || previous.Count != corners)
            enrollmentProgress = new(step, corners);
    }
}
