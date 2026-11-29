using System.Globalization;
using LazyForza.Modules.EstateRace;
using LazyForza.Modules.LapAnalysis;

namespace LazyForza.Overlay;

internal readonly record struct FormulaLapVisual(double LiveAmount, double SplitAmount, double? LiveDelta,
    double? SplitDelta, bool IsAnimating)
{
    internal int SplitSector { get; init; }
    internal bool SplitIsCompletedLap { get; init; }
    internal double? DetailDelta { get; init; }
    internal bool DetailIsCompletedLap { get; init; }
}

/// <summary>Presentation timing only. The module owns reference selection, delta availability and all calculations.</summary>
internal sealed class FormulaLapPresentation
{
    private const double SplitEntrySeconds = .16;
    private const double SplitExitSeconds = .24;
    private const double TimerDwellSeconds = .8;
    private Guid sessionId;
    private bool initialized;
    private double previousSeconds;
    private double liveAmount;
    private double splitAmount;
    private double? liveDelta;
    private double? splitDelta;
    private (int? Lap, int Sector, bool Finish)? splitEvent;
    private (int? Lap, int Sector, bool Finish)? displayedSplit;
    private double splitVisibleUntil;
    private double nextSplitAllowedAt = double.NegativeInfinity;
    private double? detailDelta;
    private double detailUntil;

    internal FormulaLapVisual Update(LapHudState state, double nowSeconds, bool reduceMotion)
    {
        if (!double.IsFinite(nowSeconds)) nowSeconds = initialized ? previousSeconds : 0;
        if (!initialized || sessionId != state.CompetitionSessionId)
        {
            sessionId = state.CompetitionSessionId;
            liveAmount = splitAmount = 0;
            liveDelta = splitDelta = null;
            splitEvent = displayedSplit = null;
            detailDelta = null;
            splitVisibleUntil = detailUntil = double.NegativeInfinity;
            nextSplitAllowedAt = double.NegativeInfinity;
            previousSeconds = nowSeconds;
            initialized = true;
        }
        nowSeconds = Math.Max(previousSeconds, nowSeconds);
        var elapsed = Math.Max(0, nowSeconds - previousSeconds);
        previousSeconds = nowSeconds;
        var live = state.ContinuousDeltaEnabled && !state.IsCurrentLapInvalidated && Valid(state.ContinuousDeltaSeconds);
        var split = !state.IsCurrentLapInvalidated && Valid(state.CumulativeHistoricalDeltaSeconds);
        if (live) liveDelta = state.ContinuousDeltaSeconds;
        if (split)
        {
            var key = (state.CurrentLapNumber, state.CurrentSector, state.CumulativeDeltaIsCompletedLap);
            if (splitEvent != key)
            {
                splitEvent = key;
                var duration = SplitDuration(state);
                detailUntil = nowSeconds + duration;
                // Finish the old pulse before another boundary can interrupt it. Dense boundaries
                // are consumed here, rather than queued as stale overlays after the timer dwell.
                splitVisibleUntil = Math.Min(splitVisibleUntil, nowSeconds);
                if (!live && liveAmount <= .001 && splitAmount <= .001 && nowSeconds >= nextSplitAllowedAt)
                {
                    displayedSplit = key;
                    splitDelta = state.CumulativeHistoricalDeltaSeconds;
                    splitVisibleUntil = nowSeconds + duration - SplitExitSeconds;
                    elapsed = Math.Min(elapsed, .08);
                }
            }
            detailDelta = state.CumulativeHistoricalDeltaSeconds;
            if (displayedSplit == key) splitDelta = state.CumulativeHistoricalDeltaSeconds;
        }
        else
        {
            detailDelta = null;
            splitVisibleUntil = double.NegativeInfinity;
        }
        var showSplit = split && !live && displayedSplit is not null && nowSeconds < splitVisibleUntil;
        splitAmount = Advance(splitAmount, showSplit ? 1 : 0, elapsed, showSplit ? SplitEntrySeconds : SplitExitSeconds, reduceMotion);
        if (!showSplit && splitAmount <= 0 && displayedSplit is not null)
        {
            displayedSplit = null;
            splitDelta = null;
            nextSplitAllowedAt = nowSeconds + TimerDwellSeconds;
        }
        liveAmount = Advance(liveAmount, live && splitAmount <= .001 ? 1 : 0, elapsed, live ? .24 : .20, reduceMotion);
        if (!live && liveAmount <= 0) liveDelta = null;
        if (nowSeconds >= detailUntil) detailDelta = null;
        return new(liveAmount, splitAmount, liveDelta, splitDelta,
            liveAmount is > 0 and < 1 || splitAmount is > 0 and < 1 || showSplit && splitAmount < 1 || live && liveAmount < 1)
        {
            SplitSector = displayedSplit?.Sector ?? 0,
            SplitIsCompletedLap = displayedSplit?.Finish ?? false,
            DetailDelta = detailDelta,
            DetailIsCompletedLap = splitEvent?.Finish ?? false
        };
    }

