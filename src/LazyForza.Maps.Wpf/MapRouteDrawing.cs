using System.Windows;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

// Frozen native-coordinate paths are reused while the camera moves. Stroke width stays in screen DIPs.
internal sealed class MapRouteDrawing
{
    private readonly (MapRoute Route, StreamGeometry Geometry)[] paths;
    private readonly Dictionary<string, Pen> pens = [];
    private Pen? outline;
    private Pen? hoverOutline, hoverHalo, hoverCore;
    private readonly Dictionary<string, Pen> hoverPens = [];
    private double penZoom;
    public MapRouteDrawing(MapRouteLayer layer)
    {
        paths = layer.Routes.Select(route =>
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new(route.Points[0].X, route.Points[0].Y), false, false);
                context.PolyLineTo(route.Points.Skip(1).Select(p => new Point(p.X, p.Y)).ToArray(), true, false);
            }
            geometry.Freeze(); return (route, geometry);
        }).ToArray();
    }
    public static Color CategoryColor(string? category) => category switch
    {
        "公路" => Color.FromRgb(85, 188, 255), "街头" => Color.FromRgb(181, 145, 255),
        "泥地" => Color.FromRgb(255, 190, 80), "越野" => Color.FromRgb(126, 226, 91),
        "山道" => Color.FromRgb(255, 121, 151), "直线" => Color.FromRgb(249, 239, 106),
        _ => Color.FromRgb(229, 231, 235)
    };
    private static Pen MakePen(Brush brush, double thickness)
    { var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; pen.Freeze(); return pen; }
    public void Draw(DrawingContext dc, MapViewport viewport, double width, double height, Guid? selected, IReadOnlySet<Guid>? visibleIds = null, Guid? highlighted = null)
    {
        var zoom = viewport.Zoom;
        if (outline is null || penZoom != zoom)
        {
            penZoom = zoom; pens.Clear(); hoverPens.Clear(); outline = MakePen(new SolidColorBrush(Color.FromArgb(190, 8, 12, 17)), 4.5 / zoom);
            hoverOutline = MakePen(new SolidColorBrush(Color.FromArgb(240, 8, 12, 17)), 6 / zoom);
            hoverHalo = MakePen(new SolidColorBrush(Color.FromArgb(60, 215, 247, 255)), 10 / zoom);
            hoverCore = MakePen(new SolidColorBrush(Color.FromArgb(210, 245, 254, 255)), 1 / zoom);
            foreach (var category in paths.Select(p => p.Route.Category ?? "").Distinct())
            {
                pens.Add(category, MakePen(new SolidColorBrush(CategoryColor(category)), 2.25 / zoom));
                hoverPens.Add(category, MakePen(new SolidColorBrush(CategoryColor(category)), 3.5 / zoom));
            }
        }
        var visible = viewport.Visible(width, height);
        var candidates = paths.Where(p => (selected is null || p.Route.Id == selected) && (visibleIds is null || visibleIds.Contains(p.Route.Id)) &&
            p.Route.Bounds.Right >= visible.X && p.Route.Bounds.X <= visible.Right && p.Route.Bounds.Bottom >= visible.Y && p.Route.Bounds.Y <= visible.Bottom).ToArray();
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, width / 2 - viewport.Center.X * zoom, height / 2 - viewport.Center.Y * zoom));
        var active = candidates.FirstOrDefault(p => p.Route.Id == highlighted);
        if (active.Route is not null) dc.PushOpacity(.38);
        foreach (var p in candidates) dc.DrawGeometry(null, outline, p.Geometry);
        foreach (var p in candidates) dc.DrawGeometry(null, pens[p.Route.Category ?? ""], p.Geometry);
        if (active.Route is not null)
        {
            dc.Pop();
            dc.DrawGeometry(null, hoverHalo, active.Geometry);
            dc.DrawGeometry(null, hoverOutline, active.Geometry);
            dc.DrawGeometry(null, hoverPens[active.Route.Category ?? ""], active.Geometry);
            dc.DrawGeometry(null, hoverCore, active.Geometry);
        }
        dc.Pop();
    }
}
