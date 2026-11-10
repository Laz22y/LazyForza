using OpenCvSharp;

namespace LazyForza.MapCapture;

// Disjoint horizontal bands support concave outlines, islands and intentional holes.
public static class MapRegions
{
    public static List<PixelRect> Union(IEnumerable<PixelRect> source)
    {
        var rectangles = source.Where(r => r.Width > 0 && r.Height > 0).ToArray();
        var levels = rectangles.SelectMany(r => new[] { r.Y, r.Bottom }).Distinct().Order().ToArray();
        var result = new List<PixelRect>();
        var active = new Dictionary<(int, int), PixelRect>();
        for (var i = 0; i + 1 < levels.Length; i++)
        {
            var spans = rectangles.Where(r => r.Y <= levels[i] && r.Bottom > levels[i]).OrderBy(r => r.X).ToArray();
            var index = 0;
            var next = new Dictionary<(int, int), PixelRect>();
            while (index < spans.Length)
            {
                var left = spans[index].X; var right = spans[index++].Right;
                while (index < spans.Length && spans[index].X <= right) right = Math.Max(right, spans[index++].Right);
                var key = (left, right - left);
                next[key] = active.Remove(key, out var above) && above.Bottom == levels[i]
                    ? above with { Height = above.Height + levels[i + 1] - levels[i] }
                    : new(left, levels[i], right - left, levels[i + 1] - levels[i]);
            }
            result.AddRange(active.Values); active = next;
        }
        result.AddRange(active.Values); return result.OrderBy(r => r.Y).ThenBy(r => r.X).ToList();
    }

    public static List<PixelRect> Subtract(IEnumerable<PixelRect> source, IEnumerable<PixelRect> cuts)
    {
        var remaining = source.ToList();
        foreach (var cut in cuts)
        {
            var next = new List<PixelRect>();
            foreach (var r in remaining)
            {
                if (!MapCoverage.Intersection(r, cut, out var overlap)) { next.Add(r); continue; }
                if (r.Y < overlap.Y) next.Add(new(r.X, r.Y, r.Width, overlap.Y - r.Y));
                if (overlap.Bottom < r.Bottom) next.Add(new(r.X, overlap.Bottom, r.Width, r.Bottom - overlap.Bottom));
                if (r.X < overlap.X) next.Add(new(r.X, overlap.Y, overlap.X - r.X, overlap.Height));
                if (overlap.Right < r.Right) next.Add(new(overlap.Right, overlap.Y, r.Right - overlap.Right, overlap.Height));
            }
            remaining = next;
        }
        return Union(remaining);
    }

    public static long Area(IEnumerable<PixelRect> regions) => regions.Sum(r => (long)r.Width * r.Height);
    public static PixelRect Bounds(IEnumerable<PixelRect> source)
    {
        var r = source.ToArray();
        if (r.Length == 0) throw new InvalidDataException("请先确认采集范围。");
        var x = r.Min(a => a.X); var y = r.Min(a => a.Y);
        return new(x, y, checked(r.Max(a => a.Right) - x), checked(r.Max(a => a.Bottom) - y));
    }

    public static unsafe List<PixelRect> ValidPixels(Mat image)
    {
        if (image.Type() != MatType.CV_8UC4) throw new InvalidDataException("地图需要带透明通道的彩色图片。");
        var active = new Dictionary<(int X, int Width), PixelRect>(); var result = new List<PixelRect>();
        for (var y = 0; y < image.Height; y++)
        {
            var row = (byte*)image.Ptr(y); var next = new Dictionary<(int, int), PixelRect>();
            var x = 0;
            while (x < image.Width)
            {
                while (x < image.Width && row[x * 4 + 3] != 255) x++;
                var start = x;
                while (x < image.Width && row[x * 4 + 3] == 255) x++;
                if (x == start) continue;
                var key = (start, x - start);
                if (active.Remove(key, out var previous)) next[key] = previous with { Height = previous.Height + 1 };
                else next[key] = new(start, y, x - start, 1);
            }
            result.AddRange(active.Values); active = next;
        }
        result.AddRange(active.Values); return result;
    }
}
