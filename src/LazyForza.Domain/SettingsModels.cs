namespace LazyForza.Domain;

public static class PlayerIdentitySettings
{
    public const string PlayerCodeSettingKey = "identity.playerCode";
    public const int MaximumLength = 20;

    public static string Normalize(string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= MaximumLength
            ? normalized
            : normalized[..MaximumLength];
    }
}

public sealed record OverlayLayout(
    double Left = 622.5,
    double Top = 688,
    double Width = 1338.3333333333335,
    double Height = 753.3333333333334,
    double Scale = 0.6,
    double Opacity = 1,
    string MonitorId = "primary",
    bool ClickThrough = true,
    bool IsLocked = true,
    bool ReduceMotion = false,
    bool DashboardMotionEnabled = true,
    double DashboardMotionIntensity = 0.5,
    double DashboardIdleWaitSeconds = 2,
    double DashboardVisibilityFadeSeconds = 0.8,
    double LapCompletedHoldSeconds = 1,
    double LapNoMatchConfirmationSeconds = 8,
    double LapNoMatchFadeSeconds = 0.5,
    double LiveHudStaleSeconds = 0.8,
    double? LapHudLeft = null,
    double? LapHudTop = null,
    double? LapHudScale = null,
    bool LapHudAttachedToDashboard = true,
    double? DriftHudLeft = null,
    double? DriftHudTop = null,
    double? DriftHudScale = null,
    DashboardWidgetLayout? DashboardWidgets = null,
    EstateRaceHudLayout? EstateRaceWidgets = null,
    double? EstateRaceHudLeft = null,
    double? EstateRaceHudTop = null,
    double? EstateRaceHudWidth = null,
    double? EstateRaceHudHeight = null,
    double EstateRaceBackdropOpacity = 1,
    bool ShowShiftIndicators = true,
    string DashboardThemeId = TelemetryHudThemeIds.Classic,
    string LapThemeId = TelemetryHudThemeIds.Classic,
    bool? ShowClassicLapHud = null,
    bool? ShowFormulaLapHud = null,
    double? FormulaLapHudLeft = null,
    double? FormulaLapHudTop = null,
    double? FormulaLapHudScale = null,
    bool? FormulaLapHudAttachedToDashboard = null,
    DashboardWidgetLayout? ClassicDashboardWidgets = null,
    DashboardWidgetLayout? FormulaDashboardWidgets = null,
    SeasonalFinishHudSettings? SeasonalFinishHud = null);

public sealed record SeasonalFinishHudSettings(
    bool Enabled = false, double? Left = null, double? Top = null,
    double Scale = 1, double Opacity = 1, double Seconds = 12, bool ShowRaceSummary = false,
    bool ShowTrackEnrollment = true)
{
    public const double CardWidth = 350;
    public const double CardHeight = 191;
    public const double MinimumSeconds = 4;
    public const double MaximumSeconds = 30;

    public static SeasonalFinishHudSettings Normalize(SeasonalFinishHudSettings? value)
    {
        var settings = value ?? new();
        return settings with
        {
            Left = settings.Left is double x && double.IsFinite(x) ? x : null,
            Top = settings.Top is double y && double.IsFinite(y) ? y : null,
            Scale = OverlayScaleSettings.Normalize(settings.Scale),
            Opacity = double.IsFinite(settings.Opacity) ? Math.Clamp(settings.Opacity, .25, 1) : 1,
            Seconds = double.IsFinite(settings.Seconds) ? Math.Clamp(settings.Seconds, MinimumSeconds, MaximumSeconds) : 12
        };
    }
}

public static class TelemetryHudThemeIds
{
    public const string Classic = "classic";
    public const string Formula = "formula";

    // Unknown IDs survive a round trip through an older client.
    public static string Normalize(string? id) => string.IsNullOrWhiteSpace(id) ? Classic : id.Trim();
    public static bool IsFormula(string? id) => string.Equals(id?.Trim(), Formula, StringComparison.OrdinalIgnoreCase);
}

