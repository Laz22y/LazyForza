using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

internal sealed class MapRegionDrawing
{
    private readonly (MapRegion Region, StreamGeometry Geometry)[] regions;
    private readonly StreamGeometry edges = new();
    private readonly Dictionary<string, (FormattedText Text, Geometry Outline)> labels = [];
    private static readonly Brush BoundaryBrush = Frozen(Color.FromRgb(132, 170, 181));
    private Brush SelectedBrush = Frozen(Color.FromRgb(103, 232, 211));
    private Brush FillBrush = Frozen(Color.FromArgb(24, 103, 232, 211));
    private Color? accent;
    private static readonly Brush ShadowBrush = Frozen(Color.FromArgb(210, 8, 14, 20));
    private Pen? boundaryPen, shadowPen, selectedPen;
    private double penZoom, labelDpi;
    internal void SetAccent(Color color)
    {
        if (color == accent) return;
        accent = color; SelectedBrush = Frozen(color); FillBrush = Frozen(Color.FromArgb(24, color.R, color.G, color.B));
        boundaryPen = null;
    }
    public MapRegionDrawing(MapRegionLayer layer)
    {
        var unique = new HashSet<(MapPoint, MapPoint)>();
        using var lines = edges.Open();
        regions = layer.Regions.Select(region =>
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(Point(region.Boundary[0]), true, true);
                path.PolyLineTo(region.Boundary.Skip(1).Select(Point).ToArray(), true, false);
            }
            geometry.Freeze();
            for (var i = 0; i < region.Boundary.Count; i++)
            {
                var a = region.Boundary[i]; var b = region.Boundary[(i + 1) % region.Boundary.Count];
                var key = a.X < b.X || (a.X == b.X && a.Y <= b.Y) ? (a, b) : (b, a);
                if (!unique.Add(key)) continue;
                lines.BeginFigure(Point(a), false, false); lines.LineTo(Point(b), true, false);
            }
            return (region, geometry);
        }).ToArray();
        lines.Close(); edges.Freeze();
    }
    private static Point Point(MapPoint point) => new(point.X, point.Y);
    private static SolidColorBrush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
    private static Pen Pen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
        if (dashed) pen.DashStyle = new DashStyle([5, 3], 0);
        pen.Freeze(); return pen;
    }
    public void DrawBoundaries(DrawingContext dc, MapViewport viewport, double width, double height, string? selected, bool showAll = true)
    {
        var zoom = viewport.Zoom;
        if (boundaryPen is null || penZoom != zoom)
        {
            penZoom = zoom;
            boundaryPen = Pen(BoundaryBrush, 1.2 / zoom, true);
            shadowPen = Pen(ShadowBrush, 2.8 / zoom);
            selectedPen = Pen(SelectedBrush, 2 / zoom);
        }
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, width / 2 - viewport.Center.X * zoom, height / 2 - viewport.Center.Y * zoom));
        var chosen = regions.FirstOrDefault(p => p.Region.Id == selected);
        if (chosen.Geometry is not null) dc.DrawGeometry(FillBrush, null, chosen.Geometry);
        if (showAll) { dc.DrawGeometry(null, shadowPen, edges); dc.DrawGeometry(null, boundaryPen, edges); }
        if (chosen.Geometry is not null) dc.DrawGeometry(null, selectedPen, chosen.Geometry);
        dc.Pop();
    }
    public void DrawLabels(DrawingContext dc, MapViewport viewport, double width, double height, string? selected, double pixelsPerDip)
    {
        if (labelDpi != pixelsPerDip) { labels.Clear(); labelDpi = pixelsPerDip; }
        var occupied = new List<Rect> { new(12, height - 50, 146, 40) };
        // The chosen region has first claim on space. Other names disappear only when their labels would overlap.
        foreach (var (region, _) in regions.OrderByDescending(p => p.Region.Id == selected))
        {
            var point = viewport.ToScreen(region.Label, width, height);
            if (!labels.TryGetValue(region.Id, out var label))
            {
                var text = new FormattedText(region.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 13, Brushes.White, pixelsPerDip);
                var outline = text.BuildGeometry(new Point(0, 0)); outline.Freeze(); label = (text, outline); labels.Add(region.Id, label);
            }
            var box = new Rect(point.X - label.Text.Width / 2 - 8, point.Y - label.Text.Height / 2 - 4, label.Text.Width + 16, label.Text.Height + 8);
            if (box.X < 3 || box.Y < 3 || box.Right > width - 3 || box.Bottom > height - 3 || occupied.Any(r => r.IntersectsWith(box))) continue;
            dc.DrawRoundedRectangle(ShadowBrush, region.Id == selected ? Pen(SelectedBrush, 1) : null, box, 4, 4);
            dc.PushTransform(new TranslateTransform(box.X + 8, box.Y + 4));
            dc.DrawGeometry(region.Id == selected ? SelectedBrush : Brushes.White, null, label.Outline); dc.Pop();
            box.Inflate(5, 4); occupied.Add(box);
        }
    }
}
