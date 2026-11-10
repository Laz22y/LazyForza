using OpenCvSharp;

namespace LazyForza.MapCapture;

public static class Vision
{
    public static Mat Gray(Mat image)
    {
        var result = new Mat();
        if (image.Channels() == 1) image.CopyTo(result);
        else Cv2.CvtColor(image, result, image.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        return result;
    }

    // The map is planar and its zoom is locked. Fit translation, and reject zoom/rotation.
    // Returns the origin of 'next' in 'previous' coordinates.
    public static Translation Register(Mat previous, Mat next)
    {
        using var oldGray = Gray(previous); using var newGray = Gray(next);
        var factor = Math.Min(1, 1400d / previous.Width);
        using var a = new Mat(); using var b = new Mat();
        Cv2.Resize(oldGray, a, new Size(), factor, factor, InterpolationFlags.Area);
        Cv2.Resize(newGray, b, new Size(), factor, factor, InterpolationFlags.Area);
        using var orb = ORB.Create(6000);
        using var da = new Mat(); using var db = new Mat();
        using var ma = ValidMask(previous, a.Size()); using var mb = ValidMask(next, b.Size());
        orb.DetectAndCompute(a, ma, out var ka, da);
        orb.DetectAndCompute(b, mb, out var kb, db);
        if (da.Empty() || db.Empty()) throw new InvalidDataException("地图纹理不足，无法确认位移。");
        using var matcher = new BFMatcher(NormTypes.Hamming);
        var pairs = matcher.KnnMatch(db, da, 2)
            .Where(m => m.Length == 2 && m[0].Distance < .72 * m[1].Distance)
            .Select(m => (Old: ka[m[0].TrainIdx].Pt, New: kb[m[0].QueryIdx].Pt)).ToArray();
        if (pairs.Length < 12) throw new InvalidDataException("相邻截图的可靠匹配点不足。");
        var votes = pairs.GroupBy(p => ((int)Math.Round((p.Old.X - p.New.X) / 3), (int)Math.Round((p.Old.Y - p.New.Y) / 3)))
            .OrderByDescending(g => g.Count()).First();
        var vx = votes.Average(p => p.Old.X - p.New.X); var vy = votes.Average(p => p.Old.Y - p.New.Y);
        var good = pairs.Where(p => Math.Abs(p.Old.X - p.New.X - vx) < 4 && Math.Abs(p.Old.Y - p.New.Y - vy) < 4).ToArray();
        if (good.Length < 12 || good.Length < pairs.Length * .45)
            throw new InvalidDataException("截图匹配不一致，已停止以免错拼。");
        var mx = good.Average(p => p.New.X); var my = good.Average(p => p.New.Y);
        var ax = good.Average(p => p.Old.X); var ay = good.Average(p => p.Old.Y);
        double norm = 0, dot = 0, cross = 0;
        foreach (var p in good)
        {
            var x = p.New.X - mx; var y = p.New.Y - my;
            norm += x * x + y * y; dot += x * (p.Old.X - ax) + y * (p.Old.Y - ay);
            cross += x * (p.Old.Y - ay) - y * (p.Old.X - ax);
        }
        if (norm < 10000 || Math.Abs(dot / norm - 1) > .004 || Math.Abs(cross / norm) > .003)
            throw new InvalidDataException("地图缩放、方向或匹配区域发生变化。");
        var dx = Median(good.Select(p => (double)p.Old.X - p.New.X)) / factor;
        var dy = Median(good.Select(p => (double)p.Old.Y - p.New.Y)) / factor;
        // Large steps across dark terrain can leave few ORB corners after the
        // preview downsample. Those corners propose a translation only: sparse
        // proposals need twice as many native patches and a tighter residual.
        var sparse = good.Length < 24;
        var refined = Refine(oldGray, newGray, dx, dy, previous, next, sparse ? 8 : 4, sparse ? .5 : 1.5);
        return new(refined.X, refined.Y, good.Length, refined.Error);
    }

    private static Translation Refine(Mat oldGray, Mat newGray, double dx, double dy, Mat oldColor, Mat newColor,
        int minimumPatches = 4, double maximumError = 1.5)
    {
        var xs = new List<double>(); var ys = new List<double>();
        var strongPatches = 0;
        const int margin = 7;
        using var oldMask = ValidMask(oldColor, oldColor.Size()); using var newMask = ValidMask(newColor, newColor.Size());
        foreach (var block in new[] { 96, 64 })
        {
            // A smaller safe viewport or the player mask may leave only narrow strips
            // of overlap. Keep the same confidence requirement with denser small patches.
            var start = block == 96 ? 80 : 16;
            var stepX = block == 96 ? Math.Max(100, newGray.Width / 6) : Math.Max(64, newGray.Width / 12);
            var stepY = block == 96 ? Math.Max(100, newGray.Height / 5) : Math.Max(64, newGray.Height / 8);
            // Anchor the sampling lattice inside the actual overlap. With a
            // three-quarter-screen step a fixed lattice can miss a narrow strip,
            // particularly when moving up/left or alongside a masked vehicle.
            var firstX = Math.Max(start, (int)Math.Ceiling(margin - dx));
            var firstY = Math.Max(start, (int)Math.Ceiling(margin - dy));
            for (var y = firstY; y + block < newGray.Height; y += stepY)
            for (var x = firstX; x + block < newGray.Width; x += stepX)
            {
                var ox = (int)Math.Round(x + dx) - margin; var oy = (int)Math.Round(y + dy) - margin;
                if (ox < 0 || oy < 0 || ox + block + margin * 2 >= oldGray.Width || oy + block + margin * 2 >= oldGray.Height) continue;
                var source = new Rect(x, y, block, block); var search = new Rect(ox, oy, block + margin * 2, block + margin * 2);
                using var am = new Mat(oldMask, search); using var bm = new Mat(newMask, source);
                if (Cv2.CountNonZero(am) != search.Width * search.Height || Cv2.CountNonZero(bm) != block * block) continue;
                using var template = new Mat(newGray, source); using var area = new Mat(oldGray, search);
                Cv2.MeanStdDev(template, out _, out var std);
                if (std.Val0 < 3) continue;
                using var scores = new Mat(); Cv2.MatchTemplate(area, template, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out var score, out _, out var point);
                if (score < (std.Val0 < 12 ? .97 : .9)) continue;
                if (std.Val0 < 12)
                {
                    // Sea and dark terrain retain precise texture at low contrast.
                    // Require a distinct match, not a flat/periodic correlation peak.
                    var left = Math.Max(0, point.X - 1); var top = Math.Max(0, point.Y - 1);
                    using var peak = new Mat(scores, new Rect(left, top,
                        Math.Min(scores.Width, point.X + 2) - left, Math.Min(scores.Height, point.Y + 2) - top));
                    peak.SetTo(Scalar.All(-1)); Cv2.MinMaxLoc(scores, out double _, out double alternative);
                    if (score - alternative < .01) continue;
                }
                else strongPatches++;
                xs.Add(ox + point.X - x); ys.Add(oy + point.Y - y);
            }
            if (xs.Count >= Math.Max(minimumPatches, strongPatches >= 4 ? 4 : 8)) break;
        }
        if (xs.Count < Math.Max(minimumPatches, strongPatches >= 4 ? 4 : 8)) throw new InvalidDataException("未能确认相邻画面的像素对齐，已保留采集数据。");
        var rx = Median(xs); var ry = Median(ys);
        var error = xs.Zip(ys, (x, y) => Math.Sqrt((x - rx) * (x - rx) + (y - ry) * (y - ry))).Average();
        if (error > maximumError) throw new InvalidDataException("截图之间的像素配准误差过大。");
        return new(rx, ry, xs.Count, error);
    }

    public static void VerifyPlacement(Mat previous, Mat next, double x, double y)
    {
        using var a = Gray(previous); using var b = Gray(next);
        var measured = Refine(a, b, x, y, previous, next);
        if (Math.Abs(measured.X - x) > 1 || Math.Abs(measured.Y - y) > 1)
            throw new InvalidDataException("最终地图的重叠接缝未对齐，已保留原始截图。");
    }

    internal static Translation RegisterNear(Mat previous, Mat next, double x, double y)
    {
        using var a = Gray(previous); using var b = Gray(next);
        return Refine(a, b, x, y, previous, next);
    }

    public static Mat ValidMask(Mat image, Size size)
    {
        using var mask = new Mat(image.Size(), MatType.CV_8UC1, Scalar.White);
        if (image.Channels() == 4) Cv2.ExtractChannel(image, mask, 3);
        var result = new Mat(); Cv2.Resize(mask, result, size, interpolation: InterpolationFlags.Nearest);
        Cv2.Erode(result, result, null, iterations: 2);
        return result;
    }

    public static double Difference(Mat a, Mat b)
    {
        using var ga = Gray(a); using var gb = Gray(b);
        using var sa = new Mat(); using var sb = new Mat();
        Cv2.Resize(ga, sa, new Size(480, 270), interpolation: InterpolationFlags.Area);
        Cv2.Resize(gb, sb, sa.Size(), interpolation: InterpolationFlags.Area);
        return Cv2.Norm(sa, sb, NormTypes.L1) / sa.Total();
    }

    public static bool MatchesAt(Mat frame, PixelRect region, Mat template, double threshold = .94)
    {
        region.Validate(frame.Width, frame.Height);
        using var sample = new Mat(frame, region.Cv); using var a = Gray(sample); using var b = Gray(template);
        if (a.Size() != b.Size()) return false;
        if (MapGuardMatcher.MatchKeys(a, b) is { } keyMatch) return keyMatch;
        // Older/custom regions without several complete keycaps retain their
        // strict template check. Do not broaden this fallback for bright terrain.
        using var actual = new Mat(); using var expected = new Mat();
        Cv2.Threshold(a, actual, 190, 255, ThresholdTypes.Binary);
        Cv2.Threshold(b, expected, 190, 255, ThresholdTypes.Binary);
        using var support = new Mat(); using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
        Cv2.Dilate(expected, support, kernel);
        var count = Cv2.CountNonZero(support);
        if (count < 100) return false;
        using var difference = new Mat(); Cv2.Absdiff(actual, expected, difference); Cv2.BitwiseAnd(difference, support, difference);
        if (1 - Cv2.CountNonZero(difference) / (double)count >= threshold) return true;
        // Individual commands can change or become unavailable at a selected
        // road/location. Require agreement across several independent bar sections.
        var anchors = 0; var matched = 0; var matchedSupport = 0;
        for (var i = 0; i < 6; i++)
        {
            var left = i * support.Width / 6; var right = (i + 1) * support.Width / 6;
            using var part = new Mat(support, new Rect(left, 0, right - left, support.Height));
            using var diff = new Mat(difference, new Rect(left, 0, right - left, support.Height));
            var pixels = Cv2.CountNonZero(part);
            if (pixels < 40) continue;
            anchors++;
            if (1 - Cv2.CountNonZero(diff) / (double)pixels >= threshold)
            { matched++; matchedSupport += pixels; }
        }
        return anchors >= 3 && matched >= Math.Max(3, (int)Math.Ceiling(anchors * .6)) && matchedSupport >= count * .5;
    }

    public static PixelRect? FindTemplate(Mat frame, Mat template, double threshold = .94)
    {
        using var a = Gray(frame); using var b = Gray(template); using var scores = new Mat();
        if (a.Width < b.Width || a.Height < b.Height) return null;
        Cv2.MatchTemplate(a, b, scores, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(scores, out _, out var score, out _, out var point);
        if (!double.IsFinite(score) || score < threshold) return null;
        // A second equally plausible button is not an authorization to click either one.
        var exclusion = new Rect(Math.Max(0, point.X - b.Width / 2), Math.Max(0, point.Y - b.Height / 2), 1, 1);
        exclusion.Width = Math.Min(scores.Width - exclusion.X, b.Width);
        exclusion.Height = Math.Min(scores.Height - exclusion.Y, b.Height);
        using (var excluded = new Mat(scores, exclusion)) excluded.SetTo(Scalar.All(-1));
        Cv2.MinMaxLoc(scores, out double _, out double second);
        return second > threshold ? null : new(point.X, point.Y, b.Width, b.Height);
    }

    public static Mat CropAndMask(Mat frame, PixelRect crop, IEnumerable<PixelRect> masks, double originX, double originY)
    {
        using var source = new Mat(frame, crop.Cv);
        var tile = source.Clone();
        foreach (var mask in masks)
        {
            var x = mask.X - (int)Math.Round(originX); var y = mask.Y - (int)Math.Round(originY);
            var left = Math.Max(0, x); var top = Math.Max(0, y);
            var right = Math.Min(tile.Width, x + mask.Width); var bottom = Math.Min(tile.Height, y + mask.Height);
            if (right > left && bottom > top)
            {
                using var area = new Mat(tile, new Rect(left, top, right - left, bottom - top));
                area.SetTo(Scalar.All(0));
            }
        }
        return tile;
    }

    public static PixelRect PlayerExclusion(PixelRect arrow, int screenWidth)
    {
        // Includes the vehicle card above the arrow and its shadow. Spreading
        // effects outside this area are handled by the temporal quiet-frame gate.
        var scale = screenWidth / 1920d;
        var cx = arrow.X + arrow.Width / 2;
        return new(cx - (int)(235 * scale), arrow.Y - (int)(280 * scale),
            (int)(470 * scale), arrow.Height + (int)(310 * scale));
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }
}
