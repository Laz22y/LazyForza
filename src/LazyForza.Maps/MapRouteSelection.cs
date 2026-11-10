namespace LazyForza.Maps;

public static class MapRouteSelection
{
    public static bool Intersects(MapRoute route, MapRegion region)
    {
        if (route.Bounds.Right < region.Bounds.X || route.Bounds.X > region.Bounds.Right ||
            route.Bounds.Bottom < region.Bounds.Y || route.Bounds.Y > region.Bounds.Bottom) return false;
        if (route.Points.Any(region.Contains)) return true;
        for (var i = 1; i < route.Points.Count; i++)
            for (var j = 0; j < region.Boundary.Count; j++)
                if (Crosses(route.Points[i - 1], route.Points[i], region.Boundary[j], region.Boundary[(j + 1) % region.Boundary.Count])) return true;
        return false;
    }
    private static bool Crosses(MapPoint a, MapPoint b, MapPoint c, MapPoint d)
    {
        if (Math.Max(a.X, b.X) < Math.Min(c.X, d.X) || Math.Max(c.X, d.X) < Math.Min(a.X, b.X) ||
            Math.Max(a.Y, b.Y) < Math.Min(c.Y, d.Y) || Math.Max(c.Y, d.Y) < Math.Min(a.Y, b.Y)) return false;
        static double Side(MapPoint p, MapPoint q, MapPoint r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) <= 0 && Side(c, d, a) * Side(c, d, b) <= 0;
    }
    public static Guid? HitTest(MapRouteLayer layer, IReadOnlySet<Guid>? visible, MapPoint point, double radius)
    {
        Guid? found = null; var nearest = radius * radius;
        foreach (var route in layer.Routes)
        {
            if (visible is not null && !visible.Contains(route.Id)) continue;
            if (point.X < route.Bounds.X - radius || point.X > route.Bounds.Right + radius ||
                point.Y < route.Bounds.Y - radius || point.Y > route.Bounds.Bottom + radius) continue;
            for (var i = 1; i < route.Points.Count; i++)
            {
                var a = route.Points[i - 1]; var b = route.Points[i];
                var dx = b.X - a.X; var dy = b.Y - a.Y;
                var t = dx == 0 && dy == 0 ? 0 : Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
                var distance = Math.Pow(point.X - a.X - t * dx, 2) + Math.Pow(point.Y - a.Y - t * dy, 2);
                if (distance < nearest) { nearest = distance; found = route.Id; }
            }
        }
        return found;
    }
}
