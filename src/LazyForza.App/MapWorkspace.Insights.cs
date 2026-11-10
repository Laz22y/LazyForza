using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LazyForza.Analysis;
using LazyForza.Domain;
using V = LazyForza.App.MapSummaryVisuals;

namespace LazyForza.App;

internal sealed partial class MapWorkspace
{
    private ContentControl? summarySpatialInsights;
    private UIElement SummaryInsights(FootprintReport report)
    {
        var insights = FootprintInsights.Create(report);
        var annual = report.Range.Period == FootprintPeriod.Year;
        var day = report.Range.Period == FootprintPeriod.Day;
        var week = report.Range.Period == FootprintPeriod.Week;
        var panel = new StackPanel { Margin = new(0, 20, 0, 0) };
        var title = annual ? T("年度记录", "Year in detail") : day ? T("驾驶细节", "Driving details") : week ? T("一周节奏", "Your week") : report.Range.Period == FootprintPeriod.Custom ? T("驾驶记录", "Period in detail") : T("月度记录", "Month in detail");
        panel.Children.Add(InsightHeading(title));
        var facts = new List<UIElement>();
        if (!day && insights.LongestStreak is { Days: > 1 } streak)
            facts.Add(InsightFact("streak", T("最长连续驾驶", "Longest streak"), V.Number($"{streak.Days}", T("天", "days"), 26), $"{streak.Start:MM.dd} — {streak.End:MM.dd}"));
        if (!day && insights.Days.Count > 1 && insights.Days.MaxBy(d => d.DistanceMeters) is { DistanceMeters: > 0 } best)
            facts.Add(InsightFact("distance", T("单日最远", "Farthest day"), V.Number(V.Kilometers(best.DistanceMeters), "km", 26), DateLabel(best.Date), () => OpenSummaryDay(best.Date)));
        if (insights.Sessions.MaxBy(s => s.MovingSeconds) is { MovingSeconds: >= 60 } longest && (day || insights.Sessions.Count > 1))
            facts.Add(InsightFact("time", T("最长一次驾驶", "Longest drive"), V.Duration(longest.MovingSeconds, 26),
                $"{V.Kilometers(longest.DistanceMeters)} km · {LocalSessionLabel(longest, !day)}", () => OpenSummaryFootprints(report.Range, longest.CarOrdinal)));
        if (insights.FastestRecord is { } fastest)
            facts.Add(InsightFact("speed", T("最高时速", "Top speed"), V.Number((fastest.MaximumSpeed * 3.6).ToString("0", CultureInfo.InvariantCulture), "km/h", 26), V.Vehicle(fastest.CarOrdinal), () => OpenSummaryFootprints(report.Range, fastest.CarOrdinal)));
        if (day && report.MovingSeconds > 0 && report.DistanceMeters > 0)
            facts.Add(InsightFact("distance", T("行驶均速", "Average moving speed"), V.Number((report.DistanceMeters / report.MovingSeconds * 3.6).ToString("0", CultureInfo.InvariantCulture), "km/h", 26), ""));
        if (annual && insights.Days.Count > 1)
            facts.Add(InsightFact("calendar", T("驾驶日均里程", "Distance per driving day"), V.Number(V.Kilometers(report.DistanceMeters / report.ActiveDays), "km", 26), T($"{report.ActiveDays} 个驾驶日", $"{report.ActiveDays} driving days")));
        if (annual && insights.Days.Count > 1 && insights.Days.MaxBy(d => d.Vehicles) is { Vehicles: > 1 } variety)
            facts.Add(InsightFact("car", T("单日驾驶车辆最多", "Most cars in a day"), V.Number($"{variety.Vehicles}", T("辆", "cars"), 26), DateLabel(variety.Date), () => OpenSummaryDay(variety.Date)));
        if (facts.Count > 0) panel.Children.Add(InsightTiles(facts));
        if (annual && insights.Days.Count > 1) panel.Children.Add(DrivingCalendar(report, insights));
        if (!day && insights.Days.Count > 1) panel.Children.Add(DrivingRhythm(insights, week));
        if (annual && report.Vehicles.Count > 1) panel.Children.Add(MonthlyVehicles(report));
        if (insights.Classes.Count > 1 || insights.Drivetrains.Count > 1)
            panel.Children.Add(VehiclePreferences(insights));
        summarySpatialInsights = new ContentControl(); panel.Children.Add(summarySpatialInsights);
        return panel;
    }
    private static TextBlock InsightHeading(string text)
    { var heading = V.Label(text, 18, true); heading.Margin = new(2, 0, 0, 12); return heading; }
    private static UIElement InsightTiles(IReadOnlyList<UIElement> items)
    {
        var grid = new UniformGrid { Columns = items.Count == 4 ? 2 : Math.Min(3, items.Count), Margin = new(-6, 0, -6, 8) };
        foreach (var item in items) { var frame = V.Card(item); frame.Margin = new(6, 0, 6, 12); grid.Children.Add(frame); }
        return grid;
    }
    private static UIElement InsightFact(string icon, string label, UIElement value, string detail, Action? action = null)
    {
        var row = new Grid { Margin = new(20, 16, 16, 16) }; row.ColumnDefinitions.Add(new() { Width = new(48) }); row.ColumnDefinitions.Add(new());
        var drawing = V.Icon(icon, 28); drawing.HorizontalAlignment = HorizontalAlignment.Left; drawing.Opacity = .85; row.Children.Add(drawing);
        var text = new StackPanel(); var heading = V.Label(label, 13, color: V.Muted); heading.ToolTip = label; text.Children.Add(heading); text.Children.Add(value);
        if (detail.Length > 0) { var caption = V.Label(detail, 12, color: V.Muted); caption.Margin = new(0, 4, 0, 0); caption.ToolTip = detail; text.Children.Add(caption); }
        Grid.SetColumn(text, 1); row.Children.Add(text);
        if (action is null) return row;
        var button = V.Action(label, action, row, true); button.Height = double.NaN; button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }
    private static string DateLabel(DateOnly date) => T($"{date:M月d日}", date.ToString("MMM d", CultureInfo.GetCultureInfo("en")));
    private static string LocalSessionLabel(FootprintSession session, bool date)
    {
        var start = session.Start.ToOffset(TimeSpan.FromMinutes(session.UtcOffsetMinutes)); var end = session.End.ToOffset(start.Offset);
        return $"{(date ? start.ToString("MM.dd ", CultureInfo.InvariantCulture) : "")}{start:HH:mm}–{end:HH:mm}";
    }
    private void OpenSummaryDay(DateOnly date) { summaryAnchor = date; summaryPeriod = FootprintPeriod.Day; summaryEnd = null; CloseFlyout(); BuildSummary(); }

