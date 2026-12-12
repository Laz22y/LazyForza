using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LazyForza.Domain;

namespace LazyForza.Overlay;

internal sealed partial class SeasonalFinishSurface
{
    private static readonly Color RecordInk = Color.FromRgb(210, 168, 255);
    private static readonly Color TimingInk = Color.FromRgb(99, 216, 255);
    private static readonly Color Muted = Color.FromRgb(173, 191, 211);
    private static readonly Color Behind = Color.FromRgb(255, 199, 119);
    private static readonly Geometry Stopwatch = Geometry.Parse(
        "M 6,1 H 10 M 8,1 V 3 M 13,5 L 15,3 M 8,4 A 6,6 0 1 0 8.01,4 M 8,10 L 11,7");
    private DrawingGroup? summaryLayer;

    private void DrawSummary(DrawingContext dc, RaceTimingSummary result)
    {
        var ink = result.NewRecord ? RecordInk : TimingInk;
        // Cache typography and gradients across the timer ticks. Only the light and remaining time move.
        if (summaryLayer is null)
        {
            summaryLayer = new();
            using (var layer = summaryLayer.Open()) DrawSummaryLayer(layer, result, ink);
            summaryLayer.Freeze();
        }
        dc.DrawDrawing(summaryLayer);
        if (ReduceMotion) return;
        var sweep = (Elapsed - .13) / (result.NewRecord ? 1.15 : .8);
        if (sweep is > 0 and < 1)
        {
            var x = -140 + 630 * sweep;
            var reflection = new LinearGradientBrush(WithAlpha(ink, 0), WithAlpha(ink, 0),
                new Point(x - 94, 64), new Point(x + 94, 128)) { MappingMode = BrushMappingMode.Absolute };
            reflection.GradientStops.Insert(1, new(WithAlpha(ink, result.NewRecord ? .19 : .09), .5));
            dc.DrawRoundedRectangle(reflection, null, Card, 10, 10);
        }
        if (result.NewRecord && Elapsed < 1.2)
            dc.DrawRoundedRectangle(null, new Pen(Brush(WithAlpha(ink, .62 * Pulse(Elapsed, .43, .29))), 2), Card, 10, 10);
        dc.DrawRoundedRectangle(Brush(WithAlpha(ink, .72)), null, new Rect(19, 185, 312 * FractionLeft, 2), 1, 1);
    }

    private static void DrawSummaryLayer(DrawingContext dc, RaceTimingSummary result, Color ink)
    {
        var record = result.NewRecord;
        var background = new LinearGradientBrush(ColorAt("#192B3D"), ColorAt("#09121E"), 68);
        background.GradientStops.Insert(1, new(ColorAt("#101B2A"), .66));
        var glow = new RadialGradientBrush(WithAlpha(ink, record ? .28 : .16), WithAlpha(ink, 0))
        { Center = new(.92, 0), GradientOrigin = new(.92, 0), RadiusX = .82, RadiusY = .86 };
        dc.DrawRoundedRectangle(background, null, Card, 10, 10);
        dc.DrawRoundedRectangle(glow, new Pen(Brush(WithAlpha(ink, record ? .78 : .46)), 1.15), Card, 10, 10);
        dc.PushClip(new RectangleGeometry(Card, 10, 10));
        var hatch = new LinearGradientBrush(WithAlpha(ink, .085), WithAlpha(ink, 0), 90);
        for (var x = 213; x < 392; x += 13)
            dc.DrawLine(new Pen(hatch, 6), new(x, 3), new(x - 42, 64));
        dc.Pop();

        DrawGlyph(dc, record ? Trophy : Stopwatch, ink, 19, 13);
        var status = record ? T("新纪录", "New record") : T("赛后摘要", "Race summary");
        var kind = result.PointToPoint ? T("点到点", "Sprint") :
            T($"{result.ValidLaps} 圈有效", $"{result.ValidLaps} valid {(result.ValidLaps == 1 ? "lap" : "laps")}");
        Line(dc, status + "   ·   " + kind, 42, 27, 204, 13, ink, strong: true);
        if (result.PerformanceIndex > 0 && PerformanceClassCatalog.IsKnown(result.CarClass))
        {
            var tag = $"{PerformanceClassCatalog.Name(result.CarClass)}  {result.PerformanceIndex}";
            dc.DrawRoundedRectangle(Brush(ColorAt("#142235")), new Pen(Brush(WithAlpha(ink, .58)), 1),
                new Rect(264, 11, 66, 22), 5, 5);
            Line(dc, tag, 265, 27, 64, 13.5, Silver, TextAlignment.Center, true);
        }
        Line(dc, result.TrackName, 19, 58, 312, 22, Silver, strong: true, minimum: 16);

        var delta = result.DeltaSeconds;
        var theory = result.TheoreticalSeconds;
        var hasTheory = theory.HasValue && Math.Round(theory.Value * 1000) < Math.Round(result.BestSeconds * 1000);
        var showHistory = !result.PointToPoint && result.RecentSeconds.Count >= 2;
        var secondary = delta.HasValue || hasTheory;
        var label = result.PointToPoint ? T("完赛用时", "Finish time") : T("本场最快圈", "Best lap");
        Line(dc, label, 20, 81, 150, 12.5, Muted);
        Line(dc, RaceTime(result.TimeSeconds), 18, 113, secondary ? 158 : 304, secondary ? 31 : 35,
            Silver, strong: true, minimum: 22);
        if (secondary)
        {
            var subtitle = delta.HasValue ? T("较", "vs ") + ComparisonTitle(result.Comparison) : T("理论最快圈", "Theoretical best");
            var value = delta is { } d ? DeltaText(d) : RaceTime(theory!.Value);
            Line(dc, subtitle, 177, 81, 153, 12.5, Muted, TextAlignment.Right);
            Line(dc, value, 178, 113, 153, 28, delta > 0 ? Behind : ink, TextAlignment.Right, true, 19);
        }

        if (result.LargestLoss is { Count: > 1 } target)
            DrawSectorStrip(dc, target);
        else
            dc.DrawLine(new Pen(Brush(WithAlpha(Muted, .22)), 1), new(20, 124.5), new(330, 124.5));
        if (showHistory)
            DrawRecentLaps(dc, result, ink);
        else if (result.ReferenceSeconds is { } reference)
        {
            Line(dc, T("赛前参考", "Previous best"), 20, 147, 148, 13, Muted);
            Line(dc, RaceTime(reference), 172, 147, 158, 16, Silver, TextAlignment.Right, true);
        }
        else
        {
            Line(dc, ComparisonTitle(result.Comparison), 20, 148, 310, 13, Muted);
            Line(dc, T("暂无可比的历史成绩", "No comparable time yet"), 20, 170, 310, 15, Silver, strong: true);
            return;
        }

        var theoryFooter = hasTheory && delta.HasValue;
        if (result.LargestLoss is { } loss)
        {
            var source = loss.AgainstHistory ? T("较参考", "vs ref.") : T("较本场最佳", "vs session best");
            var labelWidth = theoryFooter ? 187 : 310;
            Line(dc, $"S{loss.Index + 1}  {source}  {DeltaText(loss.Seconds)}", 20, 171, labelWidth,
                13, Behind, strong: true, minimum: 11);
        }
        if (theoryFooter)
            Line(dc, T("理论 ", "Ideal ") + RaceTime(theory!.Value), 208, 171, 122, 13, Muted, TextAlignment.Right);
        else if (result.LargestLoss is null && theory.HasValue)
            Line(dc, T("最快圈跑出了本场全部最佳分段", "All session-best splits in one lap"), 20, 171, 310, 13, ink);
        else if (result.LargestLoss is null && showHistory && delta is null)
            Line(dc, T("暂无可比的历史成绩", "No comparable time yet"), 20, 171, 310, 13, Muted);
    }

