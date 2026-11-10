namespace LazyForza.Maps;

/// <summary>Display-only reduction; keeps journey breaks, endpoints and original cumulative distances.</summary>
public static class MapTrailSimplifier
{
    public static IReadOnlyList<MapTrailVertex> Reduce(IReadOnlyList<MapTrailVertex> vertices, double tolerance)
    {
        if (vertices.Count < 3 || tolerance <= 0) return vertices;
        var keep = new bool[vertices.Count]; var from = 0;
        for (var i = 1; i <= vertices.Count; i++)
        {
            if (i < vertices.Count && !vertices[i].StartsFigure) continue;
            keep[from] = keep[i - 1] = true;
            var pending = new Stack<(int From, int To)>(); pending.Push((from, i - 1));
            while (pending.TryPop(out var span))
            {
                var a = vertices[span.From].Point; var b = vertices[span.To].Point;
                var dx = b.X - a.X; var dy = b.Y - a.Y; var length = dx * dx + dy * dy;
                var farthest = -1; var maximum = tolerance * tolerance;
                for (var p = span.From + 1; p < span.To; p++)
                {
                    var point = vertices[p].Point;
                    var t = length == 0 ? 0 : Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1);
                    var x = point.X - a.X - t * dx; var y = point.Y - a.Y - t * dy;
                    var distance = x * x + y * y;
                    if (distance > maximum) { farthest = p; maximum = distance; }
                }
                if (farthest < 0) continue;
                keep[farthest] = true; pending.Push((span.From, farthest)); pending.Push((farthest, span.To));
            }
            from = i;
        }
        return vertices.Where((_, i) => keep[i]).ToArray();
    }
}
