using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LazyForza.Overlay;

public enum EnrollmentTone { Guidance, Attention, Saved }

public sealed record EnrollmentPrompt(string Category, string Title, string Instruction,
    EnrollmentTone Tone = EnrollmentTone.Guidance);

internal sealed partial class SeasonalFinishSurface
{
    internal static double EnrollmentHeight(EnrollmentPrompt hint) =>
        78 + Math.Ceiling(EnrollmentInstruction(hint.Instruction).Height);
    private static readonly Geometry RouteGlyph = Geometry.Parse(
        "M 5,13 A 2,2 0 1 1 4.99,13 M 5,13 H 12 A 2.5,2.5 0 0 0 12,8 H 5 A 2.5,2.5 0 0 1 5,3 H 11 M 15,3 A 2,2 0 1 1 14.99,3");
    private static readonly Geometry AttentionGlyph = Geometry.Parse("M 8,2 L 15,15 H 1 Z M 8,7 V 10 M 8,12.5 V 12.6");
    private DrawingGroup? enrollmentLayer;

    internal static SeasonalFinishSurface EnrollmentPreview(EnrollmentPrompt prompt) =>
        new(null, enrollment: prompt) { Width = WidthDip, Height = EnrollmentHeight(prompt), Elapsed = 1, FractionLeft = .75 };

    private void DrawEnrollment(DrawingContext dc, EnrollmentPrompt hint)
    {
        var (ink, glyph) = hint.Tone switch
        {
            EnrollmentTone.Attention => (Behind, AttentionGlyph),
            EnrollmentTone.Saved => (Color.FromRgb(107, 237, 187), Yes),
            _ => (TimingInk, RouteGlyph)
        };
        if (enrollmentLayer is null)
        {
            enrollmentLayer = new();
            using (var layer = enrollmentLayer.Open())
            {
                var bounds = new Rect(3, 3, WidthDip - 6, Height - 6);
                var gradient = new LinearGradientBrush(ColorAt("#182B3D"), ColorAt("#0A1521"), 72);
                var glow = new RadialGradientBrush(WithAlpha(ink, .18), WithAlpha(ink, 0))
                { Center = new(1, 0), GradientOrigin = new(1, 0), RadiusX = .75, RadiusY = 1 };
                layer.DrawRoundedRectangle(gradient, null, bounds, 10, 10);
                layer.DrawRoundedRectangle(glow, new Pen(Brush(WithAlpha(ink, .56)), 1), bounds, 10, 10);
                DrawGlyph(layer, glyph, ink, 19, 13);
                Line(layer, hint.Category, 43, 27, 283, 13, ink, strong: true);
                Line(layer, hint.Title, 19, 55, 312, 21, Silver, strong: true, minimum: 16);
                layer.DrawText(EnrollmentInstruction(hint.Instruction), new Point(20, 63));
            }
            enrollmentLayer.Freeze();
        }
        dc.DrawDrawing(enrollmentLayer);
        if (!ReduceMotion)
            dc.DrawRoundedRectangle(Brush(WithAlpha(ink, .68)), null, new Rect(19, Height - 6, 312 * FractionLeft, 2), 1, 1);
    }

    internal static FormattedText EnrollmentInstruction(string text) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Regular, 13.5, Brush(ColorAt("#C5D5E5")), 1)
        { MaxTextWidth = 310, LineHeight = 19, Trimming = TextTrimming.None };
}
