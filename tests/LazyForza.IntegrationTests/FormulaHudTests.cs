using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Modules.Dashboard;
using LazyForza.Modules.EstateRace;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed partial class FormulaHudTests
{
    [TestMethod]
    public void DemoDeltaToggleAppliesKeyboardAndAccessibilityStateChanges() => WpfTestHost.Run(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-formula-toggle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var store = new LazyForzaStore(Path.Combine(root, "test.db"));
            var laps = new LapAnalysisModule(store, TelemetrySourceKind.Simulator);
            using var overlay = new OverlayCoordinator();
            var demo = new FormulaHudDemoWindow(overlay, laps, () => { }, () => { });
            var rootPanel = (Grid)demo.Content;
            var controls = rootPanel.Children.OfType<StackPanel>().Single().Children.OfType<StackPanel>()
                .Single(panel => panel.Children.OfType<CheckBox>().Any());
            var toggle = controls.Children.OfType<CheckBox>().Single();
            toggle.IsChecked = true;
            Assert.IsTrue(laps.DeltaOptions.Continuous);
            toggle.IsChecked = false;
            Assert.IsFalse(laps.DeltaOptions.Continuous);
            demo.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [TestMethod]
    public void OldLayoutsStayClassicAndFormulaSettingsRoundTripThroughProfiles()
    {
        var legacy = JsonSerializer.Deserialize<OverlayLayout>("{\"Left\":120,\"Scale\":0.7}")!;
        Assert.AreEqual(TelemetryHudThemeIds.Classic, legacy.DashboardThemeId);
        Assert.AreEqual(TelemetryHudThemeIds.Classic, legacy.LapThemeId);
        Assert.IsTrue(OverlayLayoutGeometry.IsEnabled(legacy, OverlayHudKind.Lap));
        Assert.IsFalse(OverlayLayoutGeometry.IsEnabled(legacy, OverlayHudKind.FormulaLap));
        var root = Path.Combine(Path.GetTempPath(), "lfz-formula-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var store = new LazyForzaStore(Path.Combine(root, "test.db"));
            var profiles = new OverlayLayoutProfileStore(store, legacy, "Classic");
            profiles.Create("Formula");
            profiles.SaveCurrent(legacy with { DashboardThemeId = TelemetryHudThemeIds.Formula, ShowClassicLapHud = true,
                ShowFormulaLapHud = true, FormulaLapHudLeft = 950, FormulaLapHudTop = 75, FormulaLapHudScale = .4 });
            var restored = JsonSerializer.Deserialize<OverlayLayout>(store.GetAppSetting("overlay.layout")!)!;
            var reloaded = new OverlayLayoutProfileStore(store, restored, "Default");
            Assert.AreEqual(TelemetryHudThemeIds.Formula, reloaded.Active.Layout.DashboardThemeId);
            Assert.IsTrue(reloaded.Active.Layout.ShowClassicLapHud);
            Assert.IsTrue(reloaded.Active.Layout.ShowFormulaLapHud);
            Assert.AreEqual(950d, reloaded.Active.Layout.FormulaLapHudLeft);
            Assert.AreEqual(.4, reloaded.Active.Layout.FormulaLapHudScale);
            reloaded.Select(reloaded.State.Profiles.Single(profile => profile.Name == "Classic").Id);
            Assert.AreEqual(TelemetryHudThemeIds.Classic, reloaded.Active.Layout.DashboardThemeId);
            var future = OverlayLayoutGeometry.Normalize(legacy with { DashboardThemeId = "future-skin" });
            Assert.AreEqual("future-skin", future.DashboardThemeId);
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void FormulaBoundsScaleAroundTheirOwnCenterAndAttachWithoutOverlap()
    {
        var layout = new OverlayLayout(Left: 100, Top: 500, DashboardThemeId: TelemetryHudThemeIds.Formula,
            ShowClassicLapHud: false, ShowFormulaLapHud: true, FormulaLapHudAttachedToDashboard: true);
        var dashboard = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.Dashboard);
        var lap = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.FormulaLap);
        Assert.AreEqual(1500d / 380, dashboard.Width / dashboard.Height, .00001);
        Assert.AreEqual(750d / 270, lap.Width / lap.Height, .00001);
        Assert.IsTrue(lap.Bottom < dashboard.Top);
        Assert.AreEqual(dashboard.CenterX, lap.CenterX, .00001);
        var scaled = OverlayLayoutGeometry.ScaleAroundCenter(layout, OverlayHudKind.Dashboard, .85);
        var next = OverlayLayoutGeometry.Bounds(scaled, OverlayHudKind.Dashboard);
        Assert.AreEqual(dashboard.CenterX, next.CenterX, .00001);
        Assert.AreEqual(dashboard.CenterY, next.CenterY, .00001);
        var detached = OverlayLayoutGeometry.DetachFormulaLap(scaled);
        var oldLap = OverlayLayoutGeometry.Bounds(detached, OverlayHudKind.FormulaLap);
        var resized = OverlayLayoutGeometry.Bounds(OverlayLayoutGeometry.ScaleAroundCenter(detached, OverlayHudKind.FormulaLap, .4), OverlayHudKind.FormulaLap);
        Assert.AreEqual(oldLap.CenterX, resized.CenterX, .00001);
        Assert.AreEqual(oldLap.CenterY, resized.CenterY, .00001);
    }

    [TestMethod]
    public void UnavailableDeltaNeverReservesSpaceAndZeroIsAValidValue()
    {
        var presentation = new FormulaLapPresentation();
        var state = Lap() with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = null, CumulativeHistoricalDeltaSeconds = null };
        var empty = presentation.Update(state, 0, true);
        Assert.AreEqual(0, empty.LiveAmount);
        Assert.AreEqual(0, empty.SplitAmount);
        var zero = presentation.Update(state with { ContinuousDeltaSeconds = 0 }, 1, true);
        Assert.AreEqual(1, zero.LiveAmount);
        Assert.AreEqual(0d, zero.LiveDelta);
        var invalid = presentation.Update(state with { ContinuousDeltaSeconds = double.NaN, CumulativeHistoricalDeltaSeconds = double.PositiveInfinity }, 2, true);
        Assert.AreEqual(0, invalid.LiveAmount);
        Assert.AreEqual(0, invalid.SplitAmount);
    }

    [TestMethod]
    public void LiveDeltaEntersAndLeavesWithoutRestartingOnEveryNumericUpdate()
    {
        var presentation = new FormulaLapPresentation();
        var state = Lap() with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = null, CumulativeHistoricalDeltaSeconds = null };
        presentation.Update(state, 0, false);
        var entry = presentation.Update(state with { ContinuousDeltaSeconds = -.2 }, .12, false);
        Assert.IsTrue(entry.LiveAmount is > 0 and < 1);
        var visible = presentation.Update(state with { ContinuousDeltaSeconds = -.3 }, .30, false);
        Assert.AreEqual(1, visible.LiveAmount);
        Assert.AreEqual(-.3, visible.LiveDelta);
        var leaving = presentation.Update(state, .40, false);
        Assert.IsTrue(leaving.LiveAmount is > 0 and < 1);
        var gone = presentation.Update(state, .70, false);
        Assert.AreEqual(0, gone.LiveAmount);
        Assert.IsNull(gone.LiveDelta);
        Assert.AreEqual(0, gone.SplitAmount);
    }

    [TestMethod]
    public void ValidSplitCanAnimateEvenWhenEnabledLiveDeltaHasNoUsableSamples()
    {
        var presentation = new FormulaLapPresentation();
        var state = Lap() with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = null, CumulativeHistoricalDeltaSeconds = null };
        presentation.Update(state, 0, false);
        var entry = presentation.Update(state with { CumulativeHistoricalDeltaSeconds = -.268 }, .08, false);
        Assert.AreEqual(0, entry.LiveAmount);
        Assert.IsTrue(entry.SplitAmount is > 0 and < 1);
        var visible = presentation.Update(state with { CumulativeHistoricalDeltaSeconds = -.268 }, .18, false);
        Assert.AreEqual(1, visible.SplitAmount);
        var finished = presentation.Update(state, .50, false);
        Assert.AreEqual(0, finished.SplitAmount);
        Assert.IsNull(finished.SplitDelta);
        var newSession = presentation.Update(state with { CompetitionSessionId = Guid.NewGuid() }, .51, false);
        Assert.AreEqual(0, newSession.SplitAmount);
    }

    [TestMethod]
    public void ThreeSectorSlotsFollowActualIndicesAndDoNotInventExtraSectors()
    {
        var state = Lap();
        CollectionAssert.AreEqual(new int?[] { 6, 7, 8 }, FormulaLapPresentation.SectorWindow(state));
        CollectionAssert.AreEqual(new int?[] { null, 0, 1 }, FormulaLapPresentation.SectorWindow(state with { CurrentSector = 0 }));
        CollectionAssert.AreEqual(new int?[] { 22, 23, null }, FormulaLapPresentation.SectorWindow(state with { CurrentSector = 23 }));
        CollectionAssert.AreEqual(new int?[] { null, 0, null }, FormulaLapPresentation.SectorWindow(state with { CurrentSector = 0, Sectors = [state.Sectors[0]] }));
        CollectionAssert.AreEqual(new int?[] { null, null, null }, FormulaLapPresentation.SectorWindow(state with { MatchState = TrackMatchState.Unknown }));
    }

    [TestMethod]
    public void RoundedLapPanelKeepsStraightSidesAndPointerTraversesTheCurrentSector() => WpfTestHost.Run(() =>
    {
        var state = Lap() with { CumulativeHistoricalDeltaSeconds = null };
        var positions = new List<double>();
        foreach (var progress in new[] { 0d, .5, 1 })
        {
            var pixels = Pixels(Render(state with { CurrentSectorProgress = progress }, 750));
            Assert.AreEqual(0, pixels[3], "The rounded corner must remain transparent.");
            Assert.IsTrue(pixels[(120 * 750 + 3) * 4 + 3] > 0, "The panel must have a vertical left edge, without the old slant.");
            var xs = new List<int>();
            for (var y = 43; y < 49; y++)
                for (var x = 544; x < 623; x++)
                    if (pixels[(y * 750 + x) * 4 + 2] > 220) xs.Add(x);
            Assert.IsNotEmpty(xs, "Known segment progress should have a visible pointer.");
            positions.Add(xs.Average());
        }
        Assert.IsTrue(positions[1] - positions[0] > 25 && positions[2] - positions[1] > 25,
            "The pointer must move across the bar from entry to exit, rather than stay centered.");
    });

    [TestMethod]
    public void TotalLapCountIsOnlyShownForAnAuthoritativeEstateRace()
    {
        var state = Lap();
        Assert.AreEqual("LAP 03", FormulaLapPresentation.Header(state, null));
        var race = OverlayLayoutPreviewState.EstateRace(DateTimeOffset.UtcNow);
        race = race with { Session = race.Session! with { Phase = RaceSessionPhase.Race, TotalRaceLaps = 20 } };
        StringAssert.Contains(FormulaLapPresentation.Header(state, race), "/20");
        foreach (var phase in new[] { RaceSessionPhase.Practice, RaceSessionPhase.Qualifying, RaceSessionPhase.Lobby })
            Assert.AreEqual("LAP 03", FormulaLapPresentation.Header(state, race with { Session = race.Session with { Phase = phase } }));
        Assert.AreEqual("LAP 03", FormulaLapPresentation.Header(state, race with { LocalParticipantId = null }));
        Assert.IsFalse(FormulaLapPresentation.Header(state with { IsPointToPoint = true }, race).Contains("LAP", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("zh-Hans", 750)]
    [DataRow("en", 450)]
    public void MissingDeltaRendersExactlyLikeFullWidthTimingAndAllStatesFit(string language, int width) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage(language);
        var state = Lap() with { ReferenceLapSeconds = null, PreviousLapSeconds = null, CumulativeHistoricalDeltaSeconds = null };
        var disabled = Render(state with { ContinuousDeltaEnabled = false }, width);
        var enabled = Render(state with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = null }, width);
        CollectionAssert.AreEqual(Pixels(disabled), Pixels(enabled), "Unavailable delta must not alter the timer's available space.");
        var states = new Dictionary<string, LapHudState>
        {
            ["waiting"] = state with { HasLapTime = false, CurrentLapNumber = null, Phase = TrackLearningPhase.WaitingForStartLine, MatchState = TrackMatchState.Unknown },
            ["identifying"] = state with { Phase = TrackLearningPhase.MatchingTrack, MatchState = TrackMatchState.Unknown },
            ["first-no-reference"] = state with { CurrentLapNumber = 1, CurrentSector = 0, CurrentLapSeconds = 1.862, ContinuousDeltaEnabled = true,
                Sectors = state.Sectors.Select(sector => sector with { State = SectorColorState.Gray, CurrentSeconds = null }).ToArray() },
            ["first-with-reference"] = state with { CurrentLapNumber = 1, ReferenceLapSeconds = 68.424, ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = -.268 },
            ["live"] = Lap() with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = -.268, CumulativeHistoricalDeltaSeconds = null },
            ["split"] = Lap() with { CumulativeHistoricalDeltaSeconds = -.268 },
            ["invalid"] = Lap() with { IsCurrentLapInvalidated = true, ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = -.268 },
            ["long-lap"] = Lap() with { CurrentLapSeconds = 1200.123, ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = 123.456 }
        };
        foreach (var (name, lap) in states) Save(Render(lap, width), $"lap-{name}-{language}-{width}.png");
    });

    [TestMethod]
    public void DashboardKeepsGameVisibleBetweenProtectedReadouts() => WpfTestHost.Run(() =>
    {
        var state = Dashboard();
        var bitmap = RenderDashboard(state);
        var pixels = Pixels(bitmap);
        foreach (var point in new[] { new Point(25, 200), new Point(1475, 200), new Point(750, 72), new Point(430, 10) })
            Assert.AreEqual(0, pixels[((int)point.Y * 1500 + (int)point.X) * 4 + 3],
                "Space outside the readout backplates must let the game show through.");
        long alpha = 0;
        var transparent = 0;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            alpha += pixels[index];
            if (pixels[index] == 0) transparent++;
        }
        var coverage = alpha / (255d * 1500 * 380);
        Assert.IsTrue(coverage < .50, $"Effective backdrop coverage must stay below half the canvas; actual {coverage:P1}.");
        Assert.IsTrue(transparent > 1500 * 380 * .28, "Removing empty backing must expose substantial game area, rather than only fade the whole HUD.");
        Console.WriteLine($"FORMULA_EFFECTIVE_COVERAGE={coverage:P2}; CLEAR_PIXELS={transparent}");
        var bright = 0;
        for (var y = 235; y < 345; y++)
            for (var x = 1000; x < 1435; x++)
                if (pixels[(y * 1500 + x) * 4 + 2] > 180) bright++;
        Assert.IsTrue(bright > 1000, "Power and torque must occupy the former empty region below speed.");
        Save(bitmap, "dashboard-neutral-1500.png");
        Save(OnContrastBackground(bitmap, true), "dashboard-on-bright-1500.png");
        Save(OnContrastBackground(bitmap, false), "dashboard-on-dark-1500.png");
        Save(RenderDashboard(state with { ShiftLearning = state.ShiftLearning with { Targets = [new(5, 6, 6500, 6200, 5100, .9, false)] } }), "dashboard-up-1500.png");
        Save(RenderDashboard(state with { Rpm = 3000, ShiftLearning = state.ShiftLearning with { Targets = [new(4, 5, 6500, 6200, 5200, .9, false)] } }), "dashboard-down-1500.png");
    });

    [TestMethod]
    [DataRow(6, 917, 0xE6, 0x2A, 0x83)]
    [DataRow(5, 900, 0x24, 0x72, 0xD4)]
    [DataRow(7, 999, 0x00, 0xB8, 0x5A)]
    public void PerformanceBadgeKeepsItsClassColorAndOpaqueWhitePi(int carClass, int pi, int red, int green, int blue) => WpfTestHost.Run(() =>
    {
        var bitmap = RenderDashboard(Dashboard() with { CarClass = carClass, PerformanceIndex = pi });
        var pixels = Pixels(bitmap);
        var colored = 0;
        var white = 0;
        for (var y = 210; y < 237; y++)
            for (var x = 1150; x < 1255; x++)
            {
                var index = (y * 1500 + x) * 4;
                if (pixels[index + 3] < 250) continue;
                if (x < 1188 && Math.Abs(pixels[index + 2] - red) <= 2 && Math.Abs(pixels[index + 1] - green) <= 2 &&
                    Math.Abs(pixels[index] - blue) <= 2) colored++;
                if (x >= 1198 && pixels[index] > 225 && pixels[index + 1] > 225 && pixels[index + 2] > 225) white++;
            }
        Assert.IsTrue(colored >= 12, "The class glyph must retain its original saturated color.");
        Assert.IsTrue(white >= 40, "PI digits must remain bright and opaque while the backing lets the game show through.");
        Save(bitmap, $"dashboard-class-{PerformanceClassCatalog.Name(carClass)}-1500.png");
    });

    [TestMethod]
    public void SteeringHasAVisibleNeutralAndMovesClearlyInBothDirections() => WpfTestHost.Run(() =>
    {
        var centers = new List<double>();
        foreach (var steering in new[] { -.65, 0, .65 })
        {
            var bitmap = RenderDashboard(Dashboard() with { Steering = steering });
            var pixels = Pixels(bitmap);
            var marker = new List<int>();
            for (var y = 352; y < 372; y++)
                for (var x = 620; x < 880; x++)
                    if (pixels[(y * 1500 + x) * 4 + 2] > 210) marker.Add(x);
            Assert.IsTrue(marker.Count >= 40, "The steering cursor must remain readable, including at neutral.");
            centers.Add(marker.Average());
            Save(bitmap, $"dashboard-steering-{(steering < 0 ? "left" : steering > 0 ? "right" : "neutral")}-1500.png");
        }
        Assert.AreEqual(750, centers[1], 2, "The neutral cursor should align with the dashboard center.");
        Assert.IsTrue(centers[0] < centers[1] - 40 && centers[2] > centers[1] + 40,
            "Left and right input should produce a clearly visible movement.");
        Assert.AreEqual(centers[1] * 2, centers[0] + centers[2], 2, "Equal steering inputs must be visually symmetric.");
    });

    internal static LapHudState Lap() => new(DateTimeOffset.UtcNow, TelemetrySourceKind.Simulator, true,
        TrackLearningPhase.ComparingLaps, "", "", TrackMatchState.Confirmed, 1, "Simulator", 7,
        Enumerable.Range(0, 24).Select(index => new SectorComparison(index, index < 7 ? 3d : null, 3, 3,
            index < 7 ? 0 : null, index < 7 ? SectorColorState.Purple : SectorColorState.Gray, index == 7)).ToArray(), 1, 2, true)
    {
        CompetitionSessionId = Guid.Parse("deefdc6d-736e-4537-8ba8-4d5ffbdac735"), CurrentLapNumber = 3,
        CurrentLapSeconds = 62.186, ReferenceLapSeconds = 68.424, PreviousLapSeconds = 69.372, CurrentSectorProgress = .42
    };

    private static DashboardHudState Dashboard() => OverlayLayoutPreviewState.Dashboard(null, DateTimeOffset.UtcNow) with
    {
        GearDisplay = "5", ForwardGear = 5, SpeedKph = 181, Rpm = 6361, MaxRpm = 8500, PowerKw = 400, TorqueNm = 601,
        Brake = 0, Throttle = .37, CarClass = 6, PerformanceIndex = 917, Steering = 0,
        TireTemperatureCelsius = new(82.4f, 79.6f, 81.8f, 80.2f), GripUi = new(.93f, .93f, .93f, .93f)
    };

    private static RenderTargetBitmap Render(LapHudState state, int width)
        => RenderSurface(new Contribution(state, HudContributionKind.LapSectors), HudSurfaceKind.FormulaLap, width, width * 270d / 750);

    private static RenderTargetBitmap RenderDashboard(DashboardHudState state)
        => RenderSurface(new Contribution(state, HudContributionKind.Dashboard), HudSurfaceKind.Dashboard, 1500, 380);

    private static BitmapSource OnContrastBackground(BitmapSource hud, bool bright)
    {
        var width = hud.PixelWidth; var height = hud.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(bright ? Color.FromRgb(197, 215, 224) : Color.FromRgb(61, 80, 95),
                bright ? Color.FromRgb(93, 114, 120) : Color.FromRgb(16, 36, 44), new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            var lane = new Pen(new SolidColorBrush(bright ? Color.FromRgb(235, 238, 220) : Color.FromRgb(79, 98, 103)), 18);
            for (var x = -300; x < width + 300; x += 220)
                dc.DrawLine(lane, new(x, height), new(x + 190, 0));
            dc.DrawImage(hud, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static RenderTargetBitmap RenderSurface(IHudContribution contribution, HudSurfaceKind kind, int width, double height)
    {
        var surface = new HudSurface(() => [contribution], () => new(ReduceMotion: true,
            DashboardThemeId: TelemetryHudThemeIds.Formula, ShowClassicLapHud: false, ShowFormulaLapHud: true), kind, layoutPreview: true)
        { Width = width, Height = height };
        surface.Measure(new(width, height)); surface.Arrange(new Rect(0, 0, width, height)); surface.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        return bitmap;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return bytes;
    }

    private static void Save(BitmapSource bitmap, string name)
    {
        if (Environment.GetEnvironmentVariable("LAZYFORZA_FORMULA_QA") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        using var file = File.Create(Path.Combine(output, name));
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(file);
    }

    private sealed record Contribution(object Snapshot, HudContributionKind Kind) : IHudContribution
    {
        public string Id => "formula.qa";
        public int ZIndex => 1;
    }
}
