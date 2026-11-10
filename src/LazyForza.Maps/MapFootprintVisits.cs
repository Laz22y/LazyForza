using LazyForza.Domain;

namespace LazyForza.Maps;

/// <summary>Region presence from world positions, including paths away from roads.</summary>
public static class MapFootprintVisits
{
    public static IReadOnlyDictionary<string, double> Measure(MapMetadata map, MapRegionLayer regions, IReadOnlyList<FootprintPoint> points)
    {
        var visits = new Dictionary<string, double>();
        FootprintPoint? previous = null; string? previousRegion = null;
        foreach (var point in points)
        {
            if (previous is { } sampled && point.ElapsedMilliseconds - (double)sampled.ElapsedMilliseconds < 1000) continue;
            var region = regions.FindAt(map.WorldToPixel.Transform(point.Position.X, point.Position.Z))?.Id;
            if (previous is { } last && region is not null && region == previousRegion)
            {
                var seconds = (point.ElapsedMilliseconds - (double)last.ElapsedMilliseconds) / 1000;
                if (seconds is > 0 and <= 5 && Math.Max(point.Speed, last.Speed) >= .3)
                    visits[region] = visits.GetValueOrDefault(region) + seconds;
            }
            previous = point; previousRegion = region;
        }
        return visits;
    }
}