public enum OverlayHudKind
{
    Dashboard,
    Lap,
    Drift,
    EstateRace,
    FormulaLap
}

public enum DashboardWidgetKind
{
    RpmArc,
    SpeedGear,
    EngineOutput,
    Tires,
    Pedals,
    Steering,
    ClassBadge
}

public enum EstateRaceHudWidgetKind
{
    Leaderboard,
    TrackMap,
    GripStatus,
    Banner,
    StartLights,
    PitStopInfo,
    PitLimiter,
    PenaltyStatus,
    PracticeProgram,
    PitWindowSuggestion,
    FullRaceStrategy
}

public sealed record EstateRaceHudWidgetPlacement(
    bool IsVisible,
    double Left,
    double Top,
    double Scale = 1,
    double Opacity = 1,
    string ThemeId = EstateRaceHudThemeIds.Classic);

public static class EstateRaceHudThemeIds
{
    public const string Classic = "classic";

    public static string Normalize(string? id)
    {
        var value = id?.Trim();
        // Retired IDs must not be reused for a different design. Preserve other
        // unknown IDs so older clients can round-trip newer theme settings.
        return string.IsNullOrEmpty(value) || string.Equals(value, "broadcast", StringComparison.OrdinalIgnoreCase)
            ? Classic : value;
    }
}

public sealed record EstateRaceHudLayout(
    EstateRaceHudWidgetPlacement? Leaderboard = null,
    EstateRaceHudWidgetPlacement? TrackMap = null,
    EstateRaceHudWidgetPlacement? GripStatus = null,
    EstateRaceHudWidgetPlacement? Banner = null,
    EstateRaceHudWidgetPlacement? StartLights = null,
    EstateRaceHudWidgetPlacement? PitStopInfo = null,
    EstateRaceHudWidgetPlacement? PitLimiter = null,
    EstateRaceHudWidgetPlacement? PenaltyStatus = null,
    EstateRaceHudWidgetPlacement? PracticeProgram = null,
    EstateRaceHudWidgetPlacement? PitWindowSuggestion = null,
    EstateRaceHudWidgetPlacement? FullRaceStrategy = null)
{
    public EstateRaceHudWidgetPlacement Get(EstateRaceHudWidgetKind kind) => kind switch
    {
        EstateRaceHudWidgetKind.Leaderboard => Leaderboard ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.TrackMap => TrackMap ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.GripStatus => GripStatus ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.Banner => Banner ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.StartLights => StartLights ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.PitStopInfo => PitStopInfo ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.PitLimiter => PitLimiter ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.PenaltyStatus => PenaltyStatus ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.PracticeProgram => PracticeProgram ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        EstateRaceHudWidgetKind.PitWindowSuggestion => PitWindowSuggestion ?? EstateRaceHudLayoutSettings.Default.Get(kind),
        _ => FullRaceStrategy ?? EstateRaceHudLayoutSettings.Default.Get(kind)
    };

    public EstateRaceHudLayout Set(
        EstateRaceHudWidgetKind kind,
        EstateRaceHudWidgetPlacement placement) => kind switch
        {
            EstateRaceHudWidgetKind.Leaderboard => this with { Leaderboard = placement },
            EstateRaceHudWidgetKind.TrackMap => this with { TrackMap = placement },
            EstateRaceHudWidgetKind.GripStatus => this with { GripStatus = placement },
            EstateRaceHudWidgetKind.Banner => this with { Banner = placement },
            EstateRaceHudWidgetKind.StartLights => this with { StartLights = placement },
            EstateRaceHudWidgetKind.PitStopInfo => this with { PitStopInfo = placement },
            EstateRaceHudWidgetKind.PitLimiter => this with { PitLimiter = placement },
            EstateRaceHudWidgetKind.PenaltyStatus => this with { PenaltyStatus = placement },
            EstateRaceHudWidgetKind.PracticeProgram => this with { PracticeProgram = placement },
            EstateRaceHudWidgetKind.PitWindowSuggestion => this with { PitWindowSuggestion = placement },
            _ => this with { FullRaceStrategy = placement }
        };
}

