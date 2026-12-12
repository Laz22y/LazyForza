using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using static LazyForza.Modules.LapAnalysis.TrackEnrollmentStep;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private readonly EnrollmentNoticePolicy enrollmentNotices = new();

    private void UpdateEnrollmentNotifications(LapAnalysisModule? laps, EstateCircuitModule? estate)
    {
        if (sourceKind != TelemetrySourceKind.Live) return;
        var now = DateTimeOffset.UtcNow;
        var progress = CurrentProgress();
        if (progress is null) return;
        var frame = telemetry.Latest;
        var driving = IsLiveDriving(frame, now);
        var speed = frame?.Normalized.SpeedKph ?? 0;
        var offer = enrollmentNotices.Observe(progress, driving, speed, now);
        if (offer == EnrollmentOffer.None || !ForzaHorizonWindow.TryFindForeground(out var target)) return;

        // Never queue behind a championship prompt, an open layout editor or an existing summary.
        enrollmentNotices.Consume(offer);
        var warning = offer == EnrollmentOffer.Speed;
        _ = overlay.ShowEnrollment(EnrollmentNoticeText.Create(progress, warning), target, () =>
            ReferenceEquals(progress, CurrentProgress()) && IsLiveDriving(telemetry.Latest, DateTimeOffset.UtcNow) &&
            (!warning || EnrollmentNoticePolicy.TooFast(progress.Step, telemetry.Latest?.Normalized.SpeedKph ?? 0)));

        TrackEnrollmentProgress? CurrentProgress()
        {
            if (lifetimeCancellation.IsCancellationRequested || overlay.TimingLayout.SeasonalFinishHud?.ShowTrackEnrollment != true)
                return null;
            var circuit = estate?.Status.State == ModuleRuntimeState.Running ? estate.EnrollmentProgress : null;
            var manual = laps?.Status.State == ModuleRuntimeState.Running ? laps.ManualEnrollment : null;
            return EnrollmentNoticePolicy.Select(circuit, manual, DateTimeOffset.UtcNow);
        }

        bool IsLiveDriving(TelemetryFrame? sample, DateTimeOffset at) =>
            sample is { Source: TelemetrySourceKind.Live } && TelemetryContextClassifier.IsDriving(sample.Raw) &&
            at - sample.ArrivalTime <= TimeSpan.FromSeconds(overlay.TimingLayout.LiveHudStaleSeconds);
    }
}

internal enum EnrollmentOffer { None, Step, Speed }

internal sealed class EnrollmentNoticePolicy
{
    private TrackEnrollmentProgress? current;
    private DateTimeOffset? fastSince;
    private bool shown;
    private bool warned;

    internal static TrackEnrollmentProgress? Select(TrackEnrollmentProgress? estate, TrackEnrollmentProgress? manual,
        DateTimeOffset now)
    {
        // The wizard owns the player's attention until they finish, pause or cancel.
        if (estate is not null && (estate.Step is not (EstateSaved or RevisionSaved or PitSaved) ||
            now - estate.ChangedAt <= TimeSpan.FromSeconds(8) && (manual is null || manual.ChangedAt <= estate.ChangedAt)))
            return estate;
        if (manual is { Step: RouteEnrolled } && now - manual.ChangedAt > TimeSpan.FromSeconds(8)) return null;
        // Finish screens may stop the stream before a point-to-point result can be displayed.
        if (manual is not null && manual.Step is CircuitSaved or SprintSaved or SaveFailed or Incomplete &&
            now - manual.ChangedAt > TimeSpan.FromSeconds(45)) return null;
        return manual;
    }

    internal EnrollmentOffer Observe(TrackEnrollmentProgress next, bool driving, double speed, DateTimeOffset now)
    {
        if (!ReferenceEquals(next, current))
        {
            current = next;
            shown = warned = false;
            fastSince = null;
        }
        if (!driving || !TooFast(next.Step, speed)) fastSince = null;
        else fastSince ??= now;
        if (!driving || now - next.ChangedAt < TimeSpan.FromMilliseconds(400)) return EnrollmentOffer.None;
        if (!warned && fastSince is { } start && now - start >= TimeSpan.FromSeconds(2)) return EnrollmentOffer.Speed;
        return shown ? EnrollmentOffer.None : EnrollmentOffer.Step;
    }

    internal void Consume(EnrollmentOffer offer)
    {
        shown = true;
        warned |= offer == EnrollmentOffer.Speed;
    }

    internal static bool TooFast(TrackEnrollmentStep step, double speedKph) => step switch
    {
        FirstTrace or SecondTrace => speedKph > EstateCircuitModule.MaximumTraceSpeedMps * 3.6,
        PitLane => speedKph > EstateCircuitModule.MaximumPitCaptureSpeedKph,
        _ => false
    };
}
