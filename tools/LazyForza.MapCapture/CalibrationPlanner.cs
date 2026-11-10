using OpenCvSharp;

namespace LazyForza.MapCapture;

public static class CalibrationPlanner
{
    public static List<CalibrationTarget> Plan(CaptureSession session, CancellationToken token)
    {
        var m = session.Manifest; var crop = m.Profile.Crop;
        var candidates = new Dictionary<(int X, int Y), CalibrationTarget>();
        var margin = Math.Max(35, m.Profile.Width / 32);
        // One candidate per world-image cell keeps memory independent of texture density.
        var cell = Math.Max(20, Math.Min(crop.Width, crop.Height) / 20);
        foreach (var tile in m.Tiles.Where(t => !t.Repair))
        {
            token.ThrowIfCancellationRequested(); using var image = session.Load(tile);
            foreach (var point in RoadCandidates(image, m.Profile.Width))
            {
                var x = point.X; var y = point.Y;
                if (x < margin || y < margin || x >= image.Width - margin || y >= image.Height - margin) continue;
                var wx = tile.X + x; var wy = tile.Y + y;
                candidates.TryAdd(((int)Math.Floor(wx / cell), (int)Math.Floor(wy / cell)), new(0, tile.Index, wx, wy, false));
            }
        }
        if (candidates.Count < 9) throw new InvalidDataException("可用于自动标定的道路位置不足。");
        var values = candidates.Values.ToArray(); var left = values.Min(p => p.X); var top = values.Min(p => p.Y);
        var width = values.Max(p => p.X) - left; var height = values.Max(p => p.Y) - top;
        var selected = new List<CalibrationTarget>();
        var fractions = new[] { (.1, .1), (.9, .1), (.1, .9), (.9, .9), (.5, .1), (.5, .9), (.1, .5), (.9, .5), (.5, .5) };
        var spacing = Math.Max(50, Math.Sqrt(width * width + height * height) * .06);
        for (var id = 0; id < fractions.Length; id++)
        {
            var (fx, fy) = fractions[id]; var x = left + fx * width; var y = top + fy * height;
            var candidate = values.Where(c => selected.All(s => Math.Pow(c.X - s.X, 2) + Math.Pow(c.Y - s.Y, 2) >= spacing * spacing))
                .MinBy(c => Math.Pow(c.X - x, 2) + Math.Pow(c.Y - y, 2));
            if (candidate is null) throw new InvalidDataException("无法找到足够分散的标定地点。");
            selected.Add(candidate with { Id = id, Validation = id >= 6 });
        }
        return selected;
    }

    internal static List<Point> RoadCandidates(Mat image, int screenWidth)
    {
        using var white = new Mat();
        Cv2.InRange(image, new Scalar(246, 246, 246, 255), Scalar.All(255), white);
        var length = Math.Max(60, screenWidth / 16);
        var lines = Cv2.HoughLinesP(white, 1, Math.PI / 180, length / 2, length, 2);
        var minimumWidth = Math.Max(2, screenWidth / 768);
        var maximumWidth = Math.Max(8, screenWidth / 128);
        var result = new List<Point>();
        bool IsWhite(double x, double y)
        {
            var ix = (int)Math.Round(x); var iy = (int)Math.Round(y);
            if (ix < 0 || iy < 0 || ix >= image.Width || iy >= image.Height) return false;
            var p = image.At<Vec4b>(iy, ix);
            var lo = Math.Min(p.Item0, Math.Min(p.Item1, p.Item2));
            var hi = Math.Max(p.Item0, Math.Max(p.Item1, p.Item2));
            return p.Item3 == 255 && lo >= 246 && hi - lo <= 1;
        }
        foreach (var line in lines)
        {
            var dx = (double)line.P2.X - line.P1.X; var dy = (double)line.P2.Y - line.P1.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy); dx /= distance; dy /= distance;
            for (var along = length / 2d; along <= distance - length / 2d; along += length / 2d)
            {
                var widths = new List<int>(); var centers = new List<double>();
                var px = line.P1.X + dx * along; var py = line.P1.Y + dy * along;
                for (var sample = -2; sample <= 2; sample++)
                {
                    var sx = px + dx * sample * length / 5d; var sy = py + dy * sample * length / 5d;
                    if (!IsWhite(sx, sy)) break;
                    int left = 0, right = 0;
                    while (left < maximumWidth && IsWhite(sx + dy * (left + 1), sy - dx * (left + 1))) left++;
                    while (right < maximumWidth && IsWhite(sx - dy * (right + 1), sy + dx * (right + 1))) right++;
                    var width = left + right + 1;
                    if (width < minimumWidth || width > maximumWidth) break;
                    widths.Add(width); centers.Add((right - left) / 2d);
                }
                // A road is a long, neutral white stroke of consistent width.
                // Snow fills, foam flecks and bright rooftops do not satisfy this
                // continuity test merely by containing a bright pixel.
                if (widths.Count != 5 || widths.Max() - widths.Min() > Math.Max(2, widths.Average() * .3) ||
                    centers.Max() - centers.Min() > Math.Max(2, widths.Average() * .35)) continue;
                var center = centers[2];
                result.Add(new((int)Math.Round(px - dy * center), (int)Math.Round(py + dx * center)));
            }
        }
        return result;
    }
}
