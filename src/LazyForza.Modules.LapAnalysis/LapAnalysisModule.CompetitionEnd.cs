using LazyForza.Domain;

namespace LazyForza.Modules.LapAnalysis;

public enum LiveCompetitionExit { Uncertain, NextCompetition, FreeDriving }

public sealed record LiveCompetitionEnd(
    Guid SessionId, DateTimeOffset StartedAt, DateTimeOffset At, string? FinishedOfficialTrack,
    LiveCompetitionExit Exit, int CarOrdinal, int PerformanceIndex);

public sealed partial class LapAnalysisModule
{
    private const float CircuitFinishWindowSeconds = 3;
    public event Action<LiveCompetitionEnd>? LiveCompetitionEnded;
    private DateTimeOffset competitionStartedAt;
    private Guid? finishedTrackEvidence;
    private (Guid TrackId, float RaceClock)? lastCircuitCrossing;
    private DateTimeOffset? freeDrivingFirstFrame;
    private DateTimeOffset? freeDrivingLastFrame;
    private bool sawFreeDrivingFrame;
    private bool freeDrivingObserved;

    private void PublishCompetitionEnd(TelemetryFrame exitFrame, LapRecord? recovered, bool nextCompetition)
    {
        if (LiveCompetitionEnded is not { } publish ||
            lastCompetitionFrame is not { Source: TelemetrySourceKind.Live } frame) return;
        var lastLapConfirmed = frame.Raw.LastLap > 0 &&
            Math.Abs(frame.Raw.LastLap - lastLapValueAtLapStart) > .0005f;
        // FH6 can stop the race clock stream at the finish without emitting LastLap.
        // The normal recovery path already verifies route geometry and sector coverage.
        var finishTrack = finishedTrackEvidence ?? (lastLapConfirmed || recovered is { IsValid: true } ? recovered?.TrackId : null);
        // A final circuit crossing can advance the lap counter and reset the lap clock.
        // Accept it at event exit while the last racing frame is still close to that crossing.
        if (finishTrack is null && lastCircuitCrossing is { } crossing &&
            frame.Raw.CurrentRaceTime - crossing.RaceClock is >= 0 and <= CircuitFinishWindowSeconds)
            finishTrack = crossing.TrackId;
        var route = track is { CatalogKind: TrackCatalogKind.PlaygroundOfficial, TimingKind: TrackTimingKind.GameEvent } official &&
            official.Id == finishTrack ? official.Name : null;
        var exit = freeDrivingObserved || (!nextCompetition && exitFrame.Raw.RacePosition == 0) ? LiveCompetitionExit.FreeDriving
            : nextCompetition && !sawFreeDrivingFrame ? LiveCompetitionExit.NextCompetition
            : LiveCompetitionExit.Uncertain;
        LogIfInitialized($"Live competition ended: session={sessionId}, officialFinish={route ?? "none"}, exit={exit}, recoveredLap={recovered?.Id}.");
        publish(new(sessionId, competitionStartedAt, exitFrame.ArrivalTime, route, exit,
            frame.Raw.CarOrdinal, frame.Raw.CarPerformanceIndex));
    }

    private void BeginCompetitionEvidence(TelemetryFrame frame)
    {
        finishedTrackEvidence = null;
        lastCircuitCrossing = null;
        var arrival = frame.ArrivalTime.ToUniversalTime();
        var raceClock = frame.Raw.CurrentRaceTime;
        competitionStartedAt = raceClock > 0 && raceClock <= (arrival - DateTimeOffset.MinValue).TotalSeconds
            ? arrival.AddSeconds(-raceClock) : arrival;
    }

    private void RememberFinishCrossing(TelemetryFrame frame, LapRecord lap, bool finalLapSignal)
    {
        if (LiveCompetitionEnded is null || frame.Source != TelemetrySourceKind.Live) return;
        if (finalLapSignal) finishedTrackEvidence = lap.TrackId;
        if (track is { LayoutKind: TrackLayoutKind.Circuit, CatalogKind: TrackCatalogKind.PlaygroundOfficial } &&
            lap.IsValid && lap.TotalSeconds >= 10 && IsStartLineGeometryPlausible(frame.Raw.Position))
            lastCircuitCrossing = (lap.TrackId, frame.Raw.CurrentRaceTime);
    }

    // Observed before a new grid can replace the old session, including a brief
    // return to free driving followed by the fast-travel/menu transition.
    private void ObserveBetweenRaces(TelemetryFrame frame)
    {
        if (!competitionActive || freeDrivingObserved || LiveCompetitionEnded is null ||
            frame.Source != TelemetrySourceKind.Live) return;
        var now = frame.ArrivalTime;
        if (!TelemetryContextClassifier.IsDriving(frame.Raw) || frame.Raw.RacePosition != 0 ||
            frame.Raw.CurrentLap is not (>= 0 and <= .05f))
        {
            freeDrivingFirstFrame = freeDrivingLastFrame = null;
            return;
        }

        if (freeDrivingLastFrame is not { } last || now < last || now - last > TimeSpan.FromMilliseconds(250))
            freeDrivingFirstFrame = now;
        sawFreeDrivingFrame = true;
        freeDrivingLastFrame = now;
        freeDrivingObserved = now - freeDrivingFirstFrame >= TimeSpan.FromMilliseconds(350);
    }

    private void ClearBetweenRaces()
    {
        freeDrivingFirstFrame = freeDrivingLastFrame = null;
        sawFreeDrivingFrame = false;
        freeDrivingObserved = false;
    }
}
