using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed record CursorLocation(double X, double Y, double Radius)
{
    public PixelRect Exclusion(int width)
    {
        var radius = (int)Math.Ceiling(Radius + width * 12d / 1920);
        return new((int)Math.Round(X) - radius, (int)Math.Round(Y) - radius, radius * 2 + 1, radius * 2 + 1);
    }
    public double Distance(CursorLocation other) => Math.Sqrt(Math.Pow(X - other.X, 2) + Math.Pow(Y - other.Y, 2));
}

// Match circular edge normals independently of colour or polarity. Snow and dark
// terrain change the rim's apparent contrast, but not its geometry.
public sealed class MapCursor : IDisposable
{
    public double LastScore { get; private set; }
    public double LastAlternativeScore { get; private set; }
    private double radiusAt1920 = 37;

    public static Point PositionAwayFrom(CaptureProfile profile, PixelRect avoid, PixelRect player, double radius, IReadOnlyList<Point>? tried = null)
        => PositionAwayFrom(profile, [avoid], player, radius, tried);

    internal static Point PositionAwayFrom(CaptureProfile profile, IReadOnlyList<PixelRect> avoid, PixelRect player, double radius, IReadOnlyList<Point>? tried = null)
    {
        var candidates = from fx in new[] { .5, .25, .75 }
                         from fy in new[] { .5, .25, .75 }
                         select new Point(profile.Crop.X + (int)(profile.Crop.Width * fx), profile.Crop.Y + (int)(profile.Crop.Height * fy));
        foreach (var point in candidates)
        {
            if (tried?.Any(p => Math.Abs(p.X - point.X) + Math.Abs(p.Y - point.Y) < 16) == true) continue;
            var area = new CursorLocation(point.X, point.Y, radius).Exclusion(profile.Width);
            if (!avoid.Any(area.Intersects) && !area.Intersects(player) && !area.Intersects(profile.MapGuard)) return point;
        }
        throw new InvalidDataException("未找到可以避开补拍区域和车辆的光标位置，已保留采集数据。");
    }

    public CursorLocation Locate(Mat frame)
    {
        var scale = Math.Min(1, 1920d / frame.Width);
        using var small = new Mat(); Cv2.Resize(frame, small, new Size(), scale, scale, InterpolationFlags.Area);
        using var gray = Vision.Gray(small); Cv2.GaussianBlur(gray, gray, new Size(3, 3), .65);
        var unit = small.Width / 1920d; var radius = (int)Math.Round(radiusAt1920 * unit);
        var edges = OrientedEdges(gray);
        try
        {
            using var best = new Mat(gray.Size(), MatType.CV_32FC1, Scalar.All(0));
            using var visible = new Mat(gray.Size(), MatType.CV_32FC1, Scalar.All(1));
            var primary = new[] { radius, radius - Math.Max(1, (int)Math.Round(2 * unit)), radius + Math.Max(1, (int)Math.Round(2 * unit)) };
            var sizes = primary.Concat(Enumerable.Range(0, 9).Select(i => (int)Math.Round((29 + i * 4) * unit))).Distinct().ToArray();
            var bestRadius = radius; var bestScore = 0d;
            for (var index = 0; index < sizes.Length; index++)
            {
                var r = sizes[index];
                var kernels = CircleKernels(r);
                try
                {
                    using var score = new Mat(gray.Size(), MatType.CV_32FC1, Scalar.All(0));
                    using var support = new Mat(gray.Size(), MatType.CV_32FC1, Scalar.All(0));
                    using var part = new Mat();
                    for (var i = 0; i < 4; i++)
                    {
                        Cv2.Filter2D(edges[i], part, MatType.CV_32FC1, kernels[i], borderType: BorderTypes.Constant);
                        Cv2.Add(score, part, score);
                        Cv2.Filter2D(visible, part, MatType.CV_32FC1, kernels[i], borderType: BorderTypes.Constant);
                        Cv2.Add(support, part, support);
                    }
                    // A short terrain arc at a screen corner must not tie a full
                    // reticle. Retain clipped rings, but weight their smaller support.
                    var fullSupport = kernels.Sum(kernel => Cv2.Sum(kernel).Val0);
                    Cv2.Add(support, Scalar.All(12), support);
                    Cv2.Divide(score, support, score, (fullSupport + 12) / fullSupport);
                    Cv2.Max(best, score, best);
                }
                finally { foreach (var kernel in kernels) kernel.Dispose(); }
                var found = Peak(best, radius);
                if (found.Score > bestScore) { bestScore = found.Score; bestRadius = r; }
                if (found.Score >= .9 && found.Score - found.Alternative >= .07)
                    return Result(found, bestRadius, unit, scale);
                // Reticle size changes with the map zoom. Keep the usual fast
                // path, then look for a larger/smaller ring without relaxing the
                // geometry score or ambiguity threshold.
                if (index == primary.Length - 1 && found.Score >= .72 && found.Score - found.Alternative >= .04)
                    return Result(found, bestRadius, unit, scale);
            }
            var result = Peak(best, radius);
            LastScore = result.Score; LastAlternativeScore = result.Alternative;
            if (result.Score < .72 || result.Score - result.Alternative < .04)
                throw new InvalidDataException("未能识别地图选择光圈，已保留采集数据。");
            return Result(result, bestRadius, unit, scale);
        }
        finally { foreach (var edge in edges) edge.Dispose(); }
    }

