using OpenCvSharp;

namespace LazyForza.MapCapture;

internal static class MapGuardMatcher
{
    // Keyboard keycaps have opaque white interiors and black borders. The
    // captions and the surrounding translucent panels depend on the terrain.
    public static bool? MatchKeys(Mat actualGray, Mat templateGray)
    {
        var keys = FindKeys(templateGray);
        if (keys.Count < 3) return null;
        var matched = 0;
        using var difference = new Mat();
        foreach (var key in keys)
        {
            using var expected = new Mat(templateGray, key);
            using var actual = new Mat(actualGray, key);
            Cv2.Absdiff(expected, actual, difference);
            Cv2.Threshold(difference, difference, 16, 255, ThresholdTypes.Binary);
            if (Cv2.CountNonZero(difference) <= key.Width * key.Height * .03) matched++;
        }
        return matched >= Math.Max(3, (keys.Count * 2 + 2) / 3);
    }

    internal static List<Rect> FindKeys(Mat gray)
    {
        using var white = new Mat(); Cv2.Threshold(gray, white, 225, 255, ThresholdTypes.Binary);
        Cv2.FindContours(white, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var keys = new List<Rect>();
        foreach (var contour in contours)
        {
            var r = Cv2.BoundingRect(contour);
            var rim = Math.Max(1, (int)Math.Round(r.Height * .075));
            if (r.Height < Math.Max(10, gray.Height * .2) || r.Height > gray.Height * .75 ||
                r.Width < r.Height || r.Width > r.Height * 8 ||
                r.X <= rim || r.Y <= rim || r.Right + rim >= gray.Width || r.Bottom + rim >= gray.Height ||
                Cv2.ContourArea(contour) < r.Width * r.Height * .65) continue;
            var dark = 0; var total = 0; var corner = Math.Max(2, r.Height / 8);
            void Count(int x, int y) { total++; if (gray.At<byte>(y, x) < 40) dark++; }
            for (var x = r.X + corner; x < r.Right - corner; x++)
            { Count(x, r.Y - rim); Count(x, r.Bottom + rim - 1); }
            for (var y = r.Y + corner; y < r.Bottom - corner; y++)
            { Count(r.X - rim, y); Count(r.Right + rim - 1, y); }
            // At small sizes some rim samples mix black and white through
            // antialiasing. The opaque interior still uses the strict pixel check.
            if (total == 0 || dark < total * (r.Height < 20 ? .7 : .9)) continue;
            // Keep the letters, but exclude the rounded corners and antialiased
            // outside edge where the underlying terrain can affect pixels.
            keys.Add(new(r.X + rim, r.Y + rim, r.Width - rim * 2, r.Height - rim * 2));
        }
        return keys;
    }
}
