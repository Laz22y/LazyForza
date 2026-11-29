namespace LazyForza.Domain;

public static partial class OverlayLayoutGeometry
{
    public static bool IsEnabled(OverlayLayout value, OverlayHudKind kind) => kind switch
    {
        OverlayHudKind.Lap => value.ShowClassicLapHud ?? !TelemetryHudThemeIds.IsFormula(value.LapThemeId),
        OverlayHudKind.FormulaLap => value.ShowFormulaLapHud ?? TelemetryHudThemeIds.IsFormula(value.LapThemeId),
        _ => true
    };

    public static OverlayLayout AttachFormulaLapToDashboard(OverlayLayout value) =>
        AttachFormulaLapToDashboardCore(Normalize(value));

    public static OverlayLayout DetachFormulaLap(OverlayLayout value)
    {
        var normalized = Normalize(value);
        var bounds = Bounds(normalized, OverlayHudKind.FormulaLap);
        return normalized with { FormulaLapHudLeft = bounds.Left, FormulaLapHudTop = bounds.Top, FormulaLapHudAttachedToDashboard = false };
    }

    private static double DefaultFormulaLapLeft(OverlayLayout value) =>
        value.Left + BaseSize(value, OverlayHudKind.Dashboard).Width * value.Scale + 24;

    private static OverlayLayout AttachFormulaLapToDashboardCore(OverlayLayout value)
    {
        var scale = OverlayScaleSettings.Normalize(value.FormulaLapHudScale ?? value.Scale);
        var dashboard = BaseSize(value, OverlayHudKind.Dashboard);
        var formula = BaseSize(value, OverlayHudKind.FormulaLap);
        var anchorTop = value.Top;
        if (IsEnabled(value, OverlayHudKind.Lap) && value.LapHudAttachedToDashboard)
            anchorTop = Math.Min(anchorTop, value.LapHudTop ?? value.Top);
        return value with
        {
            FormulaLapHudLeft = value.Left + dashboard.Width * value.Scale / 2 - formula.Width * scale / 2,
            FormulaLapHudTop = anchorTop - formula.Height * scale - 16,
            FormulaLapHudScale = scale,
            FormulaLapHudAttachedToDashboard = true
        };
    }
}
