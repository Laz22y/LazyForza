using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LazyForza.Overlay;

internal sealed partial class HudSurface
{
    private static readonly Brush FormulaWhite = BrushOf(0xF1, 0xF3, 0xF5);
    private static readonly Brush FormulaMuted = BrushOf(0x9A, 0xA4, 0xAF);
    private static readonly Brush FormulaEdge = BrushOf(0xAB, 0xB8, 0xC6, .40);
    private static readonly Brush FormulaRule = BrushOf(0x9A, 0xAC, 0xBD, .30);
    private static readonly Brush FormulaRed = BrushOf(0xF0, 0x45, 0x54);
    private static readonly Brush FormulaGreen = BrushOf(0x3C, 0xE7, 0x90);
    private static readonly Brush FormulaAmber = BrushOf(0xF5, 0xBA, 0x25);
    private static readonly Brush FormulaPurple = BrushOf(0xB7, 0x70, 0xEF);
    private static readonly Brush FormulaTeal = BrushOf(0x4C, 0xE5, 0xCB);
    private static readonly Brush FormulaDim = BrushOf(0x79, 0x89, 0x99, .38);
    private static readonly Brush FormulaInkShadow = BrushOf(0x03, 0x08, 0x0E, .92);
    private static readonly Brush FormulaPanel = FrozenLinearGradient(
        [new(BrushColor(0x19, 0x21, 0x2B), 0), new(BrushColor(0x10, 0x16, 0x1E), .48), new(BrushColor(0x0C, 0x11, 0x17), 1)], new(0, 0), new(0, 1));
    private static readonly Typeface FormulaBold = new(new FontFamily("Bahnschrift"), FontStyles.Oblique, FontWeights.Bold, FontStretches.SemiCondensed);
    private static readonly Typeface FormulaUprightBold = new(new FontFamily("Bahnschrift"), FontStyles.Normal, FontWeights.Bold, FontStretches.SemiCondensed);
    private static readonly Typeface FormulaLabel = new(new FontFamily("Bahnschrift"), FontStyles.Normal, FontWeights.Medium, FontStretches.SemiCondensed);
    private static readonly Typeface FormulaItalicLabel = new(new FontFamily("Bahnschrift"), FontStyles.Oblique, FontWeights.Medium, FontStretches.SemiCondensed);
    private readonly Dictionary<(string Text, bool Strong, bool Italic), Geometry> formulaGlyphs = [];
    private readonly Queue<(string Text, bool Strong, bool Italic)> formulaGlyphOrder = [];

    private void FormulaText(DrawingContext dc, string value, Rect bounds, double size, Brush brush,
        bool strong = true, bool italic = true, TextAlignment alignment = TextAlignment.Center, bool alignBottom = false, bool protect = false)
    {
        if (string.IsNullOrEmpty(value) || bounds.Width <= 0 || bounds.Height <= 0) return;
        var key = (value, strong, italic);
        if (!formulaGlyphs.TryGetValue(key, out var geometry))
        {
            var typeface = ContainsChinese(value) ? ChineseNormalTypeface
                : strong ? italic ? FormulaBold : FormulaUprightBold : italic ? FormulaItalicLabel : FormulaLabel;
            geometry = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                typeface, 100, Brushes.White, 1).BuildGeometry(new Point());
            geometry.Freeze();
            if (formulaGlyphs.Count >= 256) formulaGlyphs.Remove(formulaGlyphOrder.Dequeue());
            formulaGlyphs.Add(key, geometry);
            formulaGlyphOrder.Enqueue(key);
        }
        var ink = geometry.Bounds;
        if (ink.IsEmpty || ink.Width <= 0 || ink.Height <= 0) return;
        var scale = Math.Min(size / 100, Math.Min(bounds.Width / ink.Width, bounds.Height / ink.Height));
        var x = alignment switch
        {
            TextAlignment.Left => bounds.Left,
            TextAlignment.Right => bounds.Right - ink.Width * scale,
            _ => bounds.Left + (bounds.Width - ink.Width * scale) / 2
        };
        var y = alignBottom ? bounds.Bottom - ink.Height * scale : bounds.Top + (bounds.Height - ink.Height * scale) / 2;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, x - ink.Left * scale, y - ink.Top * scale));
        if (protect) dc.DrawGeometry(null, FrozenPen(FormulaInkShadow, 1.1 / scale), geometry);
        dc.DrawGeometry(brush, null, geometry);
        dc.Pop();
    }

    private static Geometry FormulaGeometry(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private static Geometry FrozenRoundedRect(Rect bounds, double radius)
    {
        var geometry = new RectangleGeometry(bounds, radius, radius);
        geometry.Freeze();
        return geometry;
    }

    private static void FormulaLine(DrawingContext dc, double x1, double y1, double x2, double y2, Brush? brush = null, double thickness = 1.1)
        => dc.DrawLine(FrozenPen(brush ?? FormulaRule, thickness), new(x1, y1), new(x2, y2));

    private static Geometry FormulaPolygon(params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], true, true);
            context.PolyLineTo(points.AsSpan(1).ToArray(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Brush FormulaDeltaBrush(double? delta) => delta is < -.0005 ? FormulaGreen : delta is > .0005 ? FormulaAmber : FormulaWhite;
    private static string FormulaDeltaText(double? delta) => delta is double value && double.IsFinite(value)
        ? string.Create(CultureInfo.InvariantCulture, $"{(value < -.0005 ? "−" : value > .0005 ? "+" : "±")}{Math.Abs(value):0.000}") : string.Empty;
}
