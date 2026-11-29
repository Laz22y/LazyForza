using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Domain;
using LazyForza.App;
using LazyForza.Modules.Abstractions;
using LazyForza.Overlay;

namespace LazyForza.IntegrationTests;

public sealed partial class FormulaHudTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LegacyFormulaLayoutsKeepTheirPlacementDuringMigration(bool attached)
    {
        var legacy = new OverlayLayout(Left: 120, Top: 650, Scale: .7,
            LapHudLeft: 900, LapHudTop: 80, LapHudScale: .35, LapHudAttachedToDashboard: attached,
            DashboardThemeId: TelemetryHudThemeIds.Formula, LapThemeId: TelemetryHudThemeIds.Formula);
        var migrated = OverlayLayoutGeometry.Normalize(JsonSerializer.Deserialize<OverlayLayout>(JsonSerializer.Serialize(legacy))!);
        var formula = OverlayLayoutGeometry.Bounds(migrated, OverlayHudKind.FormulaLap);
        var oldScale = attached ? legacy.Scale : legacy.LapHudScale!.Value;
        Assert.IsFalse(migrated.ShowClassicLapHud);
        Assert.IsTrue(migrated.ShowFormulaLapHud);
        Assert.AreEqual(attached, migrated.FormulaLapHudAttachedToDashboard);
        Assert.AreEqual(oldScale, migrated.FormulaLapHudScale);
        Assert.AreEqual(attached ? legacy.Left + legacy.Width * .45 * oldScale / 2 : legacy.LapHudLeft!.Value, formula.Left, 1e-8);
        Assert.AreEqual(attached ? legacy.Top - legacy.Width * .55 * 270 / 750 * oldScale - 16 : legacy.LapHudTop!.Value, formula.Top, 1e-8);
        Assert.AreEqual(migrated, OverlayLayoutGeometry.Normalize(migrated));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void LapSwitchesAndPositionsPersistIndependently(bool classicVisible, bool formulaVisible)
    {
        var layout = OverlayLayoutGeometry.Normalize(new OverlayLayout(ShowClassicLapHud: classicVisible,
            ShowFormulaLapHud: formulaVisible, LapHudAttachedToDashboard: false,
            LapHudLeft: 50, LapHudTop: 300, LapHudScale: .6, FormulaLapHudLeft: 900, FormulaLapHudTop: 60, FormulaLapHudScale: .4));
        var classic = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.Lap);
        var formula = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.FormulaLap);
        var moved = OverlayLayoutGeometry.Move(layout, OverlayHudKind.FormulaLap, 750, 100);
        Assert.AreEqual(classic, OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.Lap));
        moved = OverlayLayoutGeometry.ScaleAroundCenter(moved, OverlayHudKind.FormulaLap, .55);
        Assert.AreEqual(classic, OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.Lap));
        Assert.AreEqual(750 + formula.Width / 2, OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.FormulaLap).CenterX, 1e-8);
        var formulaAfter = OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.FormulaLap);
        moved = OverlayLayoutGeometry.ScaleAroundCenter(OverlayLayoutGeometry.Move(moved, OverlayHudKind.Lap, 20, 250), OverlayHudKind.Lap, .8);
        Assert.AreEqual(formulaAfter, OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.FormulaLap));
        var restored = OverlayLayoutGeometry.Normalize(JsonSerializer.Deserialize<OverlayLayout>(JsonSerializer.Serialize(moved))!);
        Assert.AreEqual(moved, restored);
        Assert.AreEqual(classicVisible, OverlayLayoutGeometry.IsEnabled(restored, OverlayHudKind.Lap));
        Assert.AreEqual(formulaVisible, OverlayLayoutGeometry.IsEnabled(restored, OverlayHudKind.FormulaLap));
    }

    [TestMethod]
    public void DashboardSkinChangesKeepCenterAndRememberEachWidgetLayout()
    {
        var classicWidgets = DashboardWidgetLayoutSettings.Default
            .Set(DashboardWidgetKind.Tires, new(false, .02, -.04));
        var original = OverlayLayoutGeometry.Normalize(new OverlayLayout(DashboardWidgets: classicWidgets));
        var center = OverlayLayoutGeometry.Bounds(original, OverlayHudKind.Dashboard);
        var formula = OverlayLayoutGeometry.ChangeTheme(original, OverlayHudKind.Dashboard, TelemetryHudThemeIds.Formula);
        var formulaBounds = OverlayLayoutGeometry.Bounds(formula, OverlayHudKind.Dashboard);
        Assert.AreEqual(center.CenterX, formulaBounds.CenterX, 1e-8);
        Assert.AreEqual(center.CenterY, formulaBounds.CenterY, 1e-8);
        Assert.IsTrue(formula.DashboardWidgets!.Get(DashboardWidgetKind.Tires).IsVisible);
        var formulaWidgets = formula.DashboardWidgets.Set(DashboardWidgetKind.ClassBadge, new(false, -.03));
        formula = OverlayLayoutGeometry.Normalize(formula with { DashboardWidgets = formulaWidgets });
        var restored = OverlayLayoutGeometry.ChangeTheme(formula, OverlayHudKind.Dashboard, TelemetryHudThemeIds.Classic);
        Assert.AreEqual(classicWidgets, restored.DashboardWidgets);
        var again = OverlayLayoutGeometry.ChangeTheme(restored, OverlayHudKind.Dashboard, TelemetryHudThemeIds.Formula);
        Assert.AreEqual(formulaWidgets, again.DashboardWidgets);
    }

    [TestMethod]
    public void BothAttachedLapHudsStaySeparatedAndFollowDashboardMovement()
    {
        var layout = OverlayLayoutGeometry.AttachFormulaLapToDashboard(new OverlayLayout(Top: 1200,
            DashboardThemeId: TelemetryHudThemeIds.Formula, ShowClassicLapHud: true, ShowFormulaLapHud: true));
        var classic = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.Lap);
        var formula = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.FormulaLap);
        var dashboard = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.Dashboard);
        Assert.IsTrue(formula.Bottom < classic.Top);
        Assert.IsTrue(classic.Bottom < dashboard.Top);
        Assert.AreEqual(classic.CenterX, formula.CenterX, 1e-8);
        var moved = OverlayLayoutGeometry.Move(layout, OverlayHudKind.Dashboard, layout.Left + 50, layout.Top + 20);
        var next = OverlayLayoutGeometry.Bounds(moved, OverlayHudKind.FormulaLap);
        Assert.AreEqual(formula.Left + 50, next.Left, 1e-8);
        Assert.AreEqual(formula.Top + 20, next.Top, 1e-8);
        Assert.AreEqual(layout.FormulaLapHudScale, moved.FormulaLapHudScale);
    }

    [TestMethod]
    public void RuntimeLapSurfacesShareSnapshotAndToggleWithoutAffectingTheOther() => WpfTestHost.Run(() =>
    {
        var snapshot = Lap();
        var contribution = new Contribution(snapshot, HudContributionKind.LapSectors);
        var layout = new OverlayLayout(Left: 30, Top: 400, Width: 750, Height: 420, Scale: .6,
            LapHudLeft: 30, LapHudTop: 20, LapHudAttachedToDashboard: false,
            ShowClassicLapHud: true, ShowFormulaLapHud: true, FormulaLapHudLeft: 650, FormulaLapHudTop: 20,
            FormulaLapHudScale: 1, ReduceMotion: true);
        var window = new TelemetryOverlayWindow(() => [contribution], layout);
        try
        {
            var host = (Canvas)window.Content;
            foreach (var surface in host.Children.OfType<HudSurface>()) { surface.LayoutPreview = true; surface.InvalidateVisual(); }
            var classicBounds = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.Lap);
            var formulaBounds = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.FormulaLap);
            var classic = host.Children.OfType<HudSurface>().Single(surface => surface.Width == classicBounds.Width && Canvas.GetTop(surface) == 0);
            var formula = host.Children.OfType<HudSurface>().Single(surface => surface.Width == formulaBounds.Width);
            byte[] Capture(HudSurface surface)
            {
                host.Measure(new(window.Width, window.Height)); host.Arrange(new Rect(0, 0, window.Width, window.Height)); host.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.Width), (int)Math.Ceiling(window.Height), 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(host);
                return Pixels(new CroppedBitmap(bitmap, new Int32Rect((int)Canvas.GetLeft(surface), (int)Canvas.GetTop(surface),
                    (int)surface.Width, (int)surface.Height)));
            }
            var formulaPixels = Capture(formula);
            Assert.IsTrue(Capture(classic).Where((_, index) => index % 4 == 3).Any(alpha => alpha > 0));
            Assert.IsTrue(formulaPixels.Where((_, index) => index % 4 == 3).Any(alpha => alpha > 0));
            window.ApplyLayout(layout with { ShowClassicLapHud = false });
            Assert.AreEqual(Visibility.Collapsed, classic.Visibility);
            Assert.AreEqual(Visibility.Visible, formula.Visibility);
            CollectionAssert.AreEqual(formulaPixels, Capture(formula));
            window.ApplyLayout(layout with { ShowFormulaLapHud = false });
            Assert.AreEqual(Visibility.Visible, classic.Visibility);
            Assert.AreEqual(Visibility.Collapsed, formula.Visibility);
            Assert.AreSame(snapshot, contribution.Snapshot);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [DataRow("zh-Hans", 1280)]
    [DataRow("en", 920)]
    public void EditorKeepsLapLayoutsIndependentAndPreviewSwitchesTemporary(string language, int width) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage(language);
        var layout = new OverlayLayout(Left: -9950, Top: -9450, Width: 750, Height: 420, Scale: .5,
            DashboardThemeId: TelemetryHudThemeIds.Formula, ShowClassicLapHud: true, ShowFormulaLapHud: false,
            LapHudLeft: -9950, LapHudTop: -9720, LapHudScale: .5, LapHudAttachedToDashboard: false,
            FormulaLapHudLeft: -9500, FormulaLapHudTop: -9650, FormulaLapHudScale: .4);
        var target = new ForzaHorizonWindowInfo(IntPtr.Zero, "Layout preview", "Test", -10000, -10000, width, 800, 1, "Preview");
        var window = new OverlayLayoutEditorWindow(() => [], layout, target) { ShowActivated = false };
        try
        {
            window.Show(); window.UpdateLayout();
            var method = typeof(OverlayLayoutEditorWindow).GetMethod("CurrentLayout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            OverlayLayout Current() => (OverlayLayout)method.Invoke(window, null)!;
            var before = Current();
            CaptureEditor("dashboard");
            var buttons = EditorElements<ButtonBase>(window).Where(button => button.IsVisible).ToArray();
            for (var i = 0; i < buttons.Length; i++)
            {
                var a = new Rect(buttons[i].TranslatePoint(new Point(), window), buttons[i].RenderSize);
                Assert.IsTrue(a.Left >= 0 && a.Right <= window.ActualWidth + 1, $"Clipped editor control: {buttons[i].Content}");
                for (var j = i + 1; j < buttons.Length; j++)
                {
                    var b = new Rect(buttons[j].TranslatePoint(new Point(), window), buttons[j].RenderSize);
                    var overlap = Rect.Intersect(a, b);
                    Assert.IsTrue(overlap.IsEmpty || overlap.Width < 1 || overlap.Height < 1,
                        $"Overlapping editor controls: {buttons[i].Content} / {buttons[j].Content}");
                }
            }
            var formulaPreview = EditorElements<ToggleButton>(window).Single(button => Equals(button.Content, AppLocalization.Literal("FORMULA 圈速：隐藏")));
            formulaPreview.IsChecked = true; formulaPreview.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.IsFalse(Current().ShowFormulaLapHud);
            var selector = EditorElements<ToggleButton>(window).Single(button => Equals(button.Content, AppLocalization.Literal("FORMULA 圈速 HUD")));
            selector.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var attach = EditorElements<Button>(window).Single(button => Equals(button.Content, AppLocalization.Literal("吸附到仪表盘")));
            Assert.IsTrue(attach.IsEnabled); attach.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var after = Current();
            Assert.IsTrue(after.FormulaLapHudAttachedToDashboard);
            Assert.AreEqual(before.FormulaLapHudScale, after.FormulaLapHudScale);
            Assert.AreEqual(OverlayLayoutGeometry.Bounds(before, OverlayHudKind.Lap), OverlayLayoutGeometry.Bounds(after, OverlayHudKind.Lap));
            Assert.IsTrue(after.ShowClassicLapHud);
            Assert.IsFalse(after.ShowFormulaLapHud);
            CaptureEditor("formula");

            void CaptureEditor(string name)
            {
                if (Environment.GetEnvironmentVariable("LAZYFORZA_HUD_PROFILES_QA") is not { Length: > 0 } output) return;
                window.UpdateLayout(); Directory.CreateDirectory(output);
                VehicleNameUpdateWindowTests.Capture((FrameworkElement)window.Content, window.Background,
                    Path.Combine(output, $"hud-editor-{name}-{language}-{width}.png"));
            }
        }
        finally { window.Close(); }
    });

    private static IEnumerable<T> EditorElements<T>(DependencyObject root)
    {
        if (root is T element) yield return element;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in EditorElements<T>(child)) yield return descendant;
    }
}
