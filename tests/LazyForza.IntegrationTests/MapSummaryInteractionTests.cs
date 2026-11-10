using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Analysis;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Storage;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class MapSummaryInteractionTests
{
    [TestMethod]
    [DataRow("zh-Hans")]
    [DataRow("en")]
    public void ResourceSettingsClearNavigationAndOnlyOfferDownloadsForSelectedMissingResources(string language)
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-map-resource-actions-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppLocalization.UseLanguage(language);
                var directories = new DataDirectoryService(path); directories.EnsureCreated(); Directory.CreateDirectory(directories.MapsPath);
                using var store = new LazyForzaStore(directories.DatabasePath);
                using var workspace = new MapWorkspace(store, directories, null);
                var manager = new MapResourceManager(directories.MapsPath);
                CheckBox Choice(MapResource resource) => Descendants(workspace).OfType<CheckBox>().Single(c => Equals(c.Content, MapResourceControls.Name(resource)));
                void AssertActions(bool available)
                {
                    workspace.Measure(new(1184, 800)); workspace.Arrange(new(0, 0, 1184, 800)); workspace.UpdateLayout();
                    var download = Descendants(workspace).OfType<Button>().Single(b => Equals(b.Content, language == "en" ? "Download selected" : "下载所选资源"));
                    Assert.AreEqual(available ? Visibility.Visible : Visibility.Collapsed, ((FrameworkElement)download.Parent).Visibility);
                    Assert.IsTrue(Descendants(workspace).OfType<Button>().Any(b => Equals(b.Content, language == "en" ? "Import package" : "导入本地资源")));
                    foreach (var tab in Descendants(workspace).OfType<Button>().Where(b => Equals(b.Style, workspace.FindResource("MapTab"))))
                        Assert.AreEqual(0d, tab.BorderThickness.Bottom, "Resource settings must have no selected map tab.");
                }
                // No files: the default missing roads selection permits a download; clearing it does not.
                AssertActions(true); Choice(MapResourceManager.Roads).IsChecked = false; AssertActions(false);
                Choice(MapResourceManager.Full).IsChecked = true; AssertActions(true);
                // An installed, checked resource must not make download controls visible.
                File.WriteAllText(manager.PathFor(MapResourceManager.Roads), "installed fixture");
                Invoke(workspace, "ShowResources"); AssertActions(false); Assert.IsTrue(Choice(MapResourceManager.Roads).IsChecked);
                Choice(MapResourceManager.Full).IsChecked = true; AssertActions(true);
                Choice(MapResourceManager.Full).IsChecked = false; AssertActions(false);
                File.WriteAllText(manager.PathFor(MapResourceManager.Full), "installed fixture");
                Invoke(workspace, "ShowResources"); AssertActions(false);
                workspace.SelectQaTab(2);
                Invoke(workspace, "ShowResources"); AssertActions(false);
                // A failed verification still permits replacing the damaged package.
                Invoke(workspace, "ShowResources", "verification failed"); AssertActions(true);
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    [TestMethod]
    public void InstalledMapStartsWithTheMapLoadingSurfaceInsteadOfResourceSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-map-entry-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppLocalization.UseLanguage("zh-Hans");
                var directories = new DataDirectoryService(path); directories.EnsureCreated();
                using var store = new LazyForzaStore(directories.DatabasePath);
                using (var empty = new MapWorkspace(store, directories, null))
                { Layout(empty); Assert.IsTrue(Labels(empty).Contains("地图资源")); }
                var manager = new MapResourceManager(directories.MapsPath);
                Directory.CreateDirectory(directories.MapsPath);
                File.WriteAllText(manager.PathFor(MapResourceManager.Roads), "pending verification");
                using var installed = new MapWorkspace(store, directories, null);
                Layout(installed);
                CollectionAssert.Contains(Labels(installed), "正在打开地图…");
                CollectionAssert.DoesNotContain(Labels(installed), "地图资源");
                installed.SelectQaTab(2); Layout(installed);
                CollectionAssert.DoesNotContain(Labels(installed), "地图资源");
                Invoke(installed, "ShowResources", "verification failed"); Layout(installed);
                CollectionAssert.Contains(Labels(installed), "verification failed");
                static void Layout(FrameworkElement element) { element.Measure(new(1184, 800)); element.Arrange(new(0, 0, 1184, 800)); element.UpdateLayout(); }
                static string[] Labels(DependencyObject element) => Descendants(element).OfType<TextBlock>().Select(t => t.Text).ToArray();
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    private static FootprintSummary Sample(int month, int day, int car = 123)
    {
        var at = new DateTimeOffset(2026, month, day, 10, 0, 0, TimeSpan.Zero);
        var id = Guid.NewGuid();
        return new(id, "fh6-japan", at, at.AddMinutes(5), 0, car, 4, 800, 2, 2, 4500, 300, 240, 40, $"{at:yyyy-MM-dd}/{id:N}.lfzfoot");
    }
    [TestMethod]
    public void ChartOnlyDrillsIntoRecordedPeriodsAndClearsHoverOnBlankMonths()
    {
        WpfTestHost.Run(() =>
        {
            var report = FootprintReport.Create([Sample(8, 4)], FootprintRange.Create(FootprintPeriod.Year, new(2026, 1, 1)), new(2026, 11, 10));
            var chart = new MapSummaryChart(report); var opened = new List<int>(); var hovers = new List<int?>();
            chart.BucketActivated += opened.Add; chart.BucketHovered += hovers.Add;
            chart.Hover(7); chart.Activate(7); chart.Hover(11); chart.Activate(11); chart.Activate(-1); chart.Hover(999);
            CollectionAssert.AreEqual(new[] { 7 }, opened);
            Assert.AreEqual(7, hovers[0]); Assert.IsNull(hovers[^1]);
        });
    }
    [TestMethod]
    public void DatePickerNavigatesMonthWithoutSelectingUntilADayIsChosen()
    {
        WpfTestHost.Run(() =>
        {
            AppLocalization.UseLanguage("zh-Hans");
            var selected = new List<DateOnly>();
            var picker = new MapSummaryCalendar(new(2026, 11, 9), 0, selected.Add);
            void Click(string name)
            {
                picker.Measure(new(300, 400)); picker.Arrange(new(0, 0, 300, 400)); picker.UpdateLayout();
                var button = Descendants(picker).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
                Assert.IsTrue(button.IsEnabled);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Click("2026年11月");
            Click("2026-10-01");
            Assert.IsEmpty(selected);
            Click("2026-10-18");
            CollectionAssert.AreEqual(new[] { new DateOnly(2026, 10, 18) }, selected);
        });
    }
    [TestMethod]
    public void ChangingReportLayoutsReusesMapWithoutParentConflictsAndSuppressesEmptyRankings()
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-summary-ui-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppLocalization.UseLanguage("zh-Hans");
                var directories = new DataDirectoryService(path); directories.EnsureCreated();
                using var store = new LazyForzaStore(directories.DatabasePath);
                using var workspace = new MapWorkspace(store, directories, null);
                Invoke(workspace, "BuildSummary");
                foreach (var kind in new[] { FootprintPeriod.Month, FootprintPeriod.Year, FootprintPeriod.Day, FootprintPeriod.Month })
                {
                    var report = FootprintReport.Create([Sample(11, 9)], FootprintRange.Create(kind, new(2026, 11, 9)), new(2026, 11, 10));
                    Invoke(workspace, "RenderSummary", report);
                    workspace.Measure(new(1184, 800)); workspace.Arrange(new(0, 0, 1184, 800)); workspace.UpdateLayout();
                    var labels = Descendants(workspace).OfType<TextBlock>().Select(t => t.Text).ToArray();
                    Assert.IsFalse(labels.Contains("常用车辆"));
                    Assert.IsFalse(labels.Contains("里程最多的月份"));
                    Assert.IsTrue(labels.Contains("行驶分布"));
                    if (kind == FootprintPeriod.Year)
                    {
                        var choices = Descendants(workspace).OfType<Button>().ToArray();
                        var november = choices.Single(b => AutomationProperties.GetName(b) == "11月");
                        var december = choices.Single(b => AutomationProperties.GetName(b) == "12月");
                        Assert.IsTrue(november.IsEnabled); Assert.IsFalse(december.IsEnabled);
                        november.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.AreEqual(10, Descendants(workspace).OfType<MapTrailPlaybackView>().Single().SelectedBucket);
                        Assert.IsTrue(Descendants(workspace).OfType<TextBlock>().Any(t => t.Text == "11月"));
                        choices.Single(b => AutomationProperties.GetName(b) == "全年").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.IsNull(Descendants(workspace).OfType<MapTrailPlaybackView>().Single().SelectedBucket);
                        Assert.IsTrue(Descendants(workspace).OfType<TextBlock>().Any(t => t.Text == "2026"));
                    }
                }
                var empty = FootprintReport.Create([], FootprintRange.Create(FootprintPeriod.Month, new(2025, 1, 1)), new(2026, 11, 10));
                Invoke(workspace, "RenderSummary", empty); workspace.UpdateLayout();
                Assert.IsFalse(Descendants(workspace).OfType<MapSummaryChart>().Any());
                Assert.IsTrue(Descendants(workspace).OfType<TextBlock>().Any(t => t.Text == "这段时间暂无足迹"));
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    [TestMethod]
    public void PlaybackPausesWhenDetachedAndMonthSelectionClearsThePlaybackState()
    {
        WpfTestHost.Run(() =>
        {
            var map = new MapView(); var view = new MapTrailPlaybackView(map);
            var timeline = new MapTrailTimeline([new(5, [new(100, 200), new(500, 900)]), new(6, [new(300, 400), new(1000, 1900)])]);
            view.SetTimeline(timeline, 9); view.Seek(.35); Assert.IsTrue(view.HasPlayback);
            view.Toggle(); Assert.IsTrue(view.IsPlaying);
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            Assert.IsFalse(view.IsPlaying); Assert.AreEqual(.35, view.Progress, 1e-8);
            view.Toggle(); Assert.IsTrue(view.IsPlaying);
            view.SelectBucket(6); Assert.IsFalse(view.IsPlaying); Assert.IsFalse(view.HasPlayback); Assert.AreEqual(6, view.SelectedBucket);
            view.SetTimeline(null); Assert.IsNull(view.Timeline); Assert.IsNull(view.SelectedBucket); Assert.IsFalse(view.IsPlaying);
        });
    }
    [TestMethod]
    public void CameraSharesPlaybackProgressAcrossPauseResumeResizeAndSelection()
    {
        WpfTestHost.Run(() =>
        {
            var affine = new MapAffine(1, 0, 0, 0, 1, 0);
            var boundary = MapDisplayBoundary.For(new("test", "Map", "fixture", "map.webp", new('0', 64), 26029, 27987, affine, affine, []));
            var map = new MapView(); var view = new MapTrailPlaybackView(map);
            var timeline = new MapTrailTimeline([new(0, [new(10000, 12000), new(18000, 22000)])]);
            var camera = new MapTrailCamera(boundary, 840, 400, new(10000, 12000), new(10000, 12000, 8000, 10000), true);
            view.SetTimeline(timeline, 9); view.SetCamera(camera); AssertView(camera.End);
            view.Toggle(); AssertView(SystemParameters.ClientAreaAnimation ? camera.Start : camera.End);
            view.Seek(.05); var paused = new MapCameraFrame(map.Viewport.Center, map.Viewport.Zoom);
            AssertView(SystemParameters.ClientAreaAnimation ? camera.At(TimeSpan.FromSeconds(.45)) : camera.End);
            view.Toggle(); AssertView(paused); view.Pause(); AssertView(paused);
            camera = new(boundary, 600, 240, new(10000, 12000), new(10000, 12000, 8000, 10000), true);
            view.SetCamera(camera); Assert.AreEqual(.05, view.Progress, 1e-9);
            AssertView(SystemParameters.ClientAreaAnimation ? camera.At(TimeSpan.FromSeconds(.45)) : camera.End);
            view.Seek(.14); AssertView(camera.End); Assert.IsTrue(view.HasPlayback);
            view.SelectBucket(0); AssertView(camera.End); Assert.IsFalse(view.IsPlaying);
            view.Toggle(); view.Seek(1); AssertView(camera.End); Assert.IsFalse(view.HasPlayback);
            void AssertView(MapCameraFrame expected)
            { Assert.AreEqual(expected.Center, map.Viewport.Center); Assert.AreEqual(expected.Zoom, map.Viewport.Zoom, 1e-10); }
        });
    }
    private static void Invoke(object target, string name, params object[] args) =>
        target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(target, args);
    [TestMethod]
    public void AutomaticReplayRestartsAndSelectedMonthUsesItsOwnContinuousInterval()
    {
        WpfTestHost.Run(() =>
        {
            var view = new MapTrailPlaybackView(new MapView());
            var timeline = new MapTrailTimeline([new(0, [new(0, 0), new(100, 200)]), new(8, [new(800, 500), new(900, 700)])]);
            view.SetTimeline(timeline); view.Seek(.8); view.PlayFromStart();
            Assert.IsTrue(view.IsPlaying); Assert.AreEqual(0d, view.Progress); Assert.IsNull(view.SelectedBucket);
            view.PlayFromStart(8); Assert.AreEqual(8, view.SelectedBucket); Assert.AreEqual(8, view.PlayingBucket);
            Assert.AreEqual(timeline.PlaybackDuration(8), view.PlaybackDuration);
            Assert.AreEqual(timeline.Strokes[1].Start / timeline.End, view.TimelineProgress, 1e-9);
            view.Pause(); view.PlayFromStart(); Assert.IsNull(view.SelectedBucket); Assert.AreEqual(0d, view.TimelineProgress); view.Pause();
        });
    }
    [TestMethod]
    public void RasterPlaybackResetsCompletedTrailsOnSeekAndKeepsJourneyGaps()
    {
        WpfTestHost.Run(() =>
        {
            var map = new MapView(); map.Measure(new(160, 160)); map.Arrange(new(0, 0, 160, 160)); map.Viewport.SetView(new(80, 80), 1);
            using var view = new MapTrailPlaybackView(map);
            view.SetTimeline(new([new(0, [new(20, 40), new(140, 40)]), new(1, [new(20, 100), new(140, 100)])]));
            view.Measure(new(160, 160)); view.Arrange(new(0, 0, 160, 160));
            byte[] Snapshot(double progress)
            {
                view.Seek(progress); view.UpdateLayout();
                var image = new RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32); image.Render(view);
                var pixels = new byte[160 * 160 * 4]; image.CopyPixels(pixels, 640, 0); return pixels;
            }
            var early = Snapshot(.18); var complete = Snapshot(1); var restarted = Snapshot(.18);
            CollectionAssert.AreEqual(early, restarted);
            Assert.IsTrue(complete[(100 * 160 + 100) * 4 + 3] > early[(100 * 160 + 100) * 4 + 3]);
            Assert.AreEqual(0, complete[(70 * 160 + 140) * 4 + 3], "Separate journeys must not acquire a connector.");
        });
    }
    [TestMethod]
    public void MutedTilesKeepTransparencyAndCanBePreparedOffTheDispatcher()
    {
        var encoded = TileCodec.Encode([255, 0, 0, 128, 0, 0, 0, 0], 2, 1, "png", 100);
        var result = Task.Run(() => TileCodec.Mute(TileCodec.Decode(encoded, 2, 1))).GetAwaiter().GetResult();
        Assert.IsTrue(result.IsFrozen);
        var pixels = new byte[8]; result.CopyPixels(pixels, 8, 0);
        Assert.AreEqual(128, pixels[3]); Assert.AreEqual(0, pixels[7]);
        Assert.IsTrue(pixels[0] <= pixels[3] && pixels[1] <= pixels[3] && pixels[2] <= pixels[3]);
    }
    [TestMethod]
    public void TrackCardShowsSavedHistoryAndOpensTheSameTrack()
    {
        var path = Path.Combine(Path.GetTempPath(), "lfz-map-card-" + Guid.NewGuid());
        try
        {
            WpfTestHost.Run(() =>
            {
                AppLocalization.UseLanguage("zh-Hans");
                var directories = new DataDirectoryService(path); directories.EnsureCreated(); using var store = new LazyForzaStore(directories.DatabasePath);
                var track = TrackAlgorithms.BuildTemplate("测试赛道", Enumerable.Range(0, 40).Select(i => new TrackPoint(i * 5, 0, 30, 0, 1, 0)).ToArray());
                store.SaveTrack(track, TrackAlgorithms.CreateSectors(track));
                var last = new DateTimeOffset(2026, 11, 10, 12, 30, 0, TimeSpan.FromHours(8));
                for (var i = 0; i < 3; i++) store.SaveLap(new LapRecord(Guid.NewGuid(), track.Id, 1, TrackAlgorithms.SectorSchemaVersion, Guid.NewGuid(),
                    new(1, 5, 850, 2, 8, 8000, "g3_100", "p300000_t500_r7000"), last.AddMinutes(i - 2), 100, true, null, [], []));
                Guid? opened = null;
                using var workspace = new MapWorkspace(store, directories, null, openAnalysis: id => opened = id);
                var affine = new MapAffine(1, 0, 0, 0, 1, 0);
                var layer = MapRouteLayer.Project(new("test", "Map", "fixture", "map.webp", new('0', 64), 800, 600, affine, affine, []), [track]);
                void Field(string name, object value) => typeof(MapWorkspace).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(workspace, value);
                var card = (Border)typeof(MapWorkspace).GetMethod("CreateRouteInfo", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(workspace, null)!;
                Field("routes", layer); Field("tab", 2); Field("routeInfo", card);
                Invoke(workspace, "ShowRouteInfo", track.Id, new Point(20, 20));
                card.Measure(new(306, 300)); card.Arrange(new(0, 0, 306, 300)); card.UpdateLayout();
                var labels = Descendants(card).OfType<TextBlock>().Select(t => t.Text).ToArray();
                CollectionAssert.Contains(labels, "已有 3 条记录"); CollectionAssert.Contains(labels, $"上次记录  {last.ToLocalTime():yyyy.MM.dd HH:mm}");
                Descendants(card).OfType<Button>().Single(b => Equals(b.Content, "跳转到圈速分析")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.AreEqual(track.Id, opened); Assert.AreEqual(Visibility.Collapsed, card.Visibility); Assert.AreEqual(3, store.CountLaps(track.Id));
            });
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
