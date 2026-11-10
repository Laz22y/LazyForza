using OpenCvSharp;

namespace LazyForza.MapCapture;

// The road selection point is independent of the larger mouse reticle: off-road
// it remains on the nearest legal road, possibly far from the pointer itself.
internal static class RoadPointer
{
    public static List<PixelRect> Find(Mat image, int screenWidth)
    {
        var scale = Math.Min(1, 1920d / screenWidth);
        using var small = new Mat(); Cv2.Resize(image, small, new Size(), scale, scale, InterpolationFlags.Area);
        using var gray = Vision.Gray(small);
        var unit = screenWidth * scale / 1920d;
        using var contours = new Mat(); Cv2.GaussianBlur(gray, contours, new Size(3, 3), .8);
        // This UI marker has a fixed screen size. A wide radius search lets
        // larger terrain arcs suppress its real centre in Hough's peak selection.
        var circles = Cv2.HoughCircles(contours, HoughModes.Gradient, 1, Math.Max(6, 8 * unit), 80, 20,
            Math.Max(4, (int)(14 * unit)), Math.Max(6, (int)(21 * unit)));
        var result = new List<PixelRect>();
        foreach (var candidate in circles)
        {
            double best = 0, radius = 0; Point center = default;
            var radii = Enumerable.Range(-3, 8).Select(i => candidate.Radius + i * unit)
                .Where(r => r >= 5 * unit && r <= 29 * unit).Distinct().ToArray();
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            foreach (var r in radii)
            {
                var point = new Point((int)Math.Round(candidate.Center.X + dx), (int)Math.Round(candidate.Center.Y + dy));
                var score = Score(gray, point, r);
                if (score > best) { best = score; radius = r; center = point; }
            }
            if (best < .70) continue;
            var margin = (int)Math.Ceiling((radius + 4 * unit) / scale);
            var area = new PixelRect((int)Math.Round(center.X / scale) - margin,
                (int)Math.Round(center.Y / scale) - margin, margin * 2 + 1, margin * 2 + 1);
            if (!result.Any(r => r.Intersects(area))) result.Add(area);
        }
        return result;
    }

    private static double Score(Mat gray, Point center, double radius)
    {
        if (center.X - radius * 1.25 < 0 || center.Y - radius * 1.25 < 0 ||
            center.X + radius * 1.25 >= gray.Width || center.Y + radius * 1.25 >= gray.Height) return 0;
        var good = 0; var bright = 0;
        for (var i = 0; i < 48; i++)
        {
            var a = i * Math.PI / 24;
            byte Sample(double r) => gray.At<byte>((int)Math.Round(center.Y + r * Math.Sin(a)),
                (int)Math.Round(center.X + r * Math.Cos(a)));
            var ring = Math.Max(Sample(radius), Math.Max(Sample(radius - .7), Sample(radius + .7)));
            var core = Sample(radius * .32);
            var gap = Math.Min(Sample(radius * .66), Math.Min(Sample(radius * .56), Sample(radius * .76)));
            if (ring >= 160 && core >= 160) bright++;
            if (ring - gap >= 30 && core - gap >= 25) good++;
        }
        // A roundabout has a terrain-filled centre. A single circle or a white
        // bend must not be removed merely because Hough found an arc there.
        return bright >= 41 ? good / 48d : 0;
    }

    public static void Mask(Mat image, IEnumerable<PixelRect> regions)
    {
        var bounds = new PixelRect(0, 0, image.Width, image.Height);
        foreach (var region in regions)
            if (MapCoverage.Intersection(bounds, region, out var overlap))
                using (var part = new Mat(image, overlap.Cv)) part.SetTo(Scalar.All(0));
    }
}
