using LazyForza.Modules.Abstractions;
using LazyForza.Modules.Dashboard;
using LazyForza.Telemetry;

namespace LazyForza.App;

/// <summary>The synthetic car has a known gearbox calibration; all live readings still come from DashboardModule.</summary>
internal sealed class FormulaDemoDashboard(DashboardModule dashboard) : IHudContribution
{
    private DashboardHudState? source;
    private DashboardHudState? calibrated;
    public string Id => "hud.demo.calibrated-dashboard";
    public HudContributionKind Kind => HudContributionKind.Dashboard;
    public int ZIndex => 11;
    public object? Snapshot
    {
        get
        {
            if (dashboard.Status.State != ModuleRuntimeState.Running) return null;
            if (dashboard.Snapshot is not DashboardHudState current) return null;
            if (ReferenceEquals(current, source)) return calibrated;
            source = current;
            return calibrated = current with
            {
                ShiftRecommendationsEnabled = true,
                ShiftLearning = current.ShiftLearning with { Targets = DrivingDemoTelemetrySource.ShiftCalibration }
            };
        }
    }
}
