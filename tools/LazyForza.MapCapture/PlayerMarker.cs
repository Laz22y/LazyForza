using OpenCvSharp;

namespace LazyForza.MapCapture;

/// <summary>A filled marker contour, independent of its shading, heading and screen position.</summary>
public sealed class PlayerMarker : IDisposable
{
    private const int Side = 96;
    private const double NormalRadius = 40;
    private readonly Point[] contour;
    private readonly double radius, area;
    private readonly Mat silhouette;
    private readonly List<(int Angle, Mat Image, int Pixels)> rotations = [];

    public static PixelRect SelectNear(Mat frame, int x, int y)
    {
        using var binary = NeutralBody(frame);
        var margin = Math.Max(6, frame.Width / 320);
        var body = Bodies(binary).Where(b => b.Bounds.Width < frame.Width / 10 && b.Bounds.Height < frame.Height / 5 &&
            x >= b.Bounds.X - margin && x < b.Bounds.Right + margin && y >= b.Bounds.Y - margin && y < b.Bounds.Bottom + margin)
            .MinBy(b => Math.Pow(b.Center.X - x, 2) + Math.Pow(b.Center.Y - y, 2));
        if (body is null) throw new InvalidDataException("这里未找到车辆箭头，请放大预览后点击箭头中间。");
        var pad = Math.Max(4, frame.Width / 480);
        var left = Math.Max(0, body.Bounds.X - pad); var top = Math.Max(0, body.Bounds.Y - pad);
        return new(left, top, Math.Min(frame.Width, body.Bounds.Right + pad) - left,
            Math.Min(frame.Height, body.Bounds.Bottom + pad) - top);
    }

    public PlayerMarker(Mat selected)
    {
        using var binary = NeutralBody(selected);
        var bodies = Bodies(binary).Where(b => b.Radius >= Math.Min(selected.Width, selected.Height) * .18)
            .OrderBy(b => Math.Pow(b.Center.X - selected.Width / 2d, 2) + Math.Pow(b.Center.Y - selected.Height / 2d, 2)).ToArray();
        if (bodies.Length == 0)
            throw new InvalidDataException("选区中没有完整的车辆箭头，请包含箭头及黑色边框。");
        var body = bodies[0];
        contour = body.Contour; radius = body.Radius; area = body.Area;
        silhouette = Normalize(body);
        for (var angle = 0; angle < 360; angle += 5)
        {
            var image = Rotate(angle); rotations.Add((angle, image, Cv2.CountNonZero(image)));
        }
    }

    public PlayerLocation Locate(Mat frame, PixelRect searchArea, CancellationToken token)
    {
        searchArea.Validate(frame.Width, frame.Height);
        using var binary = NeutralBody(frame);
        var matches = new List<PlayerLocation>(); var bestScore = 0d;
        foreach (var candidate in Bodies(binary))
        {
            token.ThrowIfCancellationRequested();
            // Smaller edge indicators must never supply a world-coordinate observation.
            if (!searchArea.Contains(candidate.Bounds.X, candidate.Bounds.Y) ||
                !searchArea.Contains(candidate.Bounds.Right - 1, candidate.Bounds.Bottom - 1) ||
                candidate.Radius < radius * .82 || candidate.Radius > radius * 1.18 ||
                candidate.Area < area * .7 || candidate.Area > area * 1.35 ||
                Cv2.MatchShapes(contour, candidate.Contour, ShapeMatchModes.I1) > .25) continue;
            using var normalized = Normalize(candidate);
            var count = Cv2.CountNonZero(normalized); using var intersection = new Mat();
            double Score(Mat reference, int pixels)
            {
                Cv2.BitwiseAnd(normalized, reference, intersection);
                return 2d * Cv2.CountNonZero(intersection) / (count + pixels);
            }
            var best = rotations.Select(r => (r.Angle, Score: Score(r.Image, r.Pixels))).MaxBy(r => r.Score);
            var score = best.Score;
            for (var offset = -2; offset <= 2; offset++)
            {
                using var rotated = Rotate(best.Angle + offset);
                score = Math.Max(score, Score(rotated, Cv2.CountNonZero(rotated)));
            }
            bestScore = Math.Max(bestScore, score);
            if (score >= .9)
                matches.Add(new(candidate.Bounds, candidate.Center.X, candidate.Center.Y, score));
        }
        var ordered = matches.OrderByDescending(m => m.Score).ToArray();
        if (ordered.Length == 0)
            throw new InvalidDataException($"未能确认采集区域内的车辆箭头（匹配度 {bestScore:F2}），已保留采集数据。");
        if (ordered.Length > 1 && ordered[1].Score >= ordered[0].Score - .015)
            throw new InvalidDataException("存在多个相似车辆箭头，无法确定标定位置。");
        return ordered[0];
    }

