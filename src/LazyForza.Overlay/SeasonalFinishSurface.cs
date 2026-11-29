using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Domain;

namespace LazyForza.Overlay;

public sealed record SeasonalFinishPrompt(string Title, string EventType, string RaceType, int Recognized, int Routes, int? Points);

internal enum SeasonalFinishState { Asking, Saved, Declined }

internal sealed class SeasonalFinishSurface(SeasonalFinishPrompt prompt) : FrameworkElement
{
    private const double WidthDip = SeasonalFinishHudSettings.CardWidth;
    private const double HeightDip = SeasonalFinishHudSettings.CardHeight;
    private static readonly Rect Card = new(3, 3, WidthDip - 6, HeightDip - 6);
    private static readonly Color Silver = Color.FromRgb(240, 243, 247);
    private static readonly Color Ash = Color.FromRgb(155, 166, 177);
    private const int RimDpiScale = 2;
    private const int RimWidth = (int)WidthDip * RimDpiScale;
    private const int RimHeight = (int)HeightDip * RimDpiScale;
    private static readonly RimPixel[] RimPixels = BuildRimPixels();
    private static readonly Geometry Trophy = Geometry.Parse("M 5,2 H 12 V 7 A 3.5,3.5 0 0 1 5,7 Z M 5,3 H 2 V 5 A 3,3 0 0 0 5,8 M 12,3 H 15 V 5 A 3,3 0 0 1 12,8 M 8.5,10.5 V 14 M 5,14 H 12");
    private static readonly Geometry Yes = Geometry.Parse("M 2,8 L 6,12 L 14,4");
    private static readonly Geometry No = Geometry.Parse("M 4,4 L 12,12 M 12,4 L 4,12");
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface TitleFace = new(Regular.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Mono = new("Consolas");
    private readonly WriteableBitmap rim = new(RimWidth, RimHeight, 96 * RimDpiScale, 96 * RimDpiScale, PixelFormats.Pbgra32, null);
    private readonly int[] rimBuffer = new int[RimWidth * RimHeight];
    private readonly Color accent = prompt.RaceType switch
    {
        "街头" => Color.FromRgb(224, 120, 214),
        "越野" => Color.FromRgb(142, 220, 132),
        "泥地" => Color.FromRgb(246, 167, 81),
        "山道" => Color.FromRgb(176, 164, 255),
        "直线" => Color.FromRgb(242, 119, 126),
        _ => Color.FromRgb(72, 172, 246)
    };

    internal static SeasonalFinishSurface Preview() => new(new(
        T("传送升空", "Teleportation"), T("季节锦标赛 · 公路", "Seasonal championship · Road"), "公路", 3, 3, 5))
    { FractionLeft = .68, Elapsed = 2.65, Width = WidthDip, Height = HeightDip };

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
        var ink = State == SeasonalFinishState.Saved ? Silver : State == SeasonalFinishState.Declined ? Ash : accent;
        var background = new LinearGradientBrush(ColorAt("#152734"), ColorAt("#101D29"), 63);
        background.GradientStops.Insert(1, new(ColorAt("#0E1D28"), .64));
        var tint = new RadialGradientBrush(WithAlpha(ink, .12), Colors.Transparent)
        { GradientOrigin = new(1, 0), Center = new(1, 0), RadiusX = .78, RadiusY = 1 };
        dc.DrawRoundedRectangle(background, new Pen(Brush(ColorAt("#2E424F")), 1), Card, 10, 10);
        dc.DrawRoundedRectangle(tint, null, Card, 10, 10);
        PaintEdge(dc, ink);

        DrawGlyph(dc, Trophy, ink, 20, 19);
        DrawText(dc, prompt.EventType, 12, ink, 43, 19, 272);
        DrawText(dc, prompt.Title, 25, Silver, 20, 48, 309, TitleFace);
        if (State == SeasonalFinishState.Asking)
            DrawText(dc, T("游戏内已记为完成？", "Marked complete in the game?"), 13, ColorAt("#B6C9D9"), 20, 84, 308);

        for (var i = 0; i < prompt.Routes; i++)
            dc.DrawRoundedRectangle(Brush(i < prompt.Recognized ? ink : ColorAt("#37505F")), null, new Rect(20 + i * 16, 116, 13, 3), 1.5, 1.5);
        DrawText(dc, T($"已识别 {prompt.Recognized} 场", $"{prompt.Recognized} races identified"),
            12, ColorAt("#91A9BB"), 30 + prompt.Routes * 16, 109, 250);

        if (State == SeasonalFinishState.Asking)
        {
            Answer(dc, 20, true, ink, T("已完成", "Completed"), "F8");
            Answer(dc, 179, false, ink, T("未完成", "Incomplete"), "F9");
        }
        else
        {
            DrawGlyph(dc, State == SeasonalFinishState.Saved ? Yes : No, ink, 20, 148);
            DrawText(dc, State == SeasonalFinishState.Saved ? T("已记录完成", "Completion saved") : T("未记录", "Not recorded"),
                15, ink, 44, 145, 223, TitleFace);
            if (State == SeasonalFinishState.Saved && prompt.Points is { } points)
                DrawText(dc, T($"+{points} 分", $"+{points} pts"), 18, Silver, 239, 143, 91, TitleFace, alignRight: true);
        }
        dc.Pop();
        dc.Pop();
    }

