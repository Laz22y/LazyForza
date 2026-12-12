using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Domain;

namespace LazyForza.Overlay;

public sealed record SeasonalFinishStage(string Name, RaceStageTiming? Timing);

public sealed record SeasonalFinishPrompt(string Title, string EventType, string RaceType,
    IReadOnlyList<SeasonalFinishStage> Stages, int? Points, bool ShowTimes = false);

internal enum SeasonalFinishState { Asking, Saved, Declined }

internal sealed partial class SeasonalFinishSurface(SeasonalFinishPrompt? prompt, RaceTimingSummary? summary = null,
    EnrollmentPrompt? enrollment = null) : FrameworkElement
{
    private const double WidthDip = SeasonalFinishHudSettings.CardWidth;
    private const double HeightDip = SeasonalFinishHudSettings.CardHeight;
    private static readonly Rect Card = new(3, 3, WidthDip - 6, HeightDip - 6);
    private static readonly Color Silver = Color.FromRgb(240, 243, 247);
    private static readonly Color Ash = Color.FromRgb(155, 166, 177);
    private const int RimDpiScale = 2;
    private const int RimWidth = (int)WidthDip * RimDpiScale;
    private const int RowHeight = 28;
    private const int TwoStageHeight = 222;
    internal const int ThreeStageHeight = TwoStageHeight + RowHeight;
    private static readonly Lazy<RimPixel[]> ShortRim = new(() => BuildRimPixels(TwoStageHeight));
    private static readonly Lazy<RimPixel[]> FullRim = new(() => BuildRimPixels(ThreeStageHeight));
    private int RimHeight => (int)PanelHeight * RimDpiScale;
    private RimPixel[] RimPixels => PanelHeight == TwoStageHeight ? ShortRim.Value : FullRim.Value;
    private Rect PanelBounds => new(3, 3, WidthDip - 6, PanelHeight - 6);
    internal double PanelHeight => prompt is not null ? ChampionshipHeight(prompt.Stages.Count)
        : enrollment is not null ? EnrollmentHeight(enrollment) : HeightDip;

    internal static int ChampionshipHeight(int count) => count switch
    {
        2 => TwoStageHeight,
        3 => ThreeStageHeight,
        _ => throw new ArgumentOutOfRangeException(nameof(count))
    };
    private static readonly Geometry Trophy = Geometry.Parse("M 5,2 H 12 V 7 A 3.5,3.5 0 0 1 5,7 Z M 5,3 H 2 V 5 A 3,3 0 0 0 5,8 M 12,3 H 15 V 5 A 3,3 0 0 1 12,8 M 8.5,10.5 V 14 M 5,14 H 12");
    private static readonly Geometry Yes = Geometry.Parse("M 2,8 L 6,12 L 14,4");
    private static readonly Geometry No = Geometry.Parse("M 4,4 L 12,12 M 12,4 L 4,12");
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface TitleFace = new(Regular.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Mono = new("Consolas");
    private WriteableBitmap? rim;
    private int[]? rimBuffer;
    private readonly Color accent = prompt?.RaceType switch
    {
        "街头" => Color.FromRgb(224, 120, 214),
        "越野" => Color.FromRgb(142, 220, 132),
        "泥地" => Color.FromRgb(246, 167, 81),
        "山道" => Color.FromRgb(176, 164, 255),
        "直线" => Color.FromRgb(242, 119, 126),
        _ => Color.FromRgb(72, 172, 246)
    };

    internal static SeasonalFinishSurface Preview(RaceTimingSummary? result = null, bool combined = false)
    {
        if (result is not null && !combined)
            return new(null, result) { FractionLeft = .68, Elapsed = 2.65, Width = WidthDip, Height = HeightDip };
        return PreviewChampionship(OverlayCoordinator.ChampionshipPreview() with { ShowTimes = combined });
    }

    internal static SeasonalFinishSurface PreviewChampionship(SeasonalFinishPrompt sample) =>
        new(sample) { FractionLeft = .68, Elapsed = 2.65, Width = WidthDip, Height = ChampionshipHeight(sample.Stages.Count) };

    internal SeasonalFinishState State { get; set; }
    internal double FractionLeft { get; set; } = 1;
    internal double Elapsed { get; set; }
    internal bool ReduceMotion { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double entry = ReduceMotion || State != SeasonalFinishState.Asking ? 1 : Smooth(Elapsed / .22);
        dc.PushOpacity(entry);
        dc.PushTransform(new TranslateTransform((1 - entry) * 10, 0));
        if (prompt is null)
        {
            if (enrollment is { } hint) DrawEnrollment(dc, hint);
            else if (summary is { } result) DrawSummary(dc, result);
            dc.Pop();
            dc.Pop();
            return;
        }
        var ink = State == SeasonalFinishState.Saved ? Silver : State == SeasonalFinishState.Declined ? Ash : accent;
        var background = new LinearGradientBrush(ColorAt("#152734"), ColorAt("#101D29"), 63);
        background.GradientStops.Insert(1, new(ColorAt("#0E1D28"), .64));
        var tint = new RadialGradientBrush(WithAlpha(ink, .12), Colors.Transparent)
        { GradientOrigin = new(1, 0), Center = new(1, 0), RadiusX = .78, RadiusY = 1 };
        dc.DrawRoundedRectangle(background, new Pen(Brush(ColorAt("#2E424F")), 1), PanelBounds, 10, 10);
        dc.DrawRoundedRectangle(tint, null, PanelBounds, 10, 10);
        PaintEdge(dc, ink);
        DrawGlyph(dc, Trophy, ink, 19, 13);
        Line(dc, prompt.EventType, 42, 27, 222, 13, ink, strong: true, minimum: 11);
        if (prompt.Points is { } points)
            Line(dc, T($"+{points} 分", $"+{points} PTS"), 265, 27, 65, 14, ink, TextAlignment.Right, true);
        Line(dc, prompt.Title, 19, 58, 312, 24, Silver, strong: true, minimum: 16);
        DrawStages(dc, prompt, ink);
        dc.PushTransform(new TranslateTransform(0, PanelHeight - HeightDip));
        if (State == SeasonalFinishState.Asking)
        {
            Line(dc, T("游戏内已记为完成？", "Marked complete in the game?"), 20, 124, 310, 13, Muted);
            Answer(dc, 20, true, ink, T("已完成", "Completed"), "F8");
            Answer(dc, 179, false, ink, T("未完成", "Incomplete"), "F9");
        }
        else
        {
            var saved = State == SeasonalFinishState.Saved;
            DrawGlyph(dc, saved ? Yes : No, ink, 20, 135);
            Line(dc, saved ? T("已记录完成", "Completion saved") : T("未记录", "Not recorded"),
                46, 149, 280, 16, ink, strong: true);
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private void DrawStages(DrawingContext dc, SeasonalFinishPrompt race, Color ink)
    {
        var divider = new Pen(Brush(WithAlpha(ink, .23)), 1);
        dc.DrawLine(divider, new(20, 70.5), new(330, 70.5));
        for (var i = 0; i < race.Stages.Count; ++i)
        {
            var stage = race.Stages[i];
            var progress = ReduceMotion || State != SeasonalFinishState.Asking ? 1 : Smooth((Elapsed - .10 - i * .075) / .22);
            var baseline = 90 + RowHeight * i;
            dc.PushOpacity(progress);
            dc.PushTransform(new TranslateTransform(0, (1 - progress) * 5));
            Line(dc, $"0{i + 1}", 20, baseline, 21, 12, ink, strong: true);
            Line(dc, stage.Name, 46, baseline, race.ShowTimes ? 166 : 284, 14, Silver, strong: true, minimum: 11);
            if (race.ShowTimes)
            {
                if (stage.Timing is { } timing)
                {
                    var kind = timing.PointToPoint ? T("用时", "Time") : T("最快", "Best");
                    Line(dc, kind, 214, baseline, 31, 11.5, Muted, TextAlignment.Right);
                    Line(dc, RaceTime(timing.Seconds), 248, baseline, 82, 16,
                        timing.NewRecord ? RecordInk : Silver, TextAlignment.Right, true, 12);
                }
                else Line(dc, "—", 248, baseline, 82, 15, Muted, TextAlignment.Right);
            }
            dc.Pop();
            dc.Pop();
        }
        var bottom = 75.5 + RowHeight * race.Stages.Count;
        dc.DrawLine(divider, new(20, bottom), new(330, bottom));
    }

    private static string RaceTime(double seconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
        return FormattableString.Invariant($"{(int)time.TotalMinutes}:{time.Seconds:00}.{time.Milliseconds:000}");
    }

    private void PaintEdge(DrawingContext dc, Color ink)
    {
        if (State != SeasonalFinishState.Asking)
        {
            if (State == SeasonalFinishState.Saved)
            {
                var flash = ReduceMotion ? .6 : .20 + .80 * Math.Max(Pulse(Elapsed, .13, .14), Pulse(Elapsed, .46, .15));
                dc.DrawRoundedRectangle(null, new Pen(Brush(WithAlpha(ink, .29 * flash)), 4.2), PanelBounds, 10, 10);
                dc.DrawRoundedRectangle(null, new Pen(Brush(WithAlpha(ink, flash)), 1.85), PanelBounds, 10, 10);
                if (!ReduceMotion && flash > .26)
                    dc.DrawRoundedRectangle(Brush(WithAlpha(ink, (flash - .26) * .10)), null, PanelBounds, 10, 10);
            }
            else
            {
                var pixels = rimBuffer ??= new int[RimWidth * RimHeight];
                var remainingLength = 1 - Smooth(Elapsed / .65);
                foreach (var pixel in RimPixels)
                {
                    var amount = Smooth((remainingLength - pixel.Fraction) * 50);
                    pixels[pixel.Index] = Premultiply(Ash, .68 * pixel.Core * amount);
                }
                DrawRibbon(dc, pixels);
            }
            return;
        }
        var fraction = FractionLeft;
        if (fraction <= 0) return;
        var t = ReduceMotion ? 0 : Elapsed;
        var travel = .16 + t / 4.2 + .032 * Math.Sin(t * 1.35);
        var frontFade = Math.Min(.051, fraction * .28);
        var rearFade = Math.Min(.107, fraction * .52);
        var separation = Smooth((1 - fraction) / .055);
        var remaining = Smooth(fraction / .059);
        var secondCrest = .5 + .08 * Math.Sin(t * 1.86);
        var buffer = rimBuffer ??= new int[RimWidth * RimHeight];
        foreach (var pixel in RimPixels)
        {
            var relative = travel - pixel.Fraction;
            var distance = relative - Math.Floor(relative);
            var position = distance / fraction;
            var envelope = (1 - separation + separation * Smooth(distance / frontFade) * Smooth((fraction - distance) / rearFade)) * remaining;
            var glint = Math.Min(1, .86 * Pulse(position, .14, .15) + .58 * Pulse(position, secondCrest, .18));
            var alpha = (.54 + .44 * glint) * envelope;
            if (alpha < .003) { buffer[pixel.Index] = 0; continue; }
            var color = Mix(ink, Color.FromRgb(241, 249, 255), .16 + .68 * glint);
            var opacity = 1 - (1 - alpha * pixel.Core) * (1 - .31 * alpha * pixel.Bloom);
            buffer[pixel.Index] = Premultiply(color, opacity);
        }
        DrawRibbon(dc, buffer);
    }

    private void DrawRibbon(DrawingContext dc, int[] buffer)
    {
        rim ??= new(RimWidth, RimHeight, 96 * RimDpiScale, 96 * RimDpiScale, PixelFormats.Pbgra32, null);
        rim.WritePixels(new Int32Rect(0, 0, RimWidth, RimHeight), buffer, RimWidth * 4, 0);
        dc.DrawImage(rim, new Rect(0, 0, WidthDip, PanelHeight));
    }

    private void Answer(DrawingContext dc, double x, bool yes, Color ink, string label, string key)
    {
        var fill = yes ? Mix(ColorAt("#102431"), ink, .22) : ColorAt("#182935");
        var stroke = yes ? Mix(ColorAt("#375060"), ink, .56) : ColorAt("#375060");
        dc.DrawRoundedRectangle(Brush(fill), new Pen(Brush(stroke), 1), new Rect(x, 136, 151, 40), 6, 6);
        DrawGlyph(dc, yes ? Yes : No, Silver, x + 9, 148);
        DrawText(dc, label, 13, Silver, x + 31, 147, 89, TitleFace);
        dc.DrawRoundedRectangle(Brush(ColorAt("#101F2C")), new Pen(Brush(ColorAt("#536878")), 1), new Rect(x + 118, 145, 24, 21), 4, 4);
        DrawText(dc, key, 12, ColorAt("#D7E9F7"), x + 123, 147, 18, Mono);
    }

    private void DrawText(DrawingContext dc, string value, double size, Color ink, double x, double y, double width,
        Typeface? face = null, bool alignRight = false)
    {
        var text = new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            face ?? Regular, size, Brush(ink), VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left
        };
        dc.DrawText(text, new(x, y));
    }

    private static void DrawGlyph(DrawingContext dc, Geometry glyph, Color ink, double x, double y)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.DrawGeometry(null, new Pen(Brush(ink), 1.55)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, glyph);
        dc.Pop();
    }

    private readonly record struct RimPixel(int Index, double Fraction, double Core, double Bloom);

    private static RimPixel[] BuildRimPixels(int height)
    {
        const double radius = 10;
        const double arc = Math.PI * radius / 2;
        var horizontal = Card.Width - 2 * radius;
        var vertical = height - 6 - 2 * radius;
        var length = 4 * arc + 2 * (horizontal + vertical);
        var result = new List<RimPixel>();
        for (var row = 0; row < height * RimDpiScale; row++)
        for (var col = 0; col < RimWidth; col++)
        {
            var x = (col + .5) / RimDpiScale - WidthDip / 2;
            var y = (row + .5) / RimDpiScale - height / 2d;
            var dx = Math.Abs(x) - horizontal / 2;
            var dy = Math.Abs(y) - vertical / 2;
            var corner = dx > 0 && dy > 0;
            var distance = Math.Abs((corner ? Math.Sqrt(dx * dx + dy * dy) : Math.Max(dx, dy)) - radius);
            if (distance >= 2.9) continue;
            double along;
            if (corner)
            {
                var angle = radius * Math.Atan2(dy, dx);
                along = (x > 0, y > 0) switch
                {
                    (false, false) => angle,
                    (true, false) => 2 * arc + horizontal - angle,
                    (true, true) => 2 * arc + horizontal + vertical + angle,
                    _ => 4 * arc + 2 * horizontal + vertical - angle
                };
            }
            else if (dy >= dx)
                along = y < 0 ? arc + x + horizontal / 2 : 3 * arc + horizontal + vertical + horizontal / 2 - x;
            else
                along = x > 0 ? 2 * arc + horizontal + y + vertical / 2
                    : 4 * arc + 2 * horizontal + vertical + vertical / 2 - y;
            result.Add(new(row * RimWidth + col, along / length,
                Smooth((1.18 - distance) / .5), Smooth((2.9 - distance) / 2.25)));
        }
        return result.ToArray();
    }

    private static int Premultiply(Color color, double opacity) =>
        ((int)(opacity * 255 + .5) << 24) | ((int)(opacity * color.R + .5) << 16) |
        ((int)(opacity * color.G + .5) << 8) | (int)(opacity * color.B + .5);

    private static string T(string zh, string en) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? en : zh;
    private static double Smooth(double value) { var t = Math.Clamp(value, 0, 1); return t * t * (3 - 2 * t); }
    private static double Pulse(double x, double center, double width) { var d = (x - center) / width; return Math.Exp(-d * d); }
    private static SolidColorBrush Brush(Color color) => new(color);
    private static Color ColorAt(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Color WithAlpha(Color color, double alpha) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), color.R, color.G, color.B);
    private static Color Mix(Color from, Color to, double t) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * t), (byte)Math.Round(from.G + (to.G - from.G) * t), (byte)Math.Round(from.B + (to.B - from.B) * t));
}
