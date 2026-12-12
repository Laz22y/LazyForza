using System.Globalization;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.Storage;
using V = LazyForza.App.MapSummaryVisuals;

namespace LazyForza.App;

internal sealed partial class MapWorkspace
{
    private FootprintPeriod summaryPeriod = FootprintPeriod.Month;
    private DateOnly summaryAnchor = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly? summaryEnd;
    private DateOnly summaryToday;
    private long summaryRevision = -1;
    private bool summaryLoading;
    private CancellationTokenSource? summaryCancellation;
    private readonly MapView summaryMap = new()
    {
        ShowScale = false, FollowPosition = false, IsHitTestVisible = false,
        MutedTerrain = true, FeatherTerrain = true, TerrainOpacity = .45, BackgroundColor = Color.FromRgb(15, 22, 28)
    };
    private readonly MapTrailPlaybackView summaryPlayback;
    private readonly ContentControl summaryContent = new();
    private readonly Grid summaryRoot = new();
    private FootprintReport? summaryReport;
    private SummaryScene? summaryScene;
    private MapSummaryChart? summaryChart;
    private TextBlock? summaryMapStatus;
    private Button? summaryDateButton, summaryCustomButton;
    private ConcurrentDictionary<Guid, SummaryTrail> summaryTrails = new();
    private FootprintRange? summaryTrailRange;
    private int summaryTrailStride;
    internal bool SummaryReady => tab == 1 && summaryReport is not null && !summaryLoading;
    internal FootprintReport? SummaryReport => summaryReport;
    internal void SelectQaSummary(FootprintPeriod value, DateOnly date, DateOnly? end = null)
    { summaryPeriod = value; summaryAnchor = date; summaryEnd = end; SelectTab(1); }
    internal void HoverQaSummary(int bucket) => summaryChart?.Hover(bucket);
    internal void ScrollQaSummary(double offset) => (summaryContent.Content as ScrollViewer)?.ScrollToVerticalOffset(offset);
    internal double SummaryScrollableHeight => (summaryContent.Content as ScrollViewer)?.ScrollableHeight ?? 0;

