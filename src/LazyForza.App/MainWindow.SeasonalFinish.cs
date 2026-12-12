using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using LazyForza.Seasonal;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private readonly SeasonalRaceSequence seasonalSequence = new();

    private void WireSeasonalFinish()
    {
        if (sourceKind != TelemetrySourceKind.Live ||
            moduleManager.Modules.OfType<LapAnalysisModule>().FirstOrDefault() is not { } laps) return;

        void Ended(LiveCompetitionEnd result)
        {
            if (Dispatcher.HasShutdownStarted) return;
            _ = Dispatcher.InvokeAsync(() => UsePostRaceEvidenceAsync(result), DispatcherPriority.Background);
        }
        laps.LiveCompetitionEnded += Ended;
        Closed += (_, _) => laps.LiveCompetitionEnded -= Ended;
    }

    private async Task UsePostRaceEvidenceAsync(LiveCompetitionEnd result)
    {
        var summary = result.Summary is { } race && overlay.TimingLayout.SeasonalFinishHud?.ShowRaceSummary == true
            ? race with { TrackName = AppLocalization.Literal(race.TrackName) }
            : null;
        var shown = false;

        try
        {
            if (lifetimeCancellation.IsCancellationRequested) return;
            if (overlay.TimingLayout.SeasonalFinishHud?.Enabled != true)
            {
                seasonalSequence.Reset();
                return;
            }
            var catalogTask = seasonalCatalog ??= seasonalSource.LoadAsync(lifetimeCancellation.Token);
            // A slow catalog fetch must not hold up a summary based on local timing.
            if (!catalogTask.IsCompletedSuccessfully) shown = ShowSummary();
            var catalog = await catalogTask;
            if (lifetimeCancellation.IsCancellationRequested || overlay.TimingLayout.SeasonalFinishHud?.Enabled != true) return;
            bool? returnedToFreeDriving = result.Exit switch
            {
                LiveCompetitionExit.FreeDriving => true,
                LiveCompetitionExit.NextCompetition => false,
                _ => null
            };
            var now = DateTimeOffset.UtcNow;
            var stage = new SeasonalRaceStage(result.SessionId, result.StartedAt, result.At, result.FinishedOfficialTrack,
                returnedToFreeDriving, new(result.CarOrdinal, result.PerformanceIndex), result.WorldId, result.OfficialTrackId,
                result.OfficialStageTiming);
            var match = seasonalSequence.Observe(catalog, stage, now);
            if (match?.Activity.ProgressKey is not { } key || seasonalCompletion.IsComplete(key) ||
                now - result.At > TimeSpan.FromSeconds(8) || !ForzaHorizonWindow.TryFind(out var target)) return;

            var item = match.Activity;
            var english = AppLocalization.CurrentLanguage == "en";
            var localized = item.Localized(english);
            var category = item.Type == "Horizon Life - The Trial"
                ? AppLocalization.Text("hud.seasonal.trial", "终极考验")
                : AppLocalization.Text("hud.seasonal.championship", "季节锦标赛");
            if (item.RaceType.Length != 0)
                category += " · " + AppLocalization.Literal(item.RaceType);
            var rows = match.Stages.Select((stageResult, index) =>
                new SeasonalFinishStage(match.RouteName(index, english), stageResult.Timing)).ToArray();
            var prompt = new SeasonalFinishPrompt(localized.Name, category, item.RaceType, rows, item.Points);
            var confirmed = overlay.ShowSeasonalFinish(prompt, target, completed =>
            {
                if (!completed) return true;
                var confirmedAt = DateTimeOffset.UtcNow;
                if (confirmedAt >= match.SeasonEndsAt) return false;
                try { return seasonalCompletion.Set([key], true, confirmedAt); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
                {
                    Trace.TraceError("Could not save seasonal completion: {0}", error.Message);
                    return false;
                }
            }, expiresAt: match.SeasonEndsAt);
            shown |= confirmed;
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Trace.TraceWarning("Could not process the seasonal finish evidence: {0}", error.Message);
        }
        finally
        {
            if (!shown) _ = ShowSummary();
        }

        bool CanShowSummary()
        {
            var observedAt = DateTimeOffset.UtcNow;
            return !lifetimeCancellation.IsCancellationRequested &&
                   overlay.TimingLayout.SeasonalFinishHud?.ShowRaceSummary == true &&
                   observedAt - result.At <= TimeSpan.FromSeconds(8) &&
                   telemetry.Latest is { Source: TelemetrySourceKind.Live } frame &&
                   observedAt - frame.ArrivalTime <= TimeSpan.FromSeconds(overlay.TimingLayout.LiveHudStaleSeconds) &&
                   TelemetryContextClassifier.IsDriving(frame.Raw) &&
                   !TelemetryContextClassifier.IsCompetition(frame.Raw) && frame.Raw.RacePosition == 0;
        }

        bool ShowSummary() => summary is not null && CanShowSummary() && ForzaHorizonWindow.TryFind(out var target) &&
                              overlay.ShowRaceSummary(summary, target, CanShowSummary);
    }
}
