namespace LazyForza.Maps;

/// <summary>A display-only convex extent. It never changes recorded positions or coverage statistics.</summary>
public sealed class MapDisplayBoundary
{
    public MapRect Bounds { get; }
    public IReadOnlyList<MapPoint> Polygon { get; }
    private MapDisplayBoundary(MapRect bounds, MapPoint[] polygon) { Bounds = bounds; Polygon = Array.AsReadOnly(polygon); }

    public static MapDisplayBoundary For(MapMetadata map)
    {
        // Both delivered Japan packages use this calibration. The bevel is entirely in the
        // southeast outer sea, ahead of the capture notch at (24796, 27065). Keep land intact.
        var japan = map.Width == 26029 && map.Height == 27987 &&
            Math.Abs(map.WorldToPixel.A - 1.4400026062663216) < 1e-9 &&
            Math.Abs(map.WorldToPixel.C - 15098.702390610997) < .001 &&
            Math.Abs(map.WorldToPixel.E + 1.440001010982561) < 1e-9 &&
            Math.Abs(map.WorldToPixel.F - 13534.37354602923) < .001;
        return japan
            ? new(new(1, 1, 26027, 27985), [new(1, 1), new(26028, 1), new(26028, 25280), new(23322, 27986), new(1, 27986)])
            : new(new(0, 0, map.Width, map.Height), [new(0, 0), new(map.Width, 0), new(map.Width, map.Height), new(0, map.Height)]);
    }

    public bool Contains(MapPoint point)
    {
        if (!point.IsFinite) return false;
        for (var i = 0; i < Polygon.Count; i++)
        {
            var a = Polygon[i]; var b = Polygon[(i + 1) % Polygon.Count];
            if ((b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X) < -1e-6) return false;
        }
        return true;
    }

    public MapPoint ConstrainCenter(MapPoint point, double halfWidth, double halfHeight)
    {
        var x = Math.Min(halfWidth, Bounds.Width / 2); var y = Math.Min(halfHeight, Bounds.Height / 2);
        var left = Bounds.X + x; var right = Bounds.Right - x; var top = Bounds.Y + y; var bottom = Bounds.Bottom - y;
        var boxed = new MapPoint(Math.Clamp(point.X, left, right), Math.Clamp(point.Y, top, bottom));
        // Overview can letterbox on either axis. Do not enlarge/crop the island just to fill it.
        if (halfWidth * 2 >= Bounds.Width || halfHeight * 2 >= Bounds.Height) return boxed;
        List<MapPoint> allowed = [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];
        for (var i = 0; i < Polygon.Count && allowed.Count > 0; i++)
        {
            var a = Polygon[i]; var b = Polygon[(i + 1) % Polygon.Count];
            var nx = b.Y - a.Y; var ny = a.X - b.X;
            var limit = nx * a.X + ny * a.Y - Math.Abs(nx) * halfWidth - Math.Abs(ny) * halfHeight;
            var clipped = new List<MapPoint>();
            for (var j = 0; j < allowed.Count; j++)
            {
                var p = allowed[j]; var q = allowed[(j + 1) % allowed.Count];
                var dp = nx * p.X + ny * p.Y - limit; var dq = nx * q.X + ny * q.Y - limit;
                if (dp <= 1e-8) clipped.Add(p);
                if ((dp <= 0) != (dq <= 0))
                { var t = dp / (dp - dq); clipped.Add(new(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t)); }
            }
            allowed = clipped;
        }
        if (allowed.Count == 0) return boxed;
        if (allowed.Count == 1) return allowed[0];
        var inside = allowed.Count >= 3;
        for (var i = 0; i < allowed.Count; i++)
        {
            var a = allowed[i]; var b = allowed[(i + 1) % allowed.Count];
            if ((b.X - a.X) * (boxed.Y - a.Y) - (b.Y - a.Y) * (boxed.X - a.X) < -1e-6) { inside = false; break; }
        }
        if (inside) return boxed;
        var best = allowed[0]; var distance = double.PositiveInfinity;
        for (var i = 0; i < allowed.Count; i++)
        {
            var a = allowed[i]; var b = allowed[(i + 1) % allowed.Count]; var dx = b.X - a.X; var dy = b.Y - a.Y;
            var t = Math.Clamp(((boxed.X - a.X) * dx + (boxed.Y - a.Y) * dy) / Math.Max(1e-12, dx * dx + dy * dy), 0, 1);
            var candidate = new MapPoint(a.X + t * dx, a.Y + t * dy);
            var d = Math.Pow(candidate.X - boxed.X, 2) + Math.Pow(candidate.Y - boxed.Y, 2);
            if (d < distance) { best = candidate; distance = d; }
        }
        return best;
    }
}