    private static void DrawSectorStrip(DrawingContext dc, RaceSectorLoss target)
    {
        // Each tick is one sector in order, not a distance or a second ranking of the lap.
        const double gap = 4;
        var step = (310 + gap) / target.Count;
        for (var index = 0; index < target.Count; index++)
        {
            var x = 20 + index * step;
            var selected = index == target.Index;
            if (selected)
                dc.DrawRoundedRectangle(Brush(WithAlpha(Behind, .14)), null, new Rect(x, 120, step - gap, 7), 3, 3);
            dc.DrawRoundedRectangle(Brush(selected ? Behind : WithAlpha(Muted, .34)), null,
                new Rect(x, 122, step - gap, 3), 1.5, 1.5);
        }
    }

    private static void DrawRecentLaps(DrawingContext dc, RaceTimingSummary result, Color ink)
    {
        var count = result.RecentSeconds.Count;
        var inset = result.ValidLaps > count ? 43 : 0;
        if (inset > 0) Line(dc, T($"近{count}圈", $"Last {count}"), 20, 146, inset, 12, Muted);
        var width = (310d - inset) / count;
        for (var i = 0; i < count; i++)
        {
            var time = result.RecentSeconds[i];
            var x = 20 + inset + i * width;
            var best = Math.Round(time * 1000) == Math.Round(result.BestSeconds * 1000);
            if (best)
                dc.DrawRoundedRectangle(Brush(WithAlpha(ink, .13)), null, new Rect(x + 7, 130, width - 14, 23), 5, 5);
            Line(dc, RaceTime(time), x + 8, 147, width - 16, 15, best ? ink : Silver, TextAlignment.Center, best, 12);
            if (i == 0) continue;
            var pen = new Pen(Brush(WithAlpha(Muted, .6)), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, new(x - 2, 138), new(x + 1, 141.5));
            dc.DrawLine(pen, new(x + 1, 141.5), new(x - 2, 145));
        }
    }

    private static string DeltaText(double seconds) =>
        seconds.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) + " s";

    private static string ComparisonTitle(LapDeltaComparison comparison) => comparison switch
    {
        LapDeltaComparison.TrackBest => T("同赛道最佳", "Track best"),
        LapDeltaComparison.PerformanceIndexBest => T("同性能分最佳", "Same PI best"),
        LapDeltaComparison.CarBest => T("同车辆最佳", "Same car best"),
        _ => T("同等级最佳", "Class best")
    };

    private static void Line(DrawingContext dc, string text, double x, double baseline, double width, double size,
        Color ink, TextAlignment alignment = TextAlignment.Left, bool strong = false, double? minimum = null)
    {
        var brush = Brush(ink);
        if (minimum.HasValue)
        {
            var measured = HudTypography.Layout(text, new Rect(0, 0, 4096, 64), baseline, size, brush, alignment, strong);
            if (measured.Text.Width > width)
                size = Math.Max(minimum.Value, size * (width - 1) / measured.Text.Width);
        }
        HudTypography.Draw(dc, text, new Rect(x, baseline - size * 1.25, width, size * 1.65),
            baseline, size, brush, alignment, strong);
    }
}
