using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using LazyForza.Analysis;
using LazyForza.Maps;

namespace LazyForza.App;

/// <summary>Resolution-independent chart with keyboard and pointer drill-down.</summary>
internal sealed class MapSummaryChart : FrameworkElement
{
    private readonly FootprintReport report;
    private int hovered = -1;
    private int? selected;
    private MapTrailTimeline? playback;
    private double progress;
    internal bool Compact { get; init; }
    internal void SetSelection(int? value) { selected = value; InvalidateVisual(); }
    internal void SetPlayback(MapTrailTimeline? value, double fraction)
    {
        if (ReferenceEquals(playback, value) && (value is null || Math.Abs(progress - fraction) < .002)) return;
        playback = value; progress = fraction; InvalidateVisual();
    }
    internal event Action<int?>? BucketHovered;
    internal event Action<int>? BucketActivated;
    private bool Annual => report.Range.Period == FootprintPeriod.Year;
    private bool Timeline => report.Range.Period == FootprintPeriod.Day;
    internal MapSummaryChart(FootprintReport report)
    {
        this.report = report; Focusable = !Timeline; Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, MapSummaryVisuals.T("里程图表，方向键选择日期，回车查看", "Mileage chart. Use arrow keys to select a date and Enter to open it."));
        MouseMove += (_, e) => Hover(IndexAt(e.GetPosition(this)));
        MouseLeave += (_, _) => Hover(-1);
        MouseLeftButtonUp += (_, e) => Activate(IndexAt(e.GetPosition(this)));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Left) Hover(Math.Max(0, hovered - 1));
            else if (e.Key == Key.Right) Hover(Math.Min(report.Buckets.Count - 1, hovered + 1));
            else if (e.Key == Key.Home) Hover(0);
            else if (e.Key == Key.End) Hover(report.Buckets.Count - 1);
            else if (e.Key is Key.Enter or Key.Space) Activate(hovered);
            else return;
            e.Handled = true;
        };
        LostKeyboardFocus += (_, _) => Hover(-1);
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    internal void Hover(int index)
    {
        if (index < -1 || index >= report.Buckets.Count) index = -1;
        if (hovered == index) return;
        hovered = index; InvalidateVisual(); BucketHovered?.Invoke(index >= 0 && report.Buckets[index].HasRecords ? index : null);
    }
    internal void Activate(int index)
    {
        if (index >= 0 && index < report.Buckets.Count && report.Buckets[index].HasRecords && !report.Buckets[index].IsFuture)
            BucketActivated?.Invoke(index);
    }
    private int IndexAt(Point point)
    {
        if (Timeline || point.Y < 0 || point.Y > ActualHeight - 5) return -1;
        var left = Compact ? 0 : Annual ? 16 : 54; var width = ActualWidth - left - (Compact ? 0 : 16);
        if (point.X < left || point.X >= left + width || width <= 0) return -1;
        return Math.Clamp((int)((point.X - left) / width * report.Buckets.Count), 0, report.Buckets.Count - 1);
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        if (ActualWidth < 100 || ActualHeight < 45) return;
        if (Compact) { DrawCompact(dc); return; }
        if (Timeline) { DrawTimeline(dc); return; }
        var left = Annual ? 16d : 54d; var right = ActualWidth - 16;
        var top = Annual ? ActualHeight < 110 ? 8d : 32d : 28d; var baseline = ActualHeight - 42; var height = Math.Max(12, baseline - top);
        var maximum = NiceMaximum(report.Buckets.Max(b => b.DistanceMeters) / 1000);
        var pen = new Pen(MapSummaryVisuals.Line, 1);
        if (!Annual)
        {
            Write(dc, "km", 20, 0, 12, MapSummaryVisuals.Muted);
            for (var i = 0; i <= 4; i++)
            {
                var y = baseline - height * i / 4;
                dc.DrawLine(pen, new(left, y), new(right, y));
                Write(dc, (maximum * i / 4).ToString("0.#", CultureInfo.InvariantCulture), left - 12, y - 8, 12, MapSummaryVisuals.Muted, rightAlign: true);
            }
        }
        else dc.DrawLine(pen, new(left, baseline), new(right, baseline));
        var slot = (right - left) / report.Buckets.Count;
        for (var i = 0; i < report.Buckets.Count; i++)
        {
            var bucket = report.Buckets[i]; var center = left + slot * (i + .5); var barHeight = height * bucket.DistanceMeters / 1000 / maximum;
            var width = Math.Min(Annual ? 25 : report.Buckets.Count <= 7 ? 32 : 17, slot * .62);
            if (bucket.HasRecords && barHeight > 0)
                dc.DrawRectangle(MapSummaryVisuals.Bar, null, new(center - width / 2, baseline - Math.Max(1, barHeight), width, Math.Max(1, barHeight)));
            var label = BucketLabel(bucket);
            if (Annual || report.Buckets.Count <= 7 || i == 0 || i == report.Buckets.Count - 1 || bucket.Start.Day % 5 == 0 && i < report.Buckets.Count - 2)
                Write(dc, label, center, baseline + 10, 13, bucket.IsFuture ? new SolidColorBrush(Color.FromRgb(88, 99, 110)) : MapSummaryVisuals.Muted, centerAlign: true);
            if (i == hovered && bucket.HasRecords)
            {
                var y = baseline - Math.Max(1, barHeight);
                dc.DrawEllipse(MapSummaryVisuals.Accent, null, new(center, y), 3, 3);
                Bubble(dc, $"{HoverLabel(bucket)} · {bucket.DistanceMeters / 1000:0.#} km", center, Math.Max(32, y - 12));
            }
        }
    }
    private void DrawCompact(DrawingContext dc)
    {
        var slot = ActualWidth / report.Buckets.Count; var baseline = ActualHeight - 26;
        var peak = Math.Max(1, report.Buckets.Max(b => b.DistanceMeters));
        for (var i = 0; i < report.Buckets.Count; i++)
        {
            var bucket = report.Buckets[i]; var center = (i + .5) * slot;
            var active = selected == i || playback?.BucketAt(progress) == i;
            if (active || hovered == i && bucket.HasRecords)
                dc.DrawRoundedRectangle(MapSummaryVisuals.Soft, null, new(i * slot + 1, 2, Math.Max(1, slot - 3), ActualHeight - 2), 3, 3);
            var height = bucket.HasRecords ? Math.Max(4, 24 * bucket.DistanceMeters / peak) : 2;
            var bounds = new Rect(center - 7, baseline - height, 14, height);
            dc.DrawRectangle(MapSummaryVisuals.DimAccent, null, bounds);
            if (playback is not null)
            {
                var index = -1;
                for (var b = 0; b < playback.Buckets.Count; b++) if (playback.Buckets[b] == i) { index = b; break; }
                var fill = index < 0 ? 0 : Math.Clamp((progress * playback.End - index) / 1.7, 0, 1);
                if (fill > 0) dc.DrawRectangle(MapSummaryVisuals.Accent, null, new(bounds.X, bounds.Bottom - height * fill, 14, height * fill));
            }
            else if ((active || hovered == i) && bucket.HasRecords) dc.DrawRectangle(MapSummaryVisuals.Accent, null, bounds);
            Write(dc, BucketLabel(bucket), center, baseline + 8, 11, bucket.HasRecords ? MapSummaryVisuals.Muted : new SolidColorBrush(Color.FromRgb(80, 98, 109)), centerAlign: true);
        }
    }
    private string BucketLabel(FootprintBucket bucket) => report.Range.MonthlyBuckets ? MapSummaryVisuals.T($"{bucket.Start.Month}月", bucket.Start.ToString("MMM", CultureInfo.GetCultureInfo("en"))) :
        report.Range.Period == FootprintPeriod.Week ? MapSummaryVisuals.T("周" + "一二三四五六日"[((int)bucket.Start.DayOfWeek + 6) % 7], bucket.Start.ToString("ddd", CultureInfo.GetCultureInfo("en"))) : bucket.Start.Day.ToString(CultureInfo.InvariantCulture);
    private string HoverLabel(FootprintBucket bucket) => report.Range.MonthlyBuckets ? MapSummaryVisuals.T($"{bucket.Start.Month}月", bucket.Start.ToString("MMM yyyy", CultureInfo.GetCultureInfo("en"))) : MapSummaryVisuals.T($"{bucket.Start.Month}月{bucket.Start.Day}日", bucket.Start.ToString("MMM d", CultureInfo.GetCultureInfo("en")));
    private void DrawTimeline(DrawingContext dc)
    {
        if (report.Intervals.Count == 0) return;
        var first = report.Intervals.Min(i => i.Start.TimeOfDay.TotalHours); var last = report.Intervals.Max(i => (i.End - i.Start.Date).TotalHours);
        var start = Math.Max(0, Math.Floor(first / 2) * 2); var end = Math.Min(24, Math.Ceiling(last / 2) * 2 + 2);
        if (end - start < 4) { start = Math.Max(0, start - 2); end = Math.Min(24, start + 4); }
        var left = 50d; var right = ActualWidth - 44; var y = ActualHeight * .47;
        double X(double hour) => left + (hour - start) / (end - start) * (right - left);
        dc.DrawLine(new(MapSummaryVisuals.Line, 5), new(left, y), new(right, y));
        var step = end - start > 12 ? 4 : 2;
        for (var hour = start; hour <= end; hour += step)
        {
            dc.DrawLine(new(MapSummaryVisuals.Muted, 1), new(X(hour), y - 8), new(X(hour), y + 8));
            Write(dc, $"{hour:00}:00", X(hour), y + 18, 13, MapSummaryVisuals.Ink, centerAlign: true);
        }
        var lastLabelEnd = double.NegativeInfinity;
        foreach (var interval in report.Intervals)
        {
            var a = X(interval.Start.TimeOfDay.TotalHours); var b = X((interval.End - interval.Start.Date).TotalHours);
            dc.DrawRoundedRectangle(MapSummaryVisuals.Bar, null, new(a, y - 6, Math.Max(3, b - a), 12), 5, 5);
            var label = $"{interval.Start:HH:mm}–{interval.End:HH:mm}"; var center = (a + b) / 2;
            if (center - 54 > lastLabelEnd) { Write(dc, label, center, y - 40, 15, MapSummaryVisuals.Ink, centerAlign: true); lastLabelEnd = center + 54; }
        }
    }
    private void Bubble(DrawingContext dc, string value, double x, double bottom)
    {
        var text = Formatted(value, 13, MapSummaryVisuals.Ink); var width = text.Width + 22; var left = Math.Clamp(x - width / 2, 4, Math.Max(4, ActualWidth - width - 4));
        dc.DrawRoundedRectangle(MapSummaryVisuals.Surface, new(MapSummaryVisuals.Muted, .7), new(left, bottom - 31, width, 31), 5, 5);
        var tip = new StreamGeometry(); using (var g = tip.Open()) { g.BeginFigure(new(x - 5, bottom), true, true); g.LineTo(new(x, bottom + 6), true, false); g.LineTo(new(x + 5, bottom), true, false); }
        dc.DrawGeometry(MapSummaryVisuals.Muted, null, tip); dc.DrawText(text, new(left + 11, bottom - 24));
    }
    private static double NiceMaximum(double value)
    {
        if (value <= 0) return 1;
        var exponent = Math.Pow(10, Math.Floor(Math.Log10(value / 4))); var step = Math.Ceiling(value / 4 / exponent) * exponent;
        return step * 4;
    }
    private FormattedText Formatted(string value, double size, Brush color) => new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private void Write(DrawingContext dc, string value, double x, double y, double size, Brush color, bool centerAlign = false, bool rightAlign = false)
    { var text = Formatted(value, size, color); dc.DrawText(text, new(x - (centerAlign ? text.Width / 2 : rightAlign ? text.Width : 0), y)); }
}
