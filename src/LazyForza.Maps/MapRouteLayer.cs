using LazyForza.Domain;

namespace LazyForza.Maps;

public sealed record MapRoute(Guid Id, string Name, string? Category, TrackLayoutKind Layout, double LengthMeters,
    IReadOnlyList<MapPoint> Points, MapRect Bounds);

// Projection retains the recorded geometry. It does not align, simplify, snap or close routes on the background image.
public sealed class MapRouteLayer
{
    public string MapId { get; }
    public int Width { get; }
    public int Height { get; }
    public MapAffine WorldToPixel { get; }
    public IReadOnlyList<MapRoute> Routes { get; }
    public int PointCount => Routes.Sum(route => route.Points.Count);
    private MapRouteLayer(MapMetadata map, MapRoute[] routes)
    { MapId = map.Id; Width = map.Width; Height = map.Height; WorldToPixel = map.WorldToPixel; Routes = Array.AsReadOnly(routes); }
    public bool Matches(MapMetadata map) => MapId == map.Id && Width == map.Width && Height == map.Height && WorldToPixel == map.WorldToPixel;
    public static MapRouteLayer Project(MapMetadata map, IEnumerable<TrackTemplate> tracks)
    {
        ArgumentNullException.ThrowIfNull(map); ArgumentNullException.ThrowIfNull(tracks);
        var ids = new HashSet<Guid>(); var result = new List<MapRoute>();
        foreach (var track in tracks)
        {
            if (TrackWorld.IsKnown(map.Id) && track.WorldId != map.Id) continue;
            if (!ids.Add(track.Id) || track.Points.Count < 2 || !double.IsFinite(track.LengthMeters) || track.LengthMeters <= 0)
                throw new InvalidDataException("赛道标识、轨迹或长度无效。");
            var points = track.Points.Select(p => map.WorldToPixel.Transform(p.X, p.Z)).ToArray();
            if (points.Any(p => !p.IsFinite)) throw new InvalidDataException($"赛道“{track.Name}”包含无效坐标。");
            var left = points.Min(p => p.X); var top = points.Min(p => p.Y);
            result.Add(new(track.Id, track.Name, track.Category, track.LayoutKind, track.LengthMeters, Array.AsReadOnly(points),
                new(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top)));
        }
        return new(map, result.ToArray());
    }
    public MapRect? Bounds(Guid? routeId = null)
    {
        var routes = Routes.Where(r => routeId is null || r.Id == routeId).ToArray();
        if (routes.Length == 0) return null;
        var left = routes.Min(r => r.Bounds.X); var top = routes.Min(r => r.Bounds.Y);
        return new(left, top, routes.Max(r => r.Bounds.Right) - left, routes.Max(r => r.Bounds.Bottom) - top);
    }
}
