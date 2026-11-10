using System.Text.Json;

namespace LazyForza.Maps;

public sealed record MapRegionDefinition(string Id, string Name, string EnglishName, MapPoint Label,
    IReadOnlyList<MapPoint> Boundary);

/// <summary>World X/Z outlines for map browsing, independently of map image resolution or encoding.</summary>
public sealed class MapRegionCatalog
{
    public string MapId { get; }
    public string Source { get; }
    public IReadOnlyList<MapRegionDefinition> Regions { get; }
    public MapRegionCatalog(string mapId, string source, IEnumerable<MapRegionDefinition> regions)
    {
        MapId = mapId; Source = source;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        Regions = Array.AsReadOnly(regions.Select(region =>
        {
            var points = region.Boundary.ToArray();
            if (string.IsNullOrWhiteSpace(region.Id) || string.IsNullOrWhiteSpace(region.Name) || !ids.Add(region.Id) ||
                !region.Label.IsFinite || points.Length < 3 || points.Any(p => !p.IsFinite) ||
                Math.Abs(Enumerable.Range(0, points.Length).Sum(i => points[i].X * points[(i + 1) % points.Length].Y -
                    points[(i + 1) % points.Length].X * points[i].Y)) < 1e-6)
                throw new InvalidDataException("区域名称或边界无效。");
            return region with { Boundary = Array.AsReadOnly(points) };
        }).ToArray());
    }
    private static readonly Lazy<MapRegionCatalog> Japan = new(() =>
    {
        using var stream = typeof(MapRegionCatalog).Assembly.GetManifestResourceStream("LazyForza.Maps.Assets.JapanRegions.json")
            ?? throw new InvalidDataException("日本区域数据不存在。");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("formatVersion").GetInt32() != 1 || root.GetProperty("coordinates").GetString() != "world-xz-metres")
            throw new InvalidDataException("区域数据格式不受支持。");
        static MapPoint Point(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble());
        return new(root.GetProperty("mapId").GetString()!, root.GetProperty("source").GetString()!,
            root.GetProperty("regions").EnumerateArray().Select(e => new MapRegionDefinition(e.GetProperty("id").GetString()!,
                e.GetProperty("name").GetString()!, e.GetProperty("englishName").GetString()!, Point(e.GetProperty("label")),
                e.GetProperty("boundary").EnumerateArray().Select(Point).ToArray())));
    });
    public static MapRegionCatalog LoadJapan() => Japan.Value;
}

public sealed record MapRegion(string Id, string Name, string EnglishName, MapPoint Label,
    IReadOnlyList<MapPoint> Boundary, MapRect Bounds)
{
    public bool Contains(MapPoint point)
    {
        if (!point.IsFinite || point.X < Bounds.X || point.X > Bounds.Right || point.Y < Bounds.Y || point.Y > Bounds.Bottom) return false;
        var inside = false;
        for (var i = 0; i < Boundary.Count; i++)
        {
            var a = Boundary[i]; var b = Boundary[(i + 1) % Boundary.Count];
            var dx = b.X - a.X; var dy = b.Y - a.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0 && Math.Abs(dx * (point.Y - a.Y) - dy * (point.X - a.X)) <= length * 1e-6 &&
                point.X >= Math.Min(a.X, b.X) - 1e-6 && point.X <= Math.Max(a.X, b.X) + 1e-6 &&
                point.Y >= Math.Min(a.Y, b.Y) - 1e-6 && point.Y <= Math.Max(a.Y, b.Y) + 1e-6) return true;
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}

public sealed class MapRegionLayer
{
    private readonly MapMetadata map;
    public string Source { get; }
    public IReadOnlyList<MapRegion> Regions { get; }
    private MapRegionLayer(MapMetadata map, string source, MapRegion[] regions)
    { this.map = map; Source = source; Regions = Array.AsReadOnly(regions); }
    public bool Matches(MapMetadata other) => map.Id == other.Id && map.Width == other.Width && map.Height == other.Height && map.WorldToPixel == other.WorldToPixel;
    public static MapRegionLayer Project(MapMetadata map, MapRegionCatalog catalog)
    {
        if (map.Id != catalog.MapId) throw new ArgumentException("区域数据与地图不匹配。");
        return new(map, catalog.Source, catalog.Regions.Select(r =>
        {
            var boundary = r.Boundary.Select(p => map.WorldToPixel.Transform(p.X, p.Y)).ToArray();
            var label = map.WorldToPixel.Transform(r.Label.X, r.Label.Y);
            if (!label.IsFinite || boundary.Any(p => !p.IsFinite)) throw new InvalidDataException("区域坐标转换无效。");
            var left = boundary.Min(p => p.X); var top = boundary.Min(p => p.Y);
            return new MapRegion(r.Id, r.Name, r.EnglishName, label, Array.AsReadOnly(boundary),
                new(left, top, boundary.Max(p => p.X) - left, boundary.Max(p => p.Y) - top));
        }).ToArray());
    }
    public MapRegion? FindAt(MapPoint point) => Regions.FirstOrDefault(r => r.Contains(point));
    public MapRect? Bounds(string? selectedId = null)
    {
        var regions = Regions.Where(r => selectedId is null || r.Id == selectedId).ToArray();
        if (regions.Length == 0) return null;
        var left = regions.Min(r => r.Bounds.X); var top = regions.Min(r => r.Bounds.Y);
        return new(left, top, regions.Max(r => r.Bounds.Right) - left, regions.Max(r => r.Bounds.Bottom) - top);
    }
}
