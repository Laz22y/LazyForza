using LazyForza.Analysis;
using LazyForza.Domain;

namespace LazyForza.Modules.LapAnalysis;

public enum LiveCompetitionExit { Uncertain, NextCompetition, FreeDriving }

public sealed record LiveCompetitionEnd(
    Guid SessionId, DateTimeOffset StartedAt, DateTimeOffset At, string? FinishedOfficialTrack,
    LiveCompetitionExit Exit, int CarOrdinal, int PerformanceIndex)
{
    public string WorldId { get; init; } = TrackWorld.Japan;
    public Guid? OfficialTrackId { get; init; }
    public RaceStageTiming? OfficialStageTiming { get; init; }
    public RaceTimingSummary? Summary { get; init; }
}

public sealed partial class LapAnalysisModule
{
    private const float CircuitFinishWindowSeconds = 3;
    public event Action<LiveCompetitionEnd>? LiveCompetitionEnded;
    private DateTimeOffset competitionStartedAt;
    private LapSummary[]? preRaceHistory;
    private LapDeltaComparison summaryComparison;
    private Guid? finishedTrackEvidence;
    private (Guid TrackId, float RaceClock)? lastCircuitCrossing;
    private DateTimeOffset? freeDrivingFirstFrame;
    private DateTimeOffset? freeDrivingLastFrame;
    private DateTimeOffset? summaryFreeDrivingFirstFrame;
    private DateTimeOffset? summaryFreeDrivingLastFrame;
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
        // A short return to free driving is useful for playlist matching, but at the
        // next grid it is already too late to display the preceding race's summary.
        var canShowSummary = !nextCompetition && exit == LiveCompetitionExit.FreeDriving &&
            summaryFreeDrivingFirstFrame is { } start && exitFrame.ArrivalTime - start >= TimeSpan.FromMilliseconds(350);
        // Keep the finished session's result for a possible championship, even on a direct transition.
        var timing = (canShowSummary || route is not null) && track is { } completedTrack && completedTrack.Id == finishTrack
            ? RaceSummaryAnalyzer.Create(completedTrack, sectors.Count, sessionId,
                CurrentSessionLaps, preRaceHistory ?? [], summaryComparison)
            : null;
        LogIfInitialized($"Live competition ended: session={sessionId}, officialFinish={route ?? "none"}, exit={exit}, recoveredLap={recovered?.Id}.");
        publish(new(sessionId, competitionStartedAt, exitFrame.ArrivalTime, route, exit,
            frame.Raw.CarOrdinal, frame.Raw.CarPerformanceIndex)
        {
            WorldId = store.DrivingWorldId,
            OfficialTrackId = route is null ? null : finishTrack,
            OfficialStageTiming = route is not null && timing is not null
                ? new(timing.PointToPoint, timing.TimeSeconds, timing.NewRecord) : null,
            Summary = canShowSummary ? timing : null
        });
    }

    private void RememberSummaryReference(LapRecord lap)
    {
        if (LiveCompetitionEnded is null || lastCompetitionFrame?.Source != TelemetrySourceKind.Live ||
            lap.SessionId != sessionId || !lap.IsValid) return;
        // Capture lightweight history before retention can evict a record beaten by this session.
        // A late LastLap correction must not adopt a pending comparison change from the next lap.
        if (preRaceHistory is not null && visibleLaps.Any(existing => existing.Id == lap.Id)) return;
        preRaceHistory ??= visibleLaps.Where(existing => existing.TrackId == lap.TrackId &&
            existing.SessionId != sessionId && existing.StartedAt < competitionStartedAt).ToArray();
        summaryComparison = activeDeltaComparison;
    }

    private void BeginCompetitionEvidence(TelemetryFrame frame)
    {
        preRaceHistory = null;
        summaryComparison = DeltaOptions.Comparison;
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
        if (track is { LayoutKind: TrackLayoutKind.Circuit, TimingKind: TrackTimingKind.GameEvent } &&
            lap.IsValid && lap.TotalSeconds >= 10 && IsStartLineGeometryPlausible(frame.Raw.Position))
            lastCircuitCrossing = (lap.TrackId, frame.Raw.CurrentRaceTime);
    }

    // Observed before a new grid can replace the old session, including a brief
    // return to free driving followed by the fast-travel/menu transition.
    private void ObserveBetweenRaces(TelemetryFrame frame)
    {
        if (!competitionActive || LiveCompetitionEnded is null ||
            frame.Source != TelemetrySourceKind.Live) return;
        var now = frame.ArrivalTime;
        var drivingOutsideRace = TelemetryContextClassifier.IsDriving(frame.Raw) && frame.Raw.RacePosition == 0;
        if (drivingOutsideRace)
        {
            if (summaryFreeDrivingLastFrame is not { } lastFreeFrame || now < lastFreeFrame ||
                now - lastFreeFrame > TimeSpan.FromMilliseconds(250))
                summaryFreeDrivingFirstFrame = now;
            summaryFreeDrivingLastFrame = now;
        }
        else summaryFreeDrivingFirstFrame = summaryFreeDrivingLastFrame = null;

        if (freeDrivingObserved) return;
        if (!drivingOutsideRace || frame.Raw.CurrentLap is not (>= 0 and <= .05f))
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
        summaryFreeDrivingFirstFrame = summaryFreeDrivingLastFrame = null;
        sawFreeDrivingFrame = false;
        freeDrivingObserved = false;
    }
}