    private UIElement DrivingCalendar(FootprintReport report, FootprintInsights insights)
    {
        var content = new StackPanel { Margin = new(20, 16, 20, 18) }; content.Children.Add(InsightHeading(T("驾驶日历", "Driving calendar")));
        var calendar = new Grid(); var first = report.Range.Start; var last = report.Range.End; var offset = ((int)first.DayOfWeek + 6) % 7;
        var columns = (last.DayNumber - first.DayNumber + offset + 6) / 7;
        calendar.ColumnDefinitions.Add(new() { Width = new(28) });
        for (var i = 0; i < columns; i++) calendar.ColumnDefinitions.Add(new());
        calendar.RowDefinitions.Add(new() { Height = new(24) });
        for (var i = 0; i < 7; i++) calendar.RowDefinitions.Add(new() { Height = new(19) });
        foreach (var (row, name) in new[] { (1, T("一", "M")), (3, T("三", "W")), (5, T("五", "F")), (7, T("日", "S")) })
        { var label = V.Label(name, 11, color: V.Muted); Grid.SetRow(label, row); calendar.Children.Add(label); }
        var days = insights.Days.ToDictionary(d => d.Date); var max = insights.Days.Max(d => d.DistanceMeters);
        for (var date = first; date < last; date = date.AddDays(1))
        {
            var cell = date; var index = date.DayNumber - first.DayNumber + offset; var col = index / 7 + 1; var row = index % 7 + 1;
            if (date.Day == 1)
            {
                var label = V.Label(T($"{date.Month}月", date.ToString("MMM", CultureInfo.GetCultureInfo("en"))), 11, color: V.Muted);
                Grid.SetColumn(label, col); Grid.SetColumnSpan(label, Math.Min(4, columns - col + 1)); calendar.Children.Add(label);
            }
            days.TryGetValue(date, out var entry);
            var fill = entry is null ? new SolidColorBrush(Color.FromRgb(32, 42, 51)) : V.Tint((80 + 175 * Math.Sqrt(entry.DistanceMeters / Math.Max(1, max))) / 255);
            var tile = new Border { Background = fill, CornerRadius = new(2), Margin = new(2), Opacity = date > report.Through ? .3 : 1 };
            var button = V.Action($"{date:yyyy-MM-dd}", () => OpenSummaryDay(cell), tile, true);
            button.Height = double.NaN; button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.VerticalContentAlignment = VerticalAlignment.Stretch;
            button.IsEnabled = entry is not null;
            button.ToolTip = entry is null ? $"{date:yyyy.MM.dd} · {T("无足迹", "No footprints")}" : $"{date:yyyy.MM.dd} · {V.Kilometers(entry.DistanceMeters)} km · {entry.MovingSeconds / 60:0} {T("分钟", "min")} · {entry.Vehicles} {T("辆", "cars")}";
            ToolTipService.SetShowOnDisabled(button, true); Grid.SetColumn(button, col); Grid.SetRow(button, row); calendar.Children.Add(button);
        }
        content.Children.Add(calendar);
        var legend = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 8, 0, 0) };
        legend.Children.Add(V.Label(T("里程  少", "Distance  Less"), 11, color: V.Muted));
        foreach (var alpha in new byte[] { 60, 115, 180, 255 }) legend.Children.Add(new Border { Width = 12, Height = 12, Margin = new(5, 0, 0, 0), CornerRadius = new(2), Background = V.Tint(alpha / 255d) });
        var more = V.Label(T("多", "More"), 11, color: V.Muted); more.Margin = new(5, 0, 0, 0); legend.Children.Add(more); content.Children.Add(legend);
        var card = V.Card(content); card.Margin = new(0, 0, 0, 16); return card;
    }

    private UIElement DrivingRhythm(FootprintInsights insights, bool week)
    {
        var grid = new Grid { Margin = new(20, 16, 20, 18) }; grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new() { Width = new(32) }); grid.ColumnDefinitions.Add(new());
        var left = new StackPanel(); left.Children.Add(InsightHeading(T(week ? "工作日与周末" : "每周习惯", week ? "Weekdays & weekend" : "Weekly rhythm")));
        var groups = week ? insights.Days.GroupBy(d => d.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 1 : 0)
            .Select(g => (Name: g.Key == 0 ? T("工作日", "Weekdays") : T("周末", "Weekend"), Value: g.Sum(d => d.DistanceMeters))).ToArray()
            : Enumerable.Range(0, 7).Select(i => (Name: T(new[] { "周一", "周二", "周三", "周四", "周五", "周六", "周日" }[i], new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }[i]), Value: insights.Days.Where(d => ((int)d.Date.DayOfWeek + 6) % 7 == i).Sum(d => d.DistanceMeters))).ToArray();
        left.Children.Add(InsightBars(groups.Where(g => g.Value > 0).Select(g => (g.Name, g.Value, $"{V.Kilometers(g.Value)} km")).ToArray())); grid.Children.Add(left);
        var right = new StackPanel(); right.Children.Add(InsightHeading(T("常用时段", "Time of day")));
        var slots = Enumerable.Range(0, 6).Select(i => (Name: $"{i * 4:00}:00–{(i + 1) * 4:00}:00", Value: insights.HourlySeconds.Skip(i * 4).Take(4).Sum())).Where(g => g.Value >= 1).ToArray();
        right.Children.Add(InsightBars(slots.Select(g => (g.Name, g.Value, ShortDuration(g.Value))).ToArray())); Grid.SetColumn(right, 2); grid.Children.Add(right);
        var card = V.Card(grid); card.Margin = new(0, 0, 0, 16); return card;
    }
    private static string ShortDuration(double seconds) => seconds >= 3600 ? T($"{seconds / 3600:0.#} 小时", $"{seconds / 3600:0.#} h") : T($"{seconds / 60:0} 分钟", $"{seconds / 60:0} min");
    private static UIElement InsightBars(IReadOnlyList<(string Name, double Value, string Detail)> rows)
    {
        var panel = new StackPanel(); var max = rows.Select(r => r.Value).DefaultIfEmpty(1).Max();
        foreach (var row in rows)
        {
            var line = new Grid { Margin = new(0, 3, 0, 9) }; line.ColumnDefinitions.Add(new() { Width = new(112) }); line.ColumnDefinitions.Add(new()); line.ColumnDefinitions.Add(new() { Width = new(100) });
            line.Children.Add(V.Label(row.Name, 12));
            var bar = new Border { Height = 5, Background = V.Line, CornerRadius = new(2), VerticalAlignment = VerticalAlignment.Center };
            var fill = new Border { Background = V.Bar, CornerRadius = new(2), HorizontalAlignment = HorizontalAlignment.Left };
            bar.Child = fill; bar.SizeChanged += (_, _) => fill.Width = Math.Max(0, bar.ActualWidth * row.Value / Math.Max(1, max)); Grid.SetColumn(bar, 1); line.Children.Add(bar);
            var detail = V.Label(row.Detail, 12, color: V.Muted); detail.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(detail, 2); line.Children.Add(detail); panel.Children.Add(line);
        }
        return panel;
    }
    private UIElement VehiclePreferences(FootprintInsights insights)
    {
        var grid = new Grid { Margin = new(20, 16, 20, 18) }; grid.ColumnDefinitions.Add(new());
        var panels = new List<UIElement>();
        if (insights.Classes.Count > 1)
        {
            var classes = new StackPanel(); classes.Children.Add(InsightHeading(T("性能等级偏好", "Performance classes")));
            classes.Children.Add(InsightBars(insights.Classes.Select(c => (PerformanceClassCatalog.Name(c.Key), c.DistanceMeters, $"{V.Kilometers(c.DistanceMeters)} km")).ToArray())); panels.Add(classes);
        }
        if (insights.Drivetrains.Count > 1)
        {
            var drives = new StackPanel(); drives.Children.Add(InsightHeading(T("驱动方式", "Drivetrains")));
            drives.Children.Add(InsightBars(insights.Drivetrains.Select(d => (d.Key switch { 0 => T("前驱", "FWD"), 1 => T("后驱", "RWD"), _ => T("四驱", "AWD") }, d.DistanceMeters, $"{V.Kilometers(d.DistanceMeters)} km")).ToArray())); panels.Add(drives);
        }
        for (var i = 0; i < panels.Count; i++)
        { if (i > 0) { grid.ColumnDefinitions.Add(new() { Width = new(32) }); grid.ColumnDefinitions.Add(new()); } Grid.SetColumn(panels[i], i * 2); grid.Children.Add(panels[i]); }
        var card = V.Card(grid); card.Margin = new(0, 0, 0, 16); return card;
    }
    private UIElement MonthlyVehicles(FootprintReport report)
    {
        var panel = new StackPanel { Margin = new(20, 16, 20, 18) }; panel.Children.Add(InsightHeading(T("每月常用车辆", "Most driven each month")));
        var rows = new UniformGrid { Columns = 2 };
        foreach (var month in report.Records.GroupBy(r => FootprintReport.LocalDate(r).Month).OrderBy(g => g.Key))
        {
            var leader = month.GroupBy(r => r.CarOrdinal).OrderByDescending(g => g.Sum(r => r.DistanceMeters)).First();
            var date = new DateOnly(report.Range.Start.Year, month.Key, 1);
            var row = new Grid { Margin = new(0, 7, 24, 7) }; row.ColumnDefinitions.Add(new() { Width = new(50) }); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = new(85) });
            row.Children.Add(V.Label(T($"{month.Key}月", date.ToString("MMM", CultureInfo.GetCultureInfo("en"))), 13, color: V.Accent));
            var car = V.Label(V.Vehicle(leader.Key), 13); car.ToolTip = car.Text; Grid.SetColumn(car, 1); row.Children.Add(car);
            var distance = V.Label($"{V.Kilometers(leader.Sum(r => r.DistanceMeters))} km", 12, color: V.Muted); distance.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(distance, 2); row.Children.Add(distance);
            var button = V.Action(T($"查看{month.Key}月", $"Open {date:MMMM}"), () => { summaryPeriod = FootprintPeriod.Month; summaryAnchor = date; BuildSummary(); }, row, true);
            button.Height = double.NaN; button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; rows.Children.Add(button);
        }
        panel.Children.Add(rows); var card = V.Card(panel); card.Margin = new(0, 0, 0, 16); return card;
    }

    private void UpdateSpatialInsights(SummaryScene scene)
    {
        if (summarySpatialInsights is null) return;
        summarySpatialInsights.Content = null;
        if (scene.Missing > 0) return;
        var panel = new StackPanel();
        var metrics = new List<UIElement>();
        if (scene.Elevation is { ClimbMeters: >= 10 } elevation)
            metrics.Add(InsightFact("mountain", T("累计爬升", "Total ascent"), V.Number(elevation.ClimbMeters.ToString("N0", CultureInfo.InvariantCulture), "m", 26), ""));
        if (scene.Elevation is { } span && span.Maximum - span.Minimum >= 20)
            metrics.Add(InsightFact("mountain", T("高度跨度", "Elevation span"), V.Number((span.Maximum - span.Minimum).ToString("N0", CultureInfo.InvariantCulture), "m", 26), ""));
        if (metrics.Count > 0) panel.Children.Add(InsightTiles(metrics));
        if (scene.Regions.Count > 0 && regions is not null)
        {
            var content = new StackPanel { Margin = new(20, 16, 20, 18) };
            content.Children.Add(InsightHeading(T($"到访区域 · {scene.Regions.Count}", $"Regions visited · {scene.Regions.Count}")));
            var chips = new WrapPanel();
            foreach (var region in regions.Regions.Where(r => scene.Regions.Contains(r.Id)))
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = V.Icon("region", 17); icon.Margin = new(0, 0, 10, 0); line.Children.Add(icon);
                line.Children.Add(V.Label(AppLocalization.CurrentLanguage == "en" ? region.EnglishName : region.Name, 13));
                chips.Children.Add(new Border { Child = line, Background = V.Soft, BorderBrush = V.Line,
                    BorderThickness = new(1), CornerRadius = new(6), Padding = new(12, 8, 12, 8), Margin = new(0, 0, 8, 8) });
            }
            content.Children.Add(chips); var card = V.Card(content); card.Margin = new(0, 0, 0, 16); panel.Children.Add(card);
        }
        summarySpatialInsights.Content = panel;
    }
}
