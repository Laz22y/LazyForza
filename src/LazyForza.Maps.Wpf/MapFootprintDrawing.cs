using System.Windows;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

public sealed class MapFootprintDrawing
{
    private readonly StreamGeometry geometry = new();
    private DrawingGroup heat = new();
    private DrawingGroup emphasis = new();
    private readonly (MapPoint Point, double Weight)[] cells;
    private readonly bool emphasizeDensity;
    private Color accent = Color.FromRgb(32, 184, 207);
    public MapFootprintDrawing(IEnumerable<IReadOnlyList<MapPoint>> trails, IEnumerable<(MapPoint Point, double Weight)> density, bool emphasizeDensity = false)
    {
        this.emphasizeDensity = emphasizeDensity;
        cells = density.ToArray();
        using (var path = geometry.Open())
            foreach (var trail in trails)
            {
                if (trail.Count < 2) continue;
                path.BeginFigure(new(trail[0].X, trail[0].Y), false, false);
                path.PolyLineTo(trail.Skip(1).Select(p => new Point(p.X, p.Y)).ToArray(), true, false);
            }
        geometry.Freeze();
        BuildDensity();
    }
    private void BuildDensity()
    {
        heat = new(); emphasis = new();
        var peak = Math.Max(1, cells.Select(h => h.Weight).DefaultIfEmpty(1).Max());
        using (var drawing = heat.Open())
            foreach (var cell in cells)
            {
                var strength = Math.Log(1 + cell.Weight) / Math.Log(1 + peak);
                var brush = new RadialGradientBrush(Color.FromArgb((byte)(45 + 185 * strength), accent.R, accent.G, accent.B), Colors.Transparent);
                brush.Freeze(); drawing.DrawEllipse(brush, null, new(cell.Point.X, cell.Point.Y), 230, 230);
            }
        heat.Freeze();
        if (emphasizeDensity)
        {
            using var drawing = emphasis.Open();
            foreach (var cell in cells)
            {
                var strength = Math.Log(1 + cell.Weight) / Math.Log(1 + peak);
                var brush = new RadialGradientBrush(Color.FromArgb((byte)(25 + 100 * strength), accent.R, accent.G, accent.B), Colors.Transparent);
                brush.Freeze(); drawing.DrawEllipse(brush, null, new(cell.Point.X, cell.Point.Y), 160, 160);
            }
        }
        emphasis.Freeze();
    }
    public void Draw(DrawingContext dc, MapViewport viewport, double width, double height, bool heatmap, Color? theme = null)
    {
        if (theme is { } color && color != accent) { accent = color; BuildDensity(); }
        var zoom = viewport.Zoom;
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, width / 2 - viewport.Center.X * zoom, height / 2 - viewport.Center.Y * zoom));
        if (heatmap)
            dc.DrawDrawing(heat);
        else
        {
            dc.DrawDrawing(emphasis);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(100, accent.R, accent.G, accent.B)), 5 / zoom), geometry);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 1.8 / zoom) { LineJoin = PenLineJoin.Round }, geometry);
        }
        dc.Pop();
    }
}