    private void CancelSummary()
    {
        summaryCancellation?.Cancel(); summaryLoading = false;
        summaryPlayback.SetTimeline(null);
        summaryMap.Attach(null);
    }
    private FootprintRange SummaryRange => FootprintRange.Create(summaryPeriod, summaryAnchor, summaryEnd);
    private void BuildSummary()
    {
        summaryRoot.Children.Clear(); summaryRoot.RowDefinitions.Clear();
        summaryRoot.RowDefinitions.Add(new() { Height = new(60) });
        summaryRoot.RowDefinitions.Add(new());
        summaryRoot.Children.Add(SummaryToolbar());
        Grid.SetRow(summaryContent, 1); summaryRoot.Children.Add(summaryContent);
        body.Content = summaryRoot;
        summaryMap.Attach(cache);
        _ = LoadSummaryAsync(true);
    }
    private UIElement SummaryToolbar()
    {
        var toolbar = new Grid();
        toolbar.ColumnDefinitions.Add(new()); toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var divider = new Border { BorderBrush = V.Line, BorderThickness = new(0, 0, 0, 1), VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumnSpan(divider, 2); toolbar.Children.Add(divider);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var segments = new UniformGrid { Columns = 4, Width = 220, Height = 36 };
        var names = new[] { T("日", "Day"), T("周", "Week"), T("月", "Month"), T("年", "Year") };
        for (var i = 0; i < names.Length; i++)
        {
            var choice = (FootprintPeriod)i;
            var button = V.Action(names[i], () => { summaryPeriod = choice; summaryEnd = null; BuildSummary(); });
            button.Padding = new(0); button.Height = 32; button.Margin = new(1); button.BorderThickness = new(0);
            button.Background = choice == summaryPeriod ? V.Selection : Brushes.Transparent;
            segments.Children.Add(button);
        }
        left.Children.Add(new Border { Child = segments, BorderBrush = V.Line, BorderThickness = new(1), CornerRadius = new(6), Background = V.Surface });
        var previous = V.Action(T("上一周期", "Previous period"), () => ShiftSummary(-1), V.Icon("previous", 14));
        previous.Width = 36; previous.Margin = new(20, 0, 12, 0); previous.IsEnabled = SummaryRange.Start.Year > 1900; left.Children.Add(previous);
        var dateContent = new StackPanel { Orientation = Orientation.Horizontal };
        dateContent.Children.Add(V.Label(SummaryDateLabel(), 14));
        var arrow = V.Icon("down", 13); arrow.Margin = new(14, 0, 0, 0); dateContent.Children.Add(arrow);
        var date = V.Action(T("选择总结日期", "Choose summary date"), ShowSummaryDatePicker, dateContent);
        summaryDateButton = date;
        date.MinWidth = 136; left.Children.Add(date);
        var next = V.Action(T("下一周期", "Next period"), () => ShiftSummary(1), V.Icon("next", 14));
        next.Width = 36; next.Margin = new(12, 0, 14, 0); next.IsEnabled = SummaryRange.End <= DateOnly.FromDateTime(DateTime.Today); left.Children.Add(next);
        var today = T(summaryPeriod switch { FootprintPeriod.Day => "今天", FootprintPeriod.Week => "本周", FootprintPeriod.Year => "今年", _ => "本月" },
            summaryPeriod switch { FootprintPeriod.Day => "Today", FootprintPeriod.Week => "This week", FootprintPeriod.Year => "This year", _ => "This month" });
        var current = V.Action(today, () => { summaryAnchor = DateOnly.FromDateTime(DateTime.Today); if (summaryPeriod == FootprintPeriod.Custom) summaryPeriod = FootprintPeriod.Month; BuildSummary(); },
            V.Label(today, color: V.Accent), true);
        current.Visibility = summaryPeriod == FootprintPeriod.Year && SummaryRange.Contains(DateOnly.FromDateTime(DateTime.Today)) ? Visibility.Collapsed : Visibility.Visible;
        left.Children.Add(current); toolbar.Children.Add(left);
        var customContent = new StackPanel { Orientation = Orientation.Horizontal };
        var calendar = V.Icon("calendar", 17); calendar.Margin = new(0, 0, 12, 0); customContent.Children.Add(calendar);
        var customLabel = V.Label(T("自选日期", "Custom dates")); customContent.Children.Add(customLabel);
        var custom = V.Action(T("自选日期", "Custom dates"), ShowSummaryCustomDates, customContent);
        custom.ToolTip = T("自选日期", "Custom dates");
        summaryCustomButton = custom;
        custom.VerticalAlignment = VerticalAlignment.Center; custom.Margin = new(12, 0, 0, 0);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(custom); right.Children.Add(BaseMapPicker()); Grid.SetColumn(right, 1); toolbar.Children.Add(right);
        toolbar.SizeChanged += (_, _) =>
        {
            segments.Width = AppLocalization.CurrentLanguage == "en" ? 232 : toolbar.ActualWidth < 980 ? 192 : 220;
            var small = toolbar.ActualWidth < 980;
            customLabel.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
            calendar.Margin = small ? new(0) : new(0, 0, 12, 0); custom.Width = small ? 36 : double.NaN;
            custom.Padding = small ? new(8) : new(12, 6, 12, 6);
            current.Visibility = toolbar.ActualWidth < 980 || summaryPeriod == FootprintPeriod.Year && SummaryRange.Contains(DateOnly.FromDateTime(DateTime.Today)) ? Visibility.Collapsed : Visibility.Visible;
        };
        return toolbar;
    }
    private string SummaryDateLabel()
    {
        var range = SummaryRange; var en = CultureInfo.GetCultureInfo("en");
        return summaryPeriod switch
        {
            FootprintPeriod.Day => T($"{summaryAnchor:yyyy年M月d日}", summaryAnchor.ToString("MMM d, yyyy", en)),
            FootprintPeriod.Month => T($"{summaryAnchor:yyyy年M月}", summaryAnchor.ToString("MMMM yyyy", en)),
            FootprintPeriod.Year => T($"{summaryAnchor.Year}年", summaryAnchor.Year.ToString(CultureInfo.InvariantCulture)),
            _ => $"{range.Start:yyyy.MM.dd} — {range.End.AddDays(-1):MM.dd}"
        };
    }
    private void ShiftSummary(int direction)
    {
        var length = SummaryRange.End.DayNumber - SummaryRange.Start.DayNumber;
        summaryAnchor = summaryPeriod switch
        {
            FootprintPeriod.Day => summaryAnchor.AddDays(direction),
            FootprintPeriod.Week => summaryAnchor.AddDays(direction * 7),
            FootprintPeriod.Month => summaryAnchor.AddMonths(direction),
            FootprintPeriod.Year => summaryAnchor.AddYears(direction),
            _ => summaryAnchor.AddDays(direction * length)
        };
        if (summaryPeriod == FootprintPeriod.Custom && summaryEnd is { } end)
            summaryEnd = end.AddDays(direction * length);
        BuildSummary();
    }
    private long dateIndexRevision = -1;
    private DateOnly dateIndexToday;
    private Task<FootprintDateIndex?>? dateIndexTask;
    private Task<FootprintDateIndex?> RecordedDates()
    {
        if (cache is null) return Task.FromResult<FootprintDateIndex?>(null);
        var worldId = cache.Package.Map.Id;
        var revision = recorder?.Revision ?? 0; var today = DateOnly.FromDateTime(DateTime.Today);
        if (dateIndexTask is null || dateIndexTask.IsFaulted || dateIndexRevision != revision || dateIndexToday != today)
        {
            dateIndexRevision = revision; dateIndexToday = today;
            dateIndexTask = Task.Run<FootprintDateIndex?>(() =>
            {
                try { return new(store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, worldId: worldId), today, worldId); }
                catch (Exception error) when (error is IOException or InvalidOperationException or System.Text.Json.JsonException) { return null; }
            });
        }
        return dateIndexTask;
    }
    private async void ShowSummaryDatePicker()
    {
        var anchor = summaryDateButton; var selectedPeriod = summaryPeriod;
        var dates = await RecordedDates();
        if (disposed || tab != 1 || resourcesVisible || anchor != summaryDateButton) return;
        var calendar = new MapSummaryCalendar(summaryAnchor, summaryPeriod == FootprintPeriod.Year ? 2 : summaryPeriod == FootprintPeriod.Month ? 1 : 0,
            selected => { summaryAnchor = selected; if (summaryPeriod == FootprintPeriod.Custom && summaryEnd < selected) summaryEnd = selected; CloseFlyout(); BuildSummary(); },
            (candidate, mode) => dates?.HasRecords(candidate, mode, selectedPeriod == FootprintPeriod.Week) ?? true);
        ShowSummaryFlyout(calendar, 320, anchor);
    }
    private async void ShowSummaryCustomDates()
    {
        var anchor = summaryCustomButton; var range = SummaryRange;
        var dates = await RecordedDates();
        if (disposed || tab != 1 || resourcesVisible || anchor != summaryCustomButton) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var picker = new MapDateRangePicker(range.Start, range.End.AddDays(-1) > today ? today : range.End.AddDays(-1), (from, to) =>
        {
            summaryAnchor = from; summaryEnd = to; summaryPeriod = FootprintPeriod.Custom; CloseFlyout(); BuildSummary();
        }, (candidate, mode) => dates?.HasRecords(candidate, mode) ?? true);
        ShowSummaryFlyout(picker, 340, anchor);
    }
    private void ShowSummaryFlyout(UIElement child, double width, FrameworkElement? anchor)
    {
        CloseFlyout();
        width = Math.Min(width, Math.Max(1, root.ActualWidth - 16));
        var frame = V.Card(child); frame.Width = width; frame.Padding = new(16); frame.HorizontalAlignment = HorizontalAlignment.Left; frame.VerticalAlignment = VerticalAlignment.Top;
        frame.MaxHeight = Math.Max(1, root.ActualHeight - 16);
        frame.Measure(new(width, frame.MaxHeight));
        var top = anchor?.TranslatePoint(new(0, 0), root) ?? new Point(root.ActualWidth - width - 8, 102);
        var below = top.Y + (anchor?.ActualHeight ?? 0) + 8;
        var y = below + frame.DesiredSize.Height <= root.ActualHeight - 8 ? below : top.Y - frame.DesiredSize.Height - 8;
        frame.Margin = new(Math.Clamp(top.X, 8, Math.Max(8, root.ActualWidth - width - 8)), Math.Clamp(y, 8, Math.Max(8, root.ActualHeight - frame.DesiredSize.Height - 8)), 0, 0);
        flyoutHost.Children.Add(frame); flyoutHost.Visibility = Visibility.Visible;
    }

