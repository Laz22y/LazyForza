using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed record CoverageLayout(PixelRect Bounds, List<PixelRect> Bands);
public sealed record CoverageCheck(long MissingPixels, List<PixelRect> Gaps);

public static class MapCoverage
{
    // Planned surveys use their explicit footprint, including every corner of a
    // rectangular output. Legacy surveys retain their original horizontal strips.
    // Repair/calibration views must not enlarge the deliverable's footprint.
    public static CoverageLayout Layout(CaptureManifest m)
    {
        if (m.Composite is { } composite)
        { composite.Validate(m); return new(composite.OutputBounds, MapRegions.Subtract([composite.OutputBounds], composite.TransparentRegions)); }
        if (m.SurveyPlan is { } plan)
        {
            plan.Validate(m.Profile);
            var regions = MapRegions.Union(plan.RequiredRegions);
            return new(MapRegions.Bounds(regions), regions);
        }
        var crop = m.Profile.Crop;
        var tiles = (m.FormatVersion >= 3 ? m.Tiles.Where(t => !t.Repair) : m.Tiles).ToArray();
        if (tiles.Length == 0) throw new InvalidDataException("没有已扫描的地图范围。");
        var rects = tiles.Select(t => new PixelRect((int)Math.Round(t.X), (int)Math.Round(t.Y), crop.Width, crop.Height)).ToArray();
        var bounds = new PixelRect(rects.Min(r => r.X), rects.Min(r => r.Y), 1, 1);
        bounds = bounds with { Width = checked(rects.Max(r => r.Right) - bounds.X), Height = checked(rects.Max(r => r.Bottom) - bounds.Y) };
        if ((long)bounds.Width * bounds.Height > m.Profile.MaximumPixels) throw new InvalidDataException("地图尺寸超过当前任务的像素上限。");
        if (m.FormatVersion < 3) return new(bounds, [bounds]);
        var levels = rects.SelectMany(r => new[] { r.Y, r.Bottom }).Distinct().Order().ToArray();
        var bands = new List<PixelRect>();
        for (var i = 0; i < levels.Length - 1; i++)
        {
            var row = rects.Where(r => r.Y <= levels[i] && r.Bottom > levels[i]).ToArray();
            // An entirely skipped interior row must be repaired, never made exterior.
            var left = row.Length == 0 ? bounds.X : row.Min(r => r.X);
            var right = row.Length == 0 ? bounds.Right : row.Max(r => r.Right);
            var band = new PixelRect(left, levels[i], right - left, levels[i + 1] - levels[i]);
            if (bands.Count > 0 && bands[^1].X == left && bands[^1].Right == right)
                bands[^1] = bands[^1] with { Height = bands[^1].Height + band.Height };
            else bands.Add(band);
        }
        return new(bounds, bands);
    }

    public static List<PixelRect>? ImageBands(CaptureManifest m) => m.FormatVersion < 3 ? null
        : (m.CoverageBands ?? throw new InvalidDataException("缺少地图有效范围。"))
            .Select(b => b.Offset(-m.OriginX, -m.OriginY)).ToList();

    public static CoverageCheck Inspect(CaptureSession session, CancellationToken token)
    {
        var m = session.Manifest; var missing = m.Composite?.DetailRegions.ToList() ?? Layout(m).Bands;
        // Decode each original once, instead of once per 128-row output strip.
        // Still inspect its actual alpha pixels, not the cached navigation mask.
        foreach (var tile in m.Tiles)
        {
            token.ThrowIfCancellationRequested();
            using var image = session.Load(tile, false);
            var valid = MapRegions.ValidPixels(image).Select(r => r.Offset((int)Math.Round(tile.X), (int)Math.Round(tile.Y)));
            missing = MapRegions.Subtract(missing, valid);
        }
        return new(MapRegions.Area(missing), missing.OrderByDescending(r => (long)r.Width * r.Height).Take(32).ToList());
    }

    public static bool Intersection(PixelRect a, PixelRect b, out PixelRect result)
    {
        var left = Math.Max(a.X, b.X); var top = Math.Max(a.Y, b.Y);
        result = new(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
        return result.Width > 0 && result.Height > 0;
    }
}