    private static double SplitDuration(LapHudState state)
    {
        var seconds = double.PositiveInfinity;
        var next = state.CumulativeDeltaIsCompletedLap ? 0 : state.CurrentSector;
        var previous = state.CumulativeDeltaIsCompletedLap ? state.Sectors.Count - 1 : next - 1;
        if (next >= 0 && next < state.Sectors.Count)
        {
            Include(state.Sectors[next].CurrentCompetitionBestSeconds);
            Include(state.Sectors[next].HistoricalBestSeconds);
        }
        if (previous >= 0 && previous < state.Sectors.Count) Include(state.Sectors[previous].CurrentSeconds);
        // Use the shorter neighboring sector so a long completed segment cannot obscure
        // the timer throughout a short upcoming one. This does not alter sector timing.
        return double.IsFinite(seconds) ? Math.Clamp(seconds * .30, .85, 2) : 2;

        void Include(double? value)
        {
            if (value is > 0 && double.IsFinite(value.Value)) seconds = Math.Min(seconds, value.Value);
        }
    }

    internal static bool Valid(double? value) => value is double seconds && double.IsFinite(seconds);

    internal static int?[] SectorWindow(LapHudState state)
    {
        if (state.MatchState != TrackMatchState.Confirmed || state.Sectors.Count == 0) return [null, null, null];
        var current = Math.Clamp(state.CurrentSector, 0, state.Sectors.Count - 1);
        return [current > 0 ? current - 1 : null, current, current + 1 < state.Sectors.Count ? current + 1 : null];
    }

    internal static string Header(LapHudState state, EstateRaceHudState? race)
    {
        if (state.IsPointToPoint) return OverlayTextLocalization.Text("单程计时");
        if (!state.HasLapTime || state.Phase == TrackLearningPhase.WaitingForStartLine)
            return OverlayTextLocalization.Text("等待起点");
        if (state.MatchState != TrackMatchState.Confirmed)
            return OverlayTextLocalization.Text(state.Phase == TrackLearningPhase.CapturingReferenceLap ? "学习中" : "识别中");
        var lap = state.CurrentLapNumber;
        if (race is { IsConnected: true, Session.Phase: RaceSessionPhase.Race, Session.TotalRaceLaps: > 0, LocalParticipantId: { } id } &&
            race.Session.Participants.FirstOrDefault(participant => participant.Id == id) is { } local)
        {
            var current = Math.Min(race.Session.TotalRaceLaps, local.CompletedLaps + 1);
            return string.Create(CultureInfo.InvariantCulture, $"LAP {current:00}/{race.Session.TotalRaceLaps:00}");
        }
        return lap is > 0 ? string.Create(CultureInfo.InvariantCulture, $"LAP {lap:00}") : "LAP —";
    }

    private static double Advance(double current, double target, double elapsed, double duration, bool reduceMotion)
    {
        if (reduceMotion) return target;
        var step = elapsed / duration;
        return current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
    }
}