    private async Task LoadSummaryAsync(bool autoPlay = false)
    {
        if (tab != 1 || cache is null || resourcesVisible || disposed) return;
        summaryCancellation?.Cancel(); summaryCancellation?.Dispose(); summaryCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = summaryCancellation.Token; var range = SummaryRange; var metadata = cache.Package.Map;
        var revision = recorder?.Revision ?? 0; var today = DateOnly.FromDateTime(DateTime.Today);
        summaryLoading = true;
        if (summaryReport?.Range != range) { summaryReport = null; summaryContent.Content = SummaryMessage(T("正在生成总结…", "Loading summary…")); }
        try
        {
            var report = await Task.Run(() => FootprintReport.Create(
                store.ListFootprints(range.QueryFrom, range.QueryTo, worldId: metadata.Id), range, today, metadata.Id), token);
            token.ThrowIfCancellationRequested(); summaryReport = report; summaryRevision = revision; summaryToday = today;
            RenderSummary(report);
            if (report.Records.Count > 0)
            {
                var stride = Math.Max(1, (int)Math.Ceiling(report.Records.Sum(s => (long)s.PointCount) / 150_000d));
                if (summaryTrailRange != range || summaryTrailStride != stride)
                { summaryTrails = new(); summaryTrailRange = range; summaryTrailStride = stride; }
                var trails = summaryTrails;
                var scene = await Task.Run(() => ReadSummaryScene(report, metadata, stride, trails, token), token);
                token.ThrowIfCancellationRequested(); summaryScene = scene;
                UpdateSpatialInsights(scene);
                summaryPlayback.SetTimeline(scene.Timeline);
                FitSummaryMap(); summaryMap.InvalidateVisual();
                if (summaryMapStatus is not null) { summaryMapStatus.Text = scene.Missing == 0 ? "" : T("部分轨迹无法读取", "Some trails are unavailable"); summaryMapStatus.Visibility = scene.Missing == 0 ? Visibility.Collapsed : Visibility.Visible; }
                if (autoPlay && preferences.AutoPlaySummary)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!token.IsCancellationRequested && IsVisible && tab == 1 && !resourcesVisible)
                        { FitSummaryMap(); summaryPlayback.PlayFromStart(); }
                    }, DispatcherPriority.Loaded);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.Text.Json.JsonException)
        { if (!token.IsCancellationRequested) summaryContent.Content = SummaryMessage(T("总结读取失败", "Could not load summary"), () => _ = LoadSummaryAsync()); }
        finally { if (!token.IsCancellationRequested) summaryLoading = false; }
    }
    private static UIElement SummaryMessage(string text, Action? retry = null)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = V.Icon("calendar", 36); icon.Opacity = .55; icon.Margin = new(0, 0, 0, 16); panel.Children.Add(icon); panel.Children.Add(V.Label(text, 16, color: V.Muted));
        if (retry is not null) { var button = V.Action(T("重试", "Retry"), retry); button.Margin = new(0, 16, 0, 0); panel.Children.Add(button); }
        return panel;
    }
    private void RenderSummary(FootprintReport report)
    {
        summaryReport = report;
        summaryPlayback.SetTimeline(null); summaryScene = null; summaryMap.Footprints = null; summarySelectedBucket = null;
        if (report.Records.Count == 0) { summaryContent.Content = SummaryMessage(T("这段时间暂无足迹", "No footprints in this period")); return; }
        if (summaryMap.Parent is Panel old) old.Children.Remove(summaryMap);
        if (summaryPlayback.Parent is Panel oldTrails) oldTrails.Children.Remove(summaryPlayback);
        var annual = report.Range.Period == FootprintPeriod.Year;
        var day = report.Range.Period == FootprintPeriod.Day;
        var layout = new Grid { Margin = new(0, annual ? 16 : 0, 0, 4) };
        if (annual)
        {
            layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star), MinHeight = 460 });
            layout.RowDefinitions.Add(new() { Height = new(16) });
            layout.RowDefinitions.Add(new() { Height = new(114) });
            layout.Children.Add(AnnualHero(report));
            var highlights = AnnualHighlights(report); Grid.SetRow(highlights, 2); layout.Children.Add(highlights);
        }
        else
        {
            layout.RowDefinitions.Add(new() { Height = new(96) });
            layout.RowDefinitions.Add(new() { Height = new(14) });
            layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star), MinHeight = day ? 260 : 286 });
            layout.RowDefinitions.Add(new() { Height = new(16) });
            layout.RowDefinitions.Add(new() { Height = new(day ? 160 : 234) });
            layout.Children.Add(MetricStrip(report));
            var center = new Grid(); center.ColumnDefinitions.Add(new() { Width = new(1.57, GridUnitType.Star) });
            var cars = report.Vehicles.Count > 1;
            if (cars) { center.ColumnDefinitions.Add(new() { Width = new(16) }); center.ColumnDefinitions.Add(new()); }
            center.Children.Add(MapCard(report));
            if (cars) { var ranking = VehicleCard(report); Grid.SetColumn(ranking, 2); center.Children.Add(ranking); }
            Grid.SetRow(center, 2); layout.Children.Add(center);
            var chart = ChartCard(report); Grid.SetRow(chart, 4); layout.Children.Add(chart);
        }
        var content = new StackPanel(); content.Children.Add(layout); content.Children.Add(SummaryInsights(report));
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content };
        scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.VerticalChange) > .1) CloseFlyout(); };
        scroll.SizeChanged += (_, _) =>
        {
            var compact = scroll.ActualHeight < 640;
            if (annual)
            {
                layout.RowDefinitions[0].MinHeight = compact ? 408 : 460;
                layout.RowDefinitions[1].Height = new(compact ? 12 : 16);
                layout.RowDefinitions[2].Height = new(compact ? 100 : 114);
            }
            else
            {
                layout.RowDefinitions[2].MinHeight = compact ? 210 : day ? 260 : 286;
                layout.RowDefinitions[4].Height = new(day ? compact ? 134 : 160 : compact ? 178 : 228);
            }
            layout.Height = Math.Max(annual ? compact ? 520 : 590 : day ? 470 : compact ? 514 : 640, scroll.ActualHeight - layout.Margin.Top - layout.Margin.Bottom);
        };
        summaryContent.Content = scroll;
        summaryMap.Attach(cache);
        _ = Dispatcher.InvokeAsync(FitSummaryMap, DispatcherPriority.Loaded);
    }
    private static Grid Metric(string icon, string label, TextBlock value, double iconWidth = 30)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new(icon == "car" ? 76 : 60) }); grid.ColumnDefinitions.Add(new());
        var drawing = V.Icon(icon, iconWidth); drawing.HorizontalAlignment = HorizontalAlignment.Left; drawing.Margin = new(0, 0, 12, 0); grid.Children.Add(drawing);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; stack.Children.Add(V.Label(label, 14, color: V.Muted)); value.Margin = new(0, 2, 0, 0); stack.Children.Add(value);
        Grid.SetColumn(stack, 1); grid.Children.Add(stack); return grid;
    }
    private UIElement MetricStrip(FootprintReport report)
    {
        var strip = new Grid();
        for (var i = 0; i < 3; i++) strip.ColumnDefinitions.Add(new());
        var mileage = Metric("distance", T("行驶里程", "Distance"), V.Number(V.Kilometers(report.DistanceMeters), "km"));
        var duration = Metric("time", T("驾驶时长", "Driving time"), V.Duration(report.MovingSeconds));
        duration.ToolTip = T("车辆行驶时的累计时间", "Time spent moving");
        UIElement third = report.Range.Period == FootprintPeriod.Day
            ? Metric("car", T("驾驶车辆", "Vehicles driven"), report.Vehicles.Count == 1 ? V.Label(V.Vehicle(report.Vehicles[0].Ordinal), 22, true) : V.Number(report.Vehicles.Count.ToString(CultureInfo.InvariantCulture), T("辆", "cars")), 50)
            : Metric("calendar", T("驾驶天数", "Driving days"), V.Number(report.ActiveDays.ToString(CultureInfo.InvariantCulture), T("天", "days")));
        var items = new[] { mileage, duration, third };
        for (var i = 0; i < items.Length; i++)
        {
            var frame = new Border { Child = items[i], Padding = new(i == 0 ? 16 : 40, 0, 12, 0), Margin = new(0, 8, 0, 8) };
            Grid.SetColumn(frame, i); strip.Children.Add(frame);
            if (i > 0)
            {
                var separator = new Border { BorderBrush = V.Line, BorderThickness = new(1, 0, 0, 0), Margin = new(0, 20, 0, 20), IsHitTestVisible = false };
                Grid.SetColumn(separator, i); strip.Children.Add(separator);
            }
        }
        return new Border { Child = strip, BorderBrush = V.Line, BorderThickness = new(0, 0, 0, 1) };
    }
    private UIElement VehicleCard(FootprintReport report)
    {
        var grid = new Grid(); grid.RowDefinitions.Add(new() { Height = new(40) }); grid.RowDefinitions.Add(new());
        var header = new DockPanel { Margin = new(16, 0, 16, 0) };
        var countLabel = V.Label(T($"{report.Vehicles.Count} 辆", $"{report.Vehicles.Count} cars"), 13, color: V.Muted);
        DockPanel.SetDock(countLabel, Dock.Right); header.Children.Add(countLabel); header.Children.Add(V.Label(T("常用车辆", "Most driven"), 18, true)); grid.Children.Add(header);
        var rows = new UniformGrid { Rows = report.Vehicles.Count > 3 ? 4 : report.Vehicles.Count, Margin = new(14, 0, 14, 14) };
        var list = report.Vehicles.Take(3).Select(v => (Name: V.Vehicle(v.Ordinal), Distance: v.DistanceMeters, Ordinal: (int?)v.Ordinal)).ToList();
        if (report.Vehicles.Count > 3) list.Add((T($"其他 {report.Vehicles.Count - 3} 辆", $"Other {report.Vehicles.Count - 3} cars"), report.Vehicles.Skip(3).Sum(v => v.DistanceMeters), null));
        foreach (var item in list)
        {
            var row = new Grid { Margin = new(4, 6, 0, 6) }; row.ColumnDefinitions.Add(new() { Width = new(72) }); row.ColumnDefinitions.Add(new());
            var icon = V.Icon("car", 48); icon.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(icon);
            var content = new Grid { VerticalAlignment = VerticalAlignment.Center }; content.RowDefinitions.Add(new() { Height = new(28) }); content.RowDefinitions.Add(new() { Height = new(6) });
            var line = new DockPanel(); var distance = V.Label($"{V.Kilometers(item.Distance)} km", 13); DockPanel.SetDock(distance, Dock.Right); line.Children.Add(distance);
            var name = V.Label(item.Name, 13); name.Margin = new(0, 0, 8, 0); name.ToolTip = item.Name; line.Children.Add(name); content.Children.Add(line);
            var bar = new Grid { Background = V.Line }; var fill = new Border { Background = V.Bar, CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left };
            bar.Children.Add(fill); bar.SizeChanged += (_, _) => fill.Width = Math.Max(0, bar.ActualWidth * item.Distance / Math.Max(1, report.DistanceMeters));
            Grid.SetRow(bar, 1); content.Children.Add(bar); Grid.SetColumn(content, 1); row.Children.Add(content);
            var button = V.Action(item.Name, () => { }, row, true);
            button.Click += (_, _) => { if (item.Ordinal is { } ordinal) OpenSummaryFootprints(report.Range, ordinal); else ShowOtherSummaryVehicles(report, button); };
            button.Height = double.NaN; button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            rows.Children.Add(new Border { Child = button, BorderBrush = V.Line, BorderThickness = new(0, rows.Children.Count == 0 ? 0 : 1, 0, 0) });
        }
        Grid.SetRow(rows, 1); grid.Children.Add(rows); return V.Card(grid);
    }
    private void ShowOtherSummaryVehicles(FootprintReport report, FrameworkElement anchor)
    {
        var panel = new StackPanel();
        foreach (var car in report.Vehicles.Skip(3))
        {
            var line = new DockPanel(); var distance = V.Label($"{V.Kilometers(car.DistanceMeters)} km", 13, color: V.Muted); DockPanel.SetDock(distance, Dock.Right); line.Children.Add(distance);
            var name = V.Label(V.Vehicle(car.Ordinal), 13); name.Margin = new(0, 0, 16, 0); line.Children.Add(name);
            var button = V.Action(V.Vehicle(car.Ordinal), () => OpenSummaryFootprints(report.Range, car.Ordinal), line, true);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Margin = new(0, 2, 0, 2); panel.Children.Add(button);
        }
        ShowSummaryFlyout(new ScrollViewer { Content = panel, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 380, anchor);
    }
    private UIElement ChartCard(FootprintReport report)
    {
        var grid = new Grid(); grid.RowDefinitions.Add(new() { Height = new(42) }); grid.RowDefinitions.Add(new());
        var title = report.Range.Period == FootprintPeriod.Day ? T("驾驶时段", "Driving sessions") : report.Range.MonthlyBuckets ? T("每月里程", "Monthly distance") : T("每日里程", "Daily distance");
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(16, 0, 16, 0) }; header.Children.Add(V.Label(title, 18, true));
        if (report.Range.Period == FootprintPeriod.Year) { var total = V.Label(T($"总计 {V.Kilometers(report.DistanceMeters)} km", $"Total {V.Kilometers(report.DistanceMeters)} km"), 13, color: V.Muted); total.Margin = new(20, 0, 0, 0); header.Children.Add(total); }
        grid.Children.Add(header); summaryChart = new(report); Grid.SetRow(summaryChart, 1); grid.Children.Add(summaryChart);
        summaryChart.BucketHovered += index =>
        {
            if (summaryPlayback.HasPlayback) return;
            summaryPlayback.SelectBucket(index);
        };
        summaryChart.BucketActivated += index =>
        {
            var bucket = report.Buckets[index];
            if (report.Range.MonthlyBuckets) { summaryPeriod = FootprintPeriod.Month; summaryAnchor = bucket.Start; BuildSummary(); }
            else { summaryPeriod = FootprintPeriod.Day; summaryAnchor = bucket.Start; BuildSummary(); }
        };
        return V.Card(grid);
    }
    private UIElement AnnualHighlights(FootprintReport report)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new());
        var car = report.Vehicles[0]; var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(V.Label(report.Vehicles.Count > 1 ? T("最常驾驶", "Most driven") : T("驾驶车辆", "Vehicle driven"), 15, color: V.Muted));
        text.Children.Add(V.Label(V.Vehicle(car.Ordinal), 22, true));
        var detail = $"{V.Kilometers(car.DistanceMeters)} km" + (report.Vehicles.Count > 1 && report.DistanceMeters > 0 ? $" · {car.DistanceMeters / report.DistanceMeters:0%}" : "");
        var small = V.Label(detail, 16, color: V.Muted); small.Margin = new(0, 5, 0, 0); text.Children.Add(small);
        var row = new Grid { Margin = new(26, 12, 20, 12) }; row.ColumnDefinitions.Add(new() { Width = new(164) }); row.ColumnDefinitions.Add(new());
        var icon = V.Icon("car", 120); icon.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(icon); Grid.SetColumn(text, 1); row.Children.Add(text);
        var carAction = V.Action(V.Vehicle(car.Ordinal), () => OpenSummaryFootprints(report.Range, car.Ordinal), row, true); carAction.Height = double.NaN; carAction.Padding = new(0); carAction.HorizontalContentAlignment = HorizontalAlignment.Stretch; grid.Children.Add(carAction);
        if (report.Buckets.Count(b => b.HasRecords) > 1)
        {
            grid.ColumnDefinitions.Add(new());
            var best = report.Buckets.Where(b => b.HasRecords).MaxBy(b => b.DistanceMeters)!;
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(V.Label(T("里程最多的月份", "Highest-mileage month"), 15, color: V.Muted));
            content.Children.Add(V.Label(T($"{best.Start.Month}月", best.Start.ToString("MMMM", CultureInfo.GetCultureInfo("en"))), 30, true));
            content.Children.Add(V.Label($"{V.Kilometers(best.DistanceMeters)} km", 16, color: V.Muted));
            var bestRow = new Grid { Margin = new(70, 0, 16, 0) }; bestRow.ColumnDefinitions.Add(new() { Width = new(100) }); bestRow.ColumnDefinitions.Add(new());
            var calendar = V.Icon("calendar", 48); calendar.HorizontalAlignment = HorizontalAlignment.Left; bestRow.Children.Add(calendar); Grid.SetColumn(content, 1); bestRow.Children.Add(content);
            var action = V.Action(T("查看月份", "Open month"), () => { summaryPeriod = FootprintPeriod.Month; summaryAnchor = best.Start; BuildSummary(); }, bestRow, true);
            action.Height = double.NaN; action.Padding = new(0); action.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var border = new Border { Child = action, BorderBrush = V.Line, BorderThickness = new(1, 0, 0, 0), Margin = new(0, 16, 0, 16) };
            grid.SizeChanged += (_, _) => border.Margin = new(0, grid.ActualHeight < 108 ? 8 : 16, 0, grid.ActualHeight < 108 ? 8 : 16);
            Grid.SetColumn(border, 1); grid.Children.Add(border);
        }
        return V.Card(grid);
    }
    private void OpenSummaryFootprints(FootprintRange range, int? ordinal = null)
    {
        customFrom = range.Start.ToDateTime(TimeOnly.MinValue); customTo = range.End.AddDays(-1).ToDateTime(TimeOnly.MinValue); period = 3; vehicle = ordinal;
        SelectTab(0);
    }
    private void FitSummaryMap()
    {
        if (summaryMap.ActualWidth <= 0 || summaryMap.ActualHeight <= 0 || summaryMap.DisplayBoundary is not { } boundary) return;
        var first = summaryScene?.Timeline.Strokes.Where(s => summarySelectedBucket is null || s.Bucket == summarySelectedBucket).SelectMany(s => s.Vertices).Select(v => (MapPoint?)v.Point)
            .FirstOrDefault(p => p is { } point && boundary.Contains(point)) ??
            new MapPoint(boundary.Bounds.X + boundary.Bounds.Width / 2, boundary.Bounds.Y + boundary.Bounds.Height / 2);
        summaryPlayback.SetCamera(new(boundary, summaryMap.ActualWidth, summaryMap.ActualHeight, first, summaryScene?.Bounds,
            summaryReport?.Range.Period is FootprintPeriod.Month or FootprintPeriod.Year));
        summaryPlayback.InvalidateVisual();
    }
    private sealed record SummaryScene(MapTrailTimeline Timeline, MapRect? Bounds, int Missing, FootprintElevation? Elevation, IReadOnlySet<string> Regions);
    private readonly record struct SummarySample(MapPoint Pixel, uint Milliseconds, float Speed);
    private sealed record SummaryTrail(FootprintSummary Summary, SummarySample[] Samples, FootprintElevation? Elevation, IReadOnlyDictionary<string, double> Visits);
    private SummaryScene ReadSummaryScene(FootprintReport report, MapMetadata metadata, int stride, ConcurrentDictionary<Guid, SummaryTrail> cachedTrails, CancellationToken token)
    {
        var groups = new Dictionary<int, List<IReadOnlyList<MapPoint>>>();
        var elevations = new List<FootprintElevation>(); var visits = new Dictionary<string, double>();
        var regionLayer = RegionsFor(metadata);
        var missing = 0; double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var record in report.Records)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!cachedTrails.TryGetValue(record.Id, out var cached) || cached.Summary != record)
                {
                    var chunk = FootprintFile.Read(FootprintFile.ResolvePath(directories.FootprintsPath, record.RelativePath));
                    if (chunk.Summary.Id != record.Id || chunk.Summary.MapId != metadata.Id ||
                        chunk.Summary.CoordinateRevision != TrackWorld.CoordinateRevision(metadata.Id)) { missing++; continue; }
                    var samples = chunk.Points.Where((_, i) => i % stride == 0 || i == chunk.Points.Count - 1)
                        .Select(p => new SummarySample(metadata.WorldToPixel.Transform(p.Position.X, p.Position.Z), p.ElapsedMilliseconds, p.Speed)).ToArray();
                    token.ThrowIfCancellationRequested();
                    cachedTrails[record.Id] = cached = new(record, samples, FootprintElevation.Measure(chunk.Points), MapFootprintVisits.Measure(metadata, regionLayer, chunk.Points));
                }
                if (cached.Elevation is { } elevation) elevations.Add(elevation);
                foreach (var visit in cached.Visits) visits[visit.Key] = visits.GetValueOrDefault(visit.Key) + visit.Value;
                var date = FootprintReport.LocalDate(record);
                var bucket = Enumerable.Range(0, report.Buckets.Count).First(i => date >= report.Buckets[i].Start && date < report.Buckets[i].End);
                if (!groups.TryGetValue(bucket, out var trails)) groups[bucket] = trails = [];
                var trail = new List<MapPoint>();
                for (var i = 0; i < cached.Samples.Length; i++)
                {
                    var point = cached.Samples[i]; var pixel = point.Pixel;
                    trail.Add(pixel);
                    if (!metadata.Contains(pixel)) continue;
                    minX = Math.Min(minX, pixel.X); minY = Math.Min(minY, pixel.Y); maxX = Math.Max(maxX, pixel.X); maxY = Math.Max(maxY, pixel.Y);
                }
                trails.Add(trail);
            }
            catch (Exception error) when (error is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { missing++; }
        }
        token.ThrowIfCancellationRequested();
        var timeline = new MapTrailTimeline(groups.SelectMany(g => g.Value.Select(points => new MapTimedTrail(g.Key, points))));
        return new(timeline, minX <= maxX ? new(minX, minY, maxX - minX, maxY - minY) : null, missing,
            elevations.Count == 0 ? null : new(elevations.Sum(e => e.ClimbMeters), elevations.Min(e => e.Minimum), elevations.Max(e => e.Maximum)),
            visits.Where(v => v.Value >= 10).Select(v => v.Key).ToHashSet());
    }
}