    private void PaintEdge(DrawingContext dc, Color ink)
    {
        if (State != SeasonalFinishState.Asking)
        {
            if (State == SeasonalFinishState.Saved)
            {
                var flash = ReduceMotion ? .6 : .20 + .80 * Math.Max(Pulse(Elapsed, .13, .14), Pulse(Elapsed, .46, .15));
                dc.DrawRoundedRectangle(null, new Pen(Brush(WithAlpha(ink, .29 * flash)), 4.2), Card, 10, 10);
                dc.DrawRoundedRectangle(null, new Pen(Brush(WithAlpha(ink, flash)), 1.85), Card, 10, 10);
                if (!ReduceMotion && flash > .26)
                    dc.DrawRoundedRectangle(Brush(WithAlpha(ink, (flash - .26) * .10)), null, Card, 10, 10);
            }
            else
            {
                var remainingLength = 1 - Smooth(Elapsed / .65);
                foreach (var pixel in RimPixels)
                {
                    var amount = Smooth((remainingLength - pixel.Fraction) * 50);
                    rimBuffer[pixel.Index] = Premultiply(Ash, .68 * pixel.Core * amount);
                }
                DrawRibbon(dc);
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
        foreach (var pixel in RimPixels)
        {
            var relative = travel - pixel.Fraction;
            var distance = relative - Math.Floor(relative);
            var position = distance / fraction;
            var envelope = (1 - separation + separation * Smooth(distance / frontFade) * Smooth((fraction - distance) / rearFade)) * remaining;
            var glint = Math.Min(1, .86 * Pulse(position, .14, .15) + .58 * Pulse(position, secondCrest, .18));
            var alpha = (.54 + .44 * glint) * envelope;
            if (alpha < .003) { rimBuffer[pixel.Index] = 0; continue; }
            var color = Mix(ink, Color.FromRgb(241, 249, 255), .16 + .68 * glint);
            var opacity = 1 - (1 - alpha * pixel.Core) * (1 - .31 * alpha * pixel.Bloom);
            rimBuffer[pixel.Index] = Premultiply(color, opacity);
        }
        DrawRibbon(dc);
    }

    private void DrawRibbon(DrawingContext dc)
    {
        rim.WritePixels(new Int32Rect(0, 0, RimWidth, RimHeight), rimBuffer, RimWidth * 4, 0);
        dc.DrawImage(rim, new Rect(0, 0, WidthDip, HeightDip));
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

    private static RimPixel[] BuildRimPixels()
    {
        const double radius = 10;
        const double arc = Math.PI * radius / 2;
        var horizontal = Card.Width - 2 * radius;
        var vertical = Card.Height - 2 * radius;
        var length = 4 * arc + 2 * (horizontal + vertical);
        var result = new List<RimPixel>();
        for (var row = 0; row < RimHeight; row++)
        for (var col = 0; col < RimWidth; col++)
        {
            var x = (col + .5) / RimDpiScale - WidthDip / 2;
            var y = (row + .5) / RimDpiScale - HeightDip / 2;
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