public static class EstateRaceHudLayoutSettings
{
    private static readonly EstateRaceHudLayout DefaultValue = new(
        new(true, 0.011370009059528202, 0.010416666666666666, 0.939803114386994),
        new(true, 0.024218749999999956, 0.6561111111111111, 0.96),
        new(true, 0.808, 0.5859722222222222, 0.96),
        new(true, 0.25, 0.010416666666666666, 1),
        new(true, 0.35, 0.12, 1),
        new(true, 0.785, 0.39980555555555547, 1),
        new(true, 0.46906250000000005, 0.3713888888888889, 1),
        new(true, 0.365, 0.5055555555555555, 1),
        new(true, 0.34, 0.1026388888888889, 1),
        new(true, 0.790, 0.160, 1),
        new(true, 0.296, 0.7735833333333334, 0.60));

    public static EstateRaceHudLayout Default => DefaultValue;

    public static EstateRaceHudLayout Normalize(EstateRaceHudLayout? value)
    {
        var source = value ?? DefaultValue;
        var normalized = new EstateRaceHudLayout();
        foreach (var kind in Enum.GetValues<EstateRaceHudWidgetKind>())
            normalized = normalized.Set(kind, Normalize(kind, source.Get(kind)));
        return normalized;
    }

    public static double MinimumScale(EstateRaceHudWidgetKind kind) => kind switch
    {
        EstateRaceHudWidgetKind.TrackMap or EstateRaceHudWidgetKind.PitStopInfo => 0.80,
        EstateRaceHudWidgetKind.Leaderboard or EstateRaceHudWidgetKind.GripStatus or
            EstateRaceHudWidgetKind.PenaltyStatus or EstateRaceHudWidgetKind.PracticeProgram or
            EstateRaceHudWidgetKind.PitWindowSuggestion => 0.75,
        EstateRaceHudWidgetKind.FullRaceStrategy => 0.60,
        EstateRaceHudWidgetKind.Banner => 0.70,
        _ => 0.60
    };

    public static double NormalizeScale(EstateRaceHudWidgetKind kind, double scale) =>
        double.IsFinite(scale)
            ? Math.Clamp(scale, MinimumScale(kind), 1.75)
            : 1;

    private static EstateRaceHudWidgetPlacement Normalize(
        EstateRaceHudWidgetKind kind,
        EstateRaceHudWidgetPlacement value) => value with
        {
            Left = Finite(value.Left, 0),
            Top = Finite(value.Top, 0),
            Scale = NormalizeScale(kind, value.Scale),
            Opacity = double.IsFinite(value.Opacity) ? Math.Clamp(value.Opacity, 0.15, 1) : 1,
            ThemeId = EstateRaceHudThemeIds.Normalize(value.ThemeId)
        };