    private CursorLocation Result((Point Point, double Score, double Alternative) match, int radius, double unit, double scale)
    {
        LastScore = match.Score; LastAlternativeScore = match.Alternative;
        radiusAt1920 = radius / unit;
        return new(match.Point.X / scale, match.Point.Y / scale, (radius + 6 * unit) / scale);
    }

    private static (Point Point, double Score, double Alternative) Peak(Mat scores, int radius)
    {
        Cv2.MinMaxLoc(scores, out _, out var score, out _, out var position);
        using var other = scores.Clone();
        var left = Math.Max(0, position.X - radius * 2); var top = Math.Max(0, position.Y - radius * 2);
        using (var area = new Mat(other, new Rect(left, top, Math.Min(scores.Width - left, radius * 4 + 1), Math.Min(scores.Height - top, radius * 4 + 1))))
            area.SetTo(Scalar.All(0));
        Cv2.MinMaxLoc(other, out double _, out double alternative);
        return (position, score, alternative);
    }

    private static Mat[] CircleKernels(int radius)
    {
        var kernels = Enumerable.Range(0, 4).Select(_ => new Mat(radius * 2 + 1, radius * 2 + 1, MatType.CV_32FC1, Scalar.All(0))).ToArray();
        for (var i = 0; i < 120; i++)
        {
            if (i % 30 is <= 1 or >= 29) continue;
            var angle = i * Math.PI / 60;
            var x = radius + (int)Math.Round(radius * Math.Cos(angle)); var y = radius + (int)Math.Round(radius * Math.Sin(angle));
            var bin = (int)Math.Round(angle * 4 / Math.PI) & 3;
            kernels[bin].Set(y, x, kernels[bin].At<float>(y, x) + 1);
        }
        return kernels;
    }

    private static unsafe Mat[] OrientedEdges(Mat gray)
    {
        using var canny = new Mat(); Cv2.Canny(gray, canny, 40, 100);
        using var gx = new Mat(); using var gy = new Mat();
        Cv2.Sobel(gray, gx, MatType.CV_32FC1, 1, 0); Cv2.Sobel(gray, gy, MatType.CV_32FC1, 0, 1);
        var result = Enumerable.Range(0, 4).Select(_ => new Mat(gray.Size(), MatType.CV_8UC1, Scalar.All(0))).ToArray();
        for (var y = 0; y < gray.Height; y++)
        {
            var edge = (byte*)canny.Ptr(y); var dx = (float*)gx.Ptr(y); var dy = (float*)gy.Ptr(y);
            for (var x = 0; x < gray.Width; x++)
            {
                if (edge[x] == 0) continue;
                var bin = (int)Math.Round(Math.Atan2(dy[x], dx[x]) * 4 / Math.PI) & 3;
                result[bin].Set(y, x, (byte)1);
            }
        }
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        foreach (var edge in result) Cv2.Dilate(edge, edge, kernel);
        return result;
    }

    public void Dispose() { }
}