    private Mat Rotate(double angle)
    {
        using var matrix = Cv2.GetRotationMatrix2D(new Point2f((Side - 1) / 2f, (Side - 1) / 2f), angle, 1);
        var rotated = new Mat();
        Cv2.WarpAffine(silhouette, rotated, matrix, silhouette.Size(), InterpolationFlags.Nearest);
        return rotated;
    }

    private sealed record Body(Point[] Contour, PixelRect Bounds, Point2f Center, float Radius, double Area);

    private static IEnumerable<Body> Bodies(Mat binary)
    {
        Cv2.FindContours(binary, out Point[][] contours, out HierarchyIndex[] hierarchy, RetrievalModes.CComp, ContourApproximationModes.ApproxSimple);
        for (var i = 0; i < contours.Length; i++)
        {
            // CComp retains foreground components inside closed road loops. Its child
            // contours are holes within a component and must not become marker bodies.
            if (hierarchy[i].Parent >= 0) continue;
            var points = contours[i];
            var bounds = Cv2.BoundingRect(points); var area = Cv2.ContourArea(points);
            // Roads crossing the selection boundary are background, not a complete marker.
            if (bounds.X == 0 || bounds.Y == 0 || bounds.Right == binary.Width || bounds.Bottom == binary.Height ||
                bounds.Width < 12 || bounds.Height < 12 || area < 60 || area < bounds.Width * bounds.Height * .18) continue;
            Cv2.MinEnclosingCircle(points, out Point2f center, out float radius);
            yield return new(points, new(bounds.X, bounds.Y, bounds.Width, bounds.Height), center, radius, area);
        }
    }

    private static Mat Normalize(Body body)
    {
        var image = new Mat(Side, Side, MatType.CV_8UC1, Scalar.Black);
        var points = body.Contour.Select(p => new Point(
            (int)Math.Round((p.X - body.Center.X) * NormalRadius / body.Radius + (Side - 1) / 2d),
            (int)Math.Round((p.Y - body.Center.Y) * NormalRadius / body.Radius + (Side - 1) / 2d))).ToArray();
        // Fill interior shading and hollow regions; only the external silhouette is matched.
        Cv2.FillPoly(image, [points], Scalar.White);
        return image;
    }

    private static unsafe Mat NeutralBody(Mat image)
    {
        var channels = image.Channels();
        if (channels is not (3 or 4)) throw new InvalidDataException("车辆箭头需要彩色截图。");
        var result = new Mat(image.Size(), MatType.CV_8UC1);
        for (var y = 0; y < image.Height; y++)
        {
            var source = (byte*)image.Ptr(y); var target = (byte*)result.Ptr(y);
            for (var x = 0; x < image.Width; x++, source += channels)
            {
                var min = Math.Min(source[0], Math.Min(source[1], source[2]));
                var max = Math.Max(source[0], Math.Max(source[1], source[2]));
                target[x] = min >= 90 && max - min <= 45 ? (byte)255 : (byte)0;
            }
        }
        return result;
    }

    public void Dispose()
    {
        silhouette.Dispose(); foreach (var rotation in rotations) rotation.Image.Dispose();
    }
}