    private static double Finite(double value, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : fallback;
}

public sealed record DashboardWidgetPlacement(
    bool IsVisible = true,
    double OffsetX = 0,
    double OffsetY = 0);

public sealed record DashboardWidgetLayout(
    DashboardWidgetPlacement? RpmArc = null,
    DashboardWidgetPlacement? SpeedGear = null,
    DashboardWidgetPlacement? EngineOutput = null,
    DashboardWidgetPlacement? Tires = null,
    DashboardWidgetPlacement? Pedals = null,
    DashboardWidgetPlacement? Steering = null,
    DashboardWidgetPlacement? ClassBadge = null)
{
    public DashboardWidgetPlacement Get(DashboardWidgetKind kind) => kind switch
    {
        DashboardWidgetKind.RpmArc => RpmArc ?? new(),
        DashboardWidgetKind.SpeedGear => SpeedGear ?? new(),
        DashboardWidgetKind.EngineOutput => EngineOutput ?? new(),
        DashboardWidgetKind.Tires => Tires ?? new(),
        DashboardWidgetKind.Pedals => Pedals ?? new(),
        DashboardWidgetKind.Steering => Steering ?? new(),
        _ => ClassBadge ?? new()
    };

    public DashboardWidgetLayout Set(
        DashboardWidgetKind kind,
        DashboardWidgetPlacement placement) => kind switch
        {
            DashboardWidgetKind.RpmArc => this with { RpmArc = placement },
            DashboardWidgetKind.SpeedGear => this with { SpeedGear = placement },
            DashboardWidgetKind.EngineOutput => this with { EngineOutput = placement },
            DashboardWidgetKind.Tires => this with { Tires = placement },
            DashboardWidgetKind.Pedals => this with { Pedals = placement },
            DashboardWidgetKind.Steering => this with { Steering = placement },
            _ => this with { ClassBadge = placement }
        };
}

public readonly record struct DashboardWidgetNormalizedBounds(
    double Left,
    double Top,
    double Width,
    double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public static class DashboardWidgetLayoutSettings
{
    private static readonly DashboardWidgetLayout DefaultValue =
        new DashboardWidgetLayout(
            new(),
            new(),
            new(),
            new(),
            new(),
            new(),
            new());

    public static DashboardWidgetLayout Default => DefaultValue;

    public static DashboardWidgetLayout CreateDefault() => DefaultValue;

    public static DashboardWidgetLayout Normalize(DashboardWidgetLayout? value, string? themeId = null)
    {
        if (value is null) return DefaultValue;
        var source = value;
        var normalized = new DashboardWidgetLayout();
        foreach (var kind in Enum.GetValues<DashboardWidgetKind>())
            normalized = normalized.Set(
                kind,
                ClampToCanvas(kind, source.Get(kind), themeId));
        return normalized;
    }

    public static DashboardWidgetNormalizedBounds DefaultBounds(
        DashboardWidgetKind kind, string? themeId = null) => TelemetryHudThemeIds.IsFormula(themeId) ? kind switch
        {
            DashboardWidgetKind.RpmArc => new(442d / 1500, 13d / 380, 616d / 1500, 43d / 380),
            DashboardWidgetKind.SpeedGear => new(612d / 1500, 82d / 380, 798d / 1500, 270d / 380),
            DashboardWidgetKind.EngineOutput => new(90d / 1500, 86d / 380, 1320d / 1500, 274d / 380),
            DashboardWidgetKind.Tires => new(90d / 1500, 202d / 380, 412d / 1500, 158d / 380),
            DashboardWidgetKind.Pedals => new(510d / 1500, 96d / 380, 480d / 1500, 255d / 380),
            DashboardWidgetKind.Steering => new(620d / 1500, 346d / 380, 260d / 1500, 31d / 380),
            _ => new(1144d / 1500, 204d / 380, 120d / 1500, 38d / 380)
        } : kind switch
        {
            DashboardWidgetKind.RpmArc => new(0.055, 0.035, 0.89, 0.39),
            DashboardWidgetKind.SpeedGear => new(0.245, 0.195, 0.25, 0.43),
            DashboardWidgetKind.EngineOutput => new(0.505, 0.195, 0.25, 0.43),
            DashboardWidgetKind.Tires => new(0.075, 0.60, 0.23, 0.275),
            DashboardWidgetKind.Pedals => new(0.395, 0.61, 0.21, 0.275),
            DashboardWidgetKind.Steering => new(0.365, 0.875, 0.27, 0.105),
            _ => new(0.69, 0.61, 0.20, 0.225)
        };

    public static DashboardWidgetPlacement ClampToCanvas(
        DashboardWidgetKind kind,
        DashboardWidgetPlacement placement, string? themeId = null)
    {
        var bounds = DefaultBounds(kind, themeId);
        var normalized = NormalizePlacement(placement);
        return normalized with
        {
            OffsetX = Math.Clamp(
                normalized.OffsetX,
                -bounds.Left,
                1 - bounds.Right),
            OffsetY = Math.Clamp(
                normalized.OffsetY,
                -bounds.Top,
                1 - bounds.Bottom)
        };
    }

    private static DashboardWidgetPlacement NormalizePlacement(
        DashboardWidgetPlacement value) => value with
        {
            OffsetX = Finite(value.OffsetX),
            OffsetY = Finite(value.OffsetY)
        };

    private static double Finite(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
}

public readonly record struct OverlayHudBounds(
    double Left,
    double Top,
    double Width,
    double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width / 2;
    public double CenterY => Top + Height / 2;
}

public static partial class OverlayLayoutGeometry
{
    public static OverlayLayout Normalize(OverlayLayout value)
    {
        var width = FinitePositive(value.Width, 1338.3333333333335);
        var height = FinitePositive(value.Height, 753.3333333333334);
        var left = Finite(value.Left, 622.5);
        var top = Finite(value.Top, 688);
        var scale = OverlayScaleSettings.Normalize(value.Scale);
        var legacyFormula = value.ShowClassicLapHud is null && value.ShowFormulaLapHud is null &&
                            TelemetryHudThemeIds.IsFormula(value.LapThemeId);
        var dashboardTheme = TelemetryHudThemeIds.Normalize(value.DashboardThemeId);
        var activeWidgets = DashboardWidgetLayoutSettings.Normalize(value.DashboardWidgets ??
            (TelemetryHudThemeIds.IsFormula(dashboardTheme) ? value.FormulaDashboardWidgets : value.ClassicDashboardWidgets), dashboardTheme);
        var legacyFormulaScale = value.LapHudAttachedToDashboard ? scale : OverlayScaleSettings.Normalize(value.LapHudScale ?? scale);
        var formulaLeft = value.FormulaLapHudLeft;
        var formulaTop = value.FormulaLapHudTop;
        if (legacyFormula)
        {
            formulaLeft = value.LapHudAttachedToDashboard ? left + width * .45 * scale / 2 : Finite(value.LapHudLeft, left);
            formulaTop = value.LapHudAttachedToDashboard ? top - width * .55 * 270 / 750 * scale - 16 : Finite(value.LapHudTop, top);
        }
        var normalized = value with
        {
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            Scale = scale,
            SeasonalFinishHud = SeasonalFinishHudSettings.Normalize(value.SeasonalFinishHud),
            Opacity = double.IsFinite(value.Opacity) ? Math.Clamp(value.Opacity, 0.25, 1) : 1,
            EstateRaceBackdropOpacity = double.IsFinite(value.EstateRaceBackdropOpacity)
                ? Math.Clamp(value.EstateRaceBackdropOpacity, 0, 1) : 1,
            DashboardThemeId = dashboardTheme,
            // Kept for older layout readers; FORMULA is now an independent HUD.
            LapThemeId = TelemetryHudThemeIds.IsFormula(value.LapThemeId) ? TelemetryHudThemeIds.Classic : TelemetryHudThemeIds.Normalize(value.LapThemeId),
            ShowClassicLapHud = value.ShowClassicLapHud ?? !legacyFormula,
            ShowFormulaLapHud = value.ShowFormulaLapHud ?? legacyFormula,
            FormulaLapHudLeft = formulaLeft is null ? null : Finite(formulaLeft, left),
            FormulaLapHudTop = formulaTop is null ? null : Finite(formulaTop, top),
            FormulaLapHudScale = OverlayScaleSettings.Normalize(value.FormulaLapHudScale ?? (legacyFormula ? legacyFormulaScale : scale)),
            FormulaLapHudAttachedToDashboard = value.FormulaLapHudAttachedToDashboard ?? (legacyFormula && value.LapHudAttachedToDashboard),
            DashboardWidgets = activeWidgets,
            ClassicDashboardWidgets = string.Equals(dashboardTheme, TelemetryHudThemeIds.Classic, StringComparison.OrdinalIgnoreCase)
                ? activeWidgets : value.ClassicDashboardWidgets,
            FormulaDashboardWidgets = TelemetryHudThemeIds.IsFormula(dashboardTheme) ? activeWidgets : value.FormulaDashboardWidgets,
            EstateRaceWidgets = EstateRaceHudLayoutSettings.Normalize(
                value.EstateRaceWidgets),
            EstateRaceHudLeft = Finite(value.EstateRaceHudLeft, left),
            EstateRaceHudTop = Finite(value.EstateRaceHudTop, top),
            EstateRaceHudWidth = FinitePositive(
                value.EstateRaceHudWidth ?? OverlayScaleSettings.ScaledDimension(width, scale),
                OverlayScaleSettings.ScaledDimension(width, scale)),
            EstateRaceHudHeight = FinitePositive(
                value.EstateRaceHudHeight ?? OverlayScaleSettings.ScaledDimension(height, scale),
                OverlayScaleSettings.ScaledDimension(height, scale))
        };
        if (legacyFormula) normalized = normalized with { LapHudLeft = left, LapHudTop = top, LapHudScale = scale, LapHudAttachedToDashboard = true };
        var withLap = normalized.LapHudAttachedToDashboard
            ? AttachLapToDashboard(normalized)
            : normalized with
            {
                LapHudLeft = Finite(normalized.LapHudLeft, left),
                LapHudTop = Finite(normalized.LapHudTop, top),
                LapHudScale = OverlayScaleSettings.Normalize(
                    normalized.LapHudScale ?? scale),
                LapHudAttachedToDashboard = false
            };
        var driftScale = OverlayScaleSettings.Normalize(
            value.DriftHudScale ?? scale);
        var defaultDriftLeft =
            left +
            OverlayScaleSettings.ScaledDimension(width, scale) +
            24;
        var withDrift = withLap with
        {
            DriftHudLeft = Finite(
                value.DriftHudLeft,
                defaultDriftLeft),
            DriftHudTop = Finite(value.DriftHudTop, top),
            DriftHudScale = driftScale
        };
        return withDrift.FormulaLapHudAttachedToDashboard == true ? AttachFormulaLapToDashboardCore(withDrift) : withDrift;
    }

    public static OverlayHudBounds Bounds(
        OverlayLayout value,
        OverlayHudKind kind)
    {
        var layout = Normalize(value);
        var scale = kind switch
        {
            OverlayHudKind.Dashboard => layout.Scale,
            OverlayHudKind.Lap => layout.LapHudScale ?? layout.Scale,
            OverlayHudKind.FormulaLap => layout.FormulaLapHudScale ?? layout.Scale,
            OverlayHudKind.Drift => layout.DriftHudScale ?? layout.Scale,
            _ => 1
        };
        var baseSize = BaseSize(layout, kind);
        return new OverlayHudBounds(
            kind switch
            {
                OverlayHudKind.Dashboard => layout.Left,
                OverlayHudKind.Lap => layout.LapHudLeft ?? layout.Left,
                OverlayHudKind.FormulaLap => layout.FormulaLapHudLeft ?? DefaultFormulaLapLeft(layout),
                OverlayHudKind.Drift => layout.DriftHudLeft ?? layout.Left,
                _ => layout.EstateRaceHudLeft ?? layout.Left
            },
            kind switch
            {
                OverlayHudKind.Dashboard => layout.Top,
                OverlayHudKind.Lap => layout.LapHudTop ?? layout.Top,
                OverlayHudKind.FormulaLap => layout.FormulaLapHudTop ?? layout.Top,
                OverlayHudKind.Drift => layout.DriftHudTop ?? layout.Top,
                _ => layout.EstateRaceHudTop ?? layout.Top
            },
            kind == OverlayHudKind.EstateRace
                ? layout.EstateRaceHudWidth ?? OverlayScaleSettings.ScaledDimension(layout.Width, layout.Scale)
                : OverlayScaleSettings.ScaledDimension(baseSize.Width, scale),
            kind == OverlayHudKind.EstateRace
                ? layout.EstateRaceHudHeight ?? OverlayScaleSettings.ScaledDimension(layout.Height, layout.Scale)
                : OverlayScaleSettings.ScaledDimension(baseSize.Height, scale));
    }

    public static (double Width, double Height) BaseSize(OverlayLayout value, OverlayHudKind kind)
    {
        var width = FinitePositive(value.Width, 1338.3333333333335);
        if (kind == OverlayHudKind.Dashboard && TelemetryHudThemeIds.IsFormula(value.DashboardThemeId))
            return (width, width * 380 / 1500);
        if (kind == OverlayHudKind.FormulaLap)
            return (width * 0.55, width * 0.55 * 270 / 750);
        return (width, FinitePositive(value.Height, 753.3333333333334));
    }

    public static OverlayLayout ChangeTheme(OverlayLayout value, OverlayHudKind kind, string themeId)
    {
        if (kind is not (OverlayHudKind.Dashboard or OverlayHudKind.Lap))
            throw new ArgumentOutOfRangeException(nameof(kind));
        var normalized = Normalize(value);
        if (kind == OverlayHudKind.Lap)
            return normalized with { ShowClassicLapHud = !TelemetryHudThemeIds.IsFormula(themeId), ShowFormulaLapHud = TelemetryHudThemeIds.IsFormula(themeId) };
        var current = Bounds(normalized, kind);
        var nextTheme = TelemetryHudThemeIds.Normalize(themeId);
        var nextWidgets = TelemetryHudThemeIds.IsFormula(nextTheme) ? normalized.FormulaDashboardWidgets
            : string.Equals(nextTheme, TelemetryHudThemeIds.Classic, StringComparison.OrdinalIgnoreCase) ? normalized.ClassicDashboardWidgets : normalized.DashboardWidgets;
        var changed = normalized with { DashboardThemeId = nextTheme, DashboardWidgets = nextWidgets ?? DashboardWidgetLayoutSettings.Default };
        var next = Bounds(changed, kind);
        return Move(changed, kind, current.CenterX - next.Width / 2, current.CenterY - next.Height / 2);
    }

    public static OverlayHudBounds UnionBounds(OverlayLayout value)
    {
        var normalized = Normalize(value);
        var bounds = Enum.GetValues<OverlayHudKind>().Where(kind => IsEnabled(normalized, kind)).Select(kind => Bounds(normalized, kind)).ToArray();
        var left = bounds.Min(item => item.Left);
        var top = bounds.Min(item => item.Top);
        var right = bounds.Max(item => item.Right);
        var bottom = bounds.Max(item => item.Bottom);
        return new OverlayHudBounds(left, top, right - left, bottom - top);
    }

    public static OverlayLayout AttachLapToDashboard(OverlayLayout value)
    {
        var scale = OverlayScaleSettings.Normalize(value.Scale);
        var separatePanels = TelemetryHudThemeIds.IsFormula(value.DashboardThemeId);
        var dashboardSize = BaseSize(value, OverlayHudKind.Dashboard);
        var lapSize = BaseSize(value, OverlayHudKind.Lap);
        var left = Finite(value.Left, 622.5);
        var top = Finite(value.Top, 688);
        return value with
        {
            Scale = scale,
            LapHudLeft = separatePanels ? left + (dashboardSize.Width - lapSize.Width) * scale / 2 : left,
            LapHudTop = separatePanels ? top - lapSize.Height * scale - 16 : top,
            LapHudScale = scale,
            LapHudAttachedToDashboard = true
        };
    }

    public static OverlayLayout DetachLap(OverlayLayout value)
    {
        var normalized = Normalize(value);
        var lap = Bounds(normalized, OverlayHudKind.Lap);
        return normalized with
        {
            LapHudLeft = lap.Left,
            LapHudTop = lap.Top,
            LapHudScale = normalized.LapHudScale ?? normalized.Scale,
            LapHudAttachedToDashboard = false
        };
    }

    public static OverlayLayout Move(
        OverlayLayout value,
        OverlayHudKind kind,
        double left,
        double top)
    {
        var normalized = Normalize(value);
        left = Finite(left, normalized.Left);
        top = Finite(top, normalized.Top);
        if (kind == OverlayHudKind.Dashboard)
        {
            var moved = normalized with { Left = left, Top = top };
            return Normalize(moved);
        }

        if (kind == OverlayHudKind.Lap)
        {
            return DetachLap(normalized) with
            {
                LapHudLeft = left,
                LapHudTop = top
            };
        }

        if (kind == OverlayHudKind.FormulaLap)
            return normalized with { FormulaLapHudLeft = left, FormulaLapHudTop = top, FormulaLapHudAttachedToDashboard = false };

        if (kind == OverlayHudKind.EstateRace)
        {
            return normalized with
            {
                EstateRaceHudLeft = left,
                EstateRaceHudTop = top
            };
        }

        return normalized with
        {
            DriftHudLeft = left,
            DriftHudTop = top
        };
    }

    public static OverlayLayout ScaleAroundCenter(
        OverlayLayout value,
        OverlayHudKind kind,
        double nextScale)
    {
        var normalized = Normalize(value);
        if (kind == OverlayHudKind.EstateRace)
            return normalized;
        var current = Bounds(normalized, kind);
        nextScale = OverlayScaleSettings.Normalize(nextScale);
        var baseSize = BaseSize(normalized, kind);
        var width = OverlayScaleSettings.ScaledDimension(baseSize.Width, nextScale);
        var height = OverlayScaleSettings.ScaledDimension(baseSize.Height, nextScale);
        var left = current.CenterX - width / 2;
        var top = current.CenterY - height / 2;

        if (kind == OverlayHudKind.Dashboard)
        {
            var scaled = normalized with
            {
                Left = left,
                Top = top,
                Scale = nextScale
            };
            return Normalize(scaled);
        }

        if (kind == OverlayHudKind.Lap)
        {
            return DetachLap(normalized) with
            {
                LapHudLeft = left,
                LapHudTop = top,
                LapHudScale = nextScale
            };
        }
        if (kind == OverlayHudKind.FormulaLap)
            return normalized with { FormulaLapHudLeft = left, FormulaLapHudTop = top, FormulaLapHudScale = nextScale, FormulaLapHudAttachedToDashboard = false };
        return normalized with
        {
            DriftHudLeft = left,
            DriftHudTop = top,
            DriftHudScale = nextScale
        };
    }

    private static double Finite(double? value, double fallback) =>
        value is double candidate && double.IsFinite(candidate)
            ? candidate
            : fallback;

    private static double FinitePositive(double value, double fallback) =>
        double.IsFinite(value) && value > 0
            ? value
            : fallback;
}

public static class OverlayScaleSettings
{
    public const double Minimum = 0.20;
    public const double Maximum = 1.50;
    public const double Step = 0.01;
    public const double Default = 0.60;

    public static double Normalize(double scale)
    {
        if (!double.IsFinite(scale)) return Default;
        return Math.Clamp(scale, Minimum, Maximum);
    }

    public static double SnapToStep(double scale)
    {
        var clamped = Normalize(scale);
        return Math.Clamp(
            Math.Round(clamped / Step, MidpointRounding.AwayFromZero) * Step,
            Minimum,
            Maximum);
    }

    public static double ScaledDimension(double baseDimension, double scale)
    {
        var safeBaseDimension = double.IsFinite(baseDimension)
            ? Math.Max(1, baseDimension)
            : 1;
        return Math.Max(1, safeBaseDimension * Normalize(scale));
    }
}

public sealed record TelemetryOptions(
    string ListenAddress = "127.0.0.1",
    int Port = 2299,
    TimeSpan? StaleAfter = null,
    int SubscriberCapacity = 1)
{
    public TimeSpan EffectiveStaleAfter => StaleAfter ?? TimeSpan.FromSeconds(1.5);
}
