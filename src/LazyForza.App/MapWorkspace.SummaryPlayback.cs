using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LazyForza.Analysis;
using V = LazyForza.App.MapSummaryVisuals;

namespace LazyForza.App;

internal sealed partial class MapWorkspace
{
    private static readonly Brush DistributionSurface = new SolidColorBrush(Color.FromRgb(15, 22, 28));
    private Button? summaryPlayButton, summaryAllButton;
    private TextBlock? summaryPlaybackCaption, summaryPeriodCaption;
    private StackPanel? summaryAnnualStats;
    private int? summarySelectedBucket;
    internal void PlayQaSummary() => summaryPlayback.Toggle();
    internal void SeekQaSummary(double value) => summaryPlayback.Seek(value);
    internal bool SummaryPlaying => summaryPlayback.IsPlaying;
    internal TimeSpan SummaryPlaybackDuration => summaryPlayback.PlaybackDuration;
    internal double SummaryRenderMilliseconds => summaryPlayback.LastRenderMilliseconds;
    internal int SummaryRenderVertices => summaryPlayback.RenderedVertexCount;
    internal long SummaryRenderRevision => summaryPlayback.RenderRevision;

    private UIElement DistributionHeader(FootprintReport report)
    {
        var header = new Grid { Margin = new(24, 12, 24, 0) };
        header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(V.Label(T("行驶分布", "Driving map"), 17, true));
        summaryPeriodCaption = V.Label(report.Range.Period == FootprintPeriod.Year ? T($"{report.Range.Start.Year} 全年", $"{report.Range.Start.Year} · Full year") : SummaryDateLabel(), 12, color: V.Muted);
        summaryPeriodCaption.Margin = new(13, 0, 8, 0); heading.Children.Add(summaryPeriodCaption); header.Children.Add(heading);
        summaryPlayButton = V.Action(T("播放全年", "Play year"), () =>
        {
            summaryPlayback.Toggle();
        });
        summaryPlayButton.Height = 34; summaryPlayButton.Padding = new(11, 5, 11, 5);
        Grid.SetColumn(summaryPlayButton, 1); header.Children.Add(summaryPlayButton);
        UpdateSummaryPlayback(); return header;
    }
    private Grid DistributionMap(FootprintReport report)
    {
        var layer = new Grid { ClipToBounds = true };
        layer.Children.Add(summaryMap); layer.Children.Add(summaryPlayback);
        summaryMapStatus = V.Label(T("正在加载轨迹…", "Loading trails…"), 12, color: V.Muted);
        summaryMapStatus.Margin = new(20, 0, 20, 8); summaryMapStatus.VerticalAlignment = VerticalAlignment.Bottom; summaryMapStatus.HorizontalAlignment = HorizontalAlignment.Right;
        layer.Children.Add(summaryMapStatus);
        layer.SizeChanged += (_, _) => FitSummaryMap();
        return layer;
    }
    private Button DistributionCaption(FootprintReport report)
    {
        summaryPlaybackCaption = V.Label("", 12, color: new SolidColorBrush(Color.FromRgb(142, 164, 176)));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border { Width = 5, Height = 5, CornerRadius = new(3), Background = V.Accent, Margin = new(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(summaryPlaybackCaption);
        var button = V.Action(T("查看足迹", "View footprints"), () =>
        {
            var range = summarySelectedBucket is { } index && report.Range.MonthlyBuckets
                ? FootprintRange.Create(FootprintPeriod.Month, report.Buckets[index].Start) : report.Range;
            OpenSummaryFootprints(range);
        }, row, true);
        button.ToolTip = T("查看足迹", "View footprints"); button.Padding = new(0); button.Height = 26;
        button.HorizontalAlignment = HorizontalAlignment.Left; button.VerticalAlignment = VerticalAlignment.Bottom; button.Margin = new(28, 0, 0, 7);
        UpdateSummaryPlaybackProgress(); return button;
    }
    private UIElement MapCard(FootprintReport report)
    {
        summaryAnnualStats = null; summaryAllButton = null;
        var grid = new Grid(); grid.RowDefinitions.Add(new() { Height = new(56) }); grid.RowDefinitions.Add(new());
        grid.Children.Add(DistributionHeader(report));
        var scene = DistributionMap(report); Grid.SetRow(scene, 1); grid.Children.Add(scene);
        var caption = DistributionCaption(report); Grid.SetRow(caption, 1); grid.Children.Add(caption);
        var card = V.Card(grid); card.Background = DistributionSurface; return card;
    }
    private UIElement AnnualHero(FootprintReport report)
    {
        var grid = new Grid(); grid.RowDefinitions.Add(new() { Height = new(58) }); grid.RowDefinitions.Add(new()); grid.RowDefinitions.Add(new() { Height = new(84) });
        grid.Children.Add(DistributionHeader(report));
        var scene = new Grid { ClipToBounds = true };
        var terrain = DistributionMap(report); terrain.HorizontalAlignment = HorizontalAlignment.Right;
        scene.Children.Add(terrain);
        summaryAnnualStats = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new(28, 0, 0, 28), IsHitTestVisible = false };
        PopulateAnnualMetrics(report); scene.Children.Add(summaryAnnualStats);
        scene.Children.Add(DistributionCaption(report));
        scene.SizeChanged += (_, _) => { terrain.Width = scene.ActualWidth * .72; FitSummaryMap(); };
        Grid.SetRow(scene, 1); grid.Children.Add(scene);

        var footer = new Grid { Margin = new(24, 0, 24, 15) };
        footer.ColumnDefinitions.Add(new() { Width = new(49) }); footer.ColumnDefinitions.Add(new() { Width = new(16) }); footer.ColumnDefinitions.Add(new());
        var divider = new Border { BorderBrush = V.Line, BorderThickness = new(0, 1, 0, 0) }; Grid.SetColumnSpan(divider, 3); footer.Children.Add(divider);
        summaryAllButton = V.Action(T("全年", "All"), () => SelectSummaryBucket(null));
        summaryAllButton.Padding = new(5); summaryAllButton.Margin = new(0, 13, 0, 0); summaryAllButton.Height = 49; summaryAllButton.BorderThickness = new(0);
        footer.Children.Add(summaryAllButton);
        summaryChart = new(report) { Compact = true, Focusable = false, IsHitTestVisible = false };
        summaryChart.BucketActivated += index => SelectSummaryBucket(index);
        var selector = new Grid { Margin = new(0, 8, 0, 0) }; selector.Children.Add(summaryChart);
        var buttons = new UniformGrid { Columns = report.Buckets.Count };
        for (var i = 0; i < report.Buckets.Count; i++)
        {
            var index = i; var bucket = report.Buckets[index];
            var name = T($"{bucket.Start.Month}月", bucket.Start.ToString("MMMM", CultureInfo.GetCultureInfo("en")));
            var button = V.Action(name, () => SelectSummaryBucket(index), new Grid(), true);
            button.Height = double.NaN; button.Padding = new(0); button.IsEnabled = bucket.HasRecords && !bucket.IsFuture;
            button.ToolTip = $"{name} · {V.Kilometers(bucket.DistanceMeters)} km";
            button.MouseEnter += (_, _) => summaryChart?.Hover(index); button.MouseLeave += (_, _) => summaryChart?.Hover(-1);
            button.GotKeyboardFocus += (_, _) => summaryChart?.Hover(index); button.LostKeyboardFocus += (_, _) => summaryChart?.Hover(-1);
            buttons.Children.Add(button);
        }
        selector.Children.Add(buttons);
        Grid.SetColumn(selector, 2); footer.Children.Add(selector); Grid.SetRow(footer, 2); grid.Children.Add(footer);
        UpdateSummaryPlayback();
        var card = V.Card(grid); card.Background = DistributionSurface; return card;
    }
    private void PopulateAnnualMetrics(FootprintReport report)
    {
        if (summaryAnnualStats is null) return;
        summaryAnnualStats.Children.Clear();
        var title = V.Label(summarySelectedBucket is not null ? T($"{report.Range.Start.Month}月", report.Range.Start.ToString("MMM", CultureInfo.GetCultureInfo("en"))) : report.Range.Start.Year.ToString(CultureInfo.InvariantCulture), 51);
        title.FontFamily = new("Segoe UI"); summaryAnnualStats.Children.Add(title);
        var dates = V.Label($"{report.Range.Start:MM.dd} — {report.Through:MM.dd}", 12, color: V.Muted); dates.Margin = new(0, 3, 0, 27); summaryAnnualStats.Children.Add(dates);
        var distance = V.Number(V.Kilometers(report.DistanceMeters), "km", 35); summaryAnnualStats.Children.Add(distance);
        var label = V.Label(T("行驶里程", "Distance"), 12, color: V.Muted); label.Margin = new(0, 4, 0, 23); summaryAnnualStats.Children.Add(label);
        void Detail(string icon, string value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 10) };
            var symbol = V.Icon(icon, 17); symbol.Opacity = .65; symbol.Margin = new(0, 0, 10, 0); row.Children.Add(symbol); row.Children.Add(V.Label(value, 14, color: V.Muted)); summaryAnnualStats.Children.Add(row);
        }
        var minutes = (long)Math.Floor(report.MovingSeconds / 60);
        Detail("time", T($"{minutes / 60} 小时 {minutes % 60} 分", $"{minutes / 60} h {minutes % 60} min"));
        Detail("calendar", T($"{report.ActiveDays} 天", $"{report.ActiveDays} days"));
    }
    private void SelectSummaryBucket(int? index)
    {
        if (summaryReport is not { } report) return;
        summarySelectedBucket = index;
        summaryPlayback.SelectBucket(index);
        FitSummaryMap();
        if (IsVisible && preferences.AutoPlaySummary) summaryPlayback.PlayFromStart(index);
        if (summaryAnnualStats is not null)
        {
            var selected = index is { } i ? FootprintReport.Create(report.Records,
                FootprintRange.Create(FootprintPeriod.Month, report.Buckets[i].Start), report.Through) : report;
            PopulateAnnualMetrics(selected);
            if (summaryPeriodCaption is not null) summaryPeriodCaption.Text = index is { } b
                ? T($"{report.Range.Start.Year} 年 {report.Buckets[b].Start.Month} 月", report.Buckets[b].Start.ToString("MMM yyyy", CultureInfo.GetCultureInfo("en")))
                : T($"{report.Range.Start.Year} 全年", $"{report.Range.Start.Year} · Full year");
        }
        UpdateSummaryPlayback();
    }
    private void UpdateSummaryPlayback()
    {
        if (summaryPlayButton is not null)
        {
            var name = summaryPlayback.IsPlaying ? T("暂停", "Pause") : summaryPlayback.HasPlayback ? T("继续播放", "Resume") :
                summaryReport?.Range.Period == FootprintPeriod.Year ? T("播放全年", "Play year") : T("播放足迹", "Play trails");
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = V.Icon(summaryPlayback.IsPlaying ? "pause" : "play", 14); icon.Margin = new(0, 0, 7, 0); content.Children.Add(icon); content.Children.Add(V.Label(name, 12));
            summaryPlayButton.Content = content; summaryPlayButton.IsEnabled = summaryScene?.Timeline.Strokes.Count > 0;
            System.Windows.Automation.AutomationProperties.SetName(summaryPlayButton, name);
        }
        if (summaryAllButton is not null)
        {
            var all = summarySelectedBucket is null && !summaryPlayback.HasPlayback;
            summaryAllButton.Background = all ? V.Soft : Brushes.Transparent;
            summaryAllButton.Content = V.Label(T("全年", "All"), 12, color: all ? V.Accent : V.Muted);
        }
        summaryChart?.SetSelection(summarySelectedBucket);
        UpdateSummaryPlaybackProgress();
    }
    private void UpdateSummaryPlaybackProgress()
    {
        if (summaryReport is not { } report) return;
        summaryChart?.SetPlayback(summaryPlayback.HasPlayback ? summaryScene?.Timeline : null, summaryPlayback.TimelineProgress);
        if (summaryPlaybackCaption is null) return;
        var bucket = summaryPlayback.PlayingBucket;
        var caption = bucket is { } i ? report.Range.MonthlyBuckets
            ? T($"播放至 {report.Buckets[i].Start.Month} 月", $"Playing · {report.Buckets[i].Start:MMM}")
            : T($"播放至 {report.Buckets[i].Start:M月d日}", $"Playing · {report.Buckets[i].Start.ToString("MMM d", CultureInfo.GetCultureInfo("en"))}")
            : summarySelectedBucket is { } selected ? T($"{report.Buckets[selected].Start.Month}月足迹", report.Buckets[selected].Start.ToString("MMMM", CultureInfo.GetCultureInfo("en")) + " trails")
            : report.Range.Period == FootprintPeriod.Year ? T("全年足迹", "Yearly trails") : T("查看足迹", "View footprints");
        if (summaryPlaybackCaption.Text != caption) summaryPlaybackCaption.Text = caption;
    }
}
