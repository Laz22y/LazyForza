using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.App;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class MapThemeTests
{
    [TestMethod]
    public void ExistingMapNavigationUpdatesWhenApplicationReplacesItsAccentResource()
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-map-theme-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppAccentColors.Apply(AppAccentColor.DefaultBlue);
                var directories = new LazyForza.Storage.DataDirectoryService(path); directories.EnsureCreated();
                using var store = new LazyForza.Storage.LazyForzaStore(directories.DatabasePath);
                using var workspace = new MapWorkspace(store, directories, null);
                typeof(MapWorkspace).GetMethod("SetResourcesVisible", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workspace, [false]);
                var tabs = (List<Button>)typeof(MapWorkspace).GetField("tabs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(workspace)!;
                try
                {
                    foreach (var theme in AppAccentColors.Definitions)
                    {
                        AppAccentColors.Apply(theme.Value); Application.Current.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
                        for (var index = 0; index < 3; index++)
                        {
                            typeof(MapWorkspace).GetField("tab", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(workspace, index);
                            typeof(MapWorkspace).GetMethod("SetResourcesVisible", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workspace, [false]);
                            Assert.AreEqual(theme.Color, ((SolidColorBrush)tabs[index].Foreground).Color);
                            Assert.AreEqual(theme.Color, ((SolidColorBrush)tabs[index].BorderBrush).Color);
                            Assert.AreEqual(2d, tabs[index].BorderThickness.Bottom);
                        }
                    }
                }
                finally { AppAccentColors.Apply(AppAccentColor.DefaultBlue); }
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    [TestMethod]
    public void ExistingCalendarChartsAndPlaybackFollowAllSixAccentChoices() => WpfTestHost.Run(() =>
    {
        AppAccentColors.Apply(AppAccentColor.DefaultBlue);
        var bar = (LinearGradientBrush)MapSummaryVisuals.Bar;
        var selection = (LinearGradientBrush)MapSummaryVisuals.Selection;
        var tint = (SolidColorBrush)MapSummaryVisuals.Tint(.4);
        var source = MapSummaryVisuals.Accent;
        var map = new MapView { TrailBrush = MapSummaryVisuals.Accent };
        using var playback = new MapTrailPlaybackView(map);
        try
        {
            foreach (var theme in AppAccentColors.Definitions)
            {
                AppAccentColors.Apply(theme.Value);
                Application.Current.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
                var expected = theme.Color;
                Assert.AreEqual(expected, tint.Color, $"source={source.Color}, resource={MapSummaryVisuals.Accent.Color}, frozen={source.IsFrozen}, same={ReferenceEquals(source, MapSummaryVisuals.Accent)}, binding={System.Windows.Data.BindingOperations.GetBindingExpression(tint, SolidColorBrush.ColorProperty)?.Status}"); Assert.AreEqual(.4, tint.Opacity);
                Assert.AreEqual(expected, map.TrailBrush.Color); Assert.AreEqual(expected, playback.TrailBrush.Color);
                Assert.IsTrue(bar.GradientStops[0].Color.R >= bar.GradientStops[1].Color.R);
                Assert.IsTrue(bar.GradientStops[0].Color.G >= bar.GradientStops[1].Color.G);
                Assert.IsTrue(bar.GradientStops[0].Color.B >= bar.GradientStops[1].Color.B);
                foreach (var stop in selection.GradientStops)
                {
                    var color = stop.Color;
                    var luminance = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
                    Assert.IsTrue(1.05 / (luminance + .05) >= 4.5, $"{theme.Value} must retain readable light selection text.");
                }
                // Actual static footprints and density use the same accent as the playback surface.
                var drawing = new MapFootprintDrawing([[new(0, 50), new(100, 50)]], [(new(50, 50), 1)]);
                var viewport = new MapViewport();
                foreach (var heatmap in new[] { false, true })
                {
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen()) drawing.Draw(dc, viewport, 100, 100, heatmap, expected);
                    var groups = DescendantBrushes(visual.Drawing).OfType<SolidColorBrush>().Select(b => b.Color).ToArray();
                    if (!heatmap) Assert.IsTrue(groups.Any(c => c.R == expected.R && c.G == expected.G && c.B == expected.B));
                }
            }
        }
        finally { AppAccentColors.Apply(AppAccentColor.DefaultBlue); }
        static double Linear(byte value) { var v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
    });
    private static IEnumerable<Brush> DescendantBrushes(Drawing drawing)
    {
        if (drawing is GeometryDrawing geometry)
        { if (geometry.Brush is { } brush) yield return brush; if (geometry.Pen?.Brush is { } pen) yield return pen; }
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children) foreach (var brush in DescendantBrushes(child)) yield return brush;
    }
}
