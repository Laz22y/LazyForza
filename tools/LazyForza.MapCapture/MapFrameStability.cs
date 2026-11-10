using OpenCvSharp;

namespace LazyForza.MapCapture;

internal sealed class MapFrameStability : IDisposable
{
    private Mat? anchor, previous;
    private int consecutive;

    public bool Add(Mat frame)
    {
        var next = Sample(frame);
        var quiet = previous is not null && anchor is not null && Same(previous, next) && Same(anchor, next);
        consecutive = quiet ? consecutive + 1 : 0;
        if (!quiet) { anchor?.Dispose(); anchor = next.Clone(); }
        previous?.Dispose(); previous = next;
        return consecutive >= 5;
    }

    public void Reset()
    { anchor?.Dispose(); previous?.Dispose(); anchor = previous = null; consecutive = 0; }

    // A thin expanding ring is negligible in a full-screen average. Count local
    // pixel changes instead, including effects from off-screen player indicators.
    public static bool Quiet(Mat previous, Mat next)
    {
        using var a = Sample(previous); using var b = Sample(next);
        return Same(a, b);
    }

    private static Mat Sample(Mat frame)
    {
        using var gray = Vision.Gray(frame); var result = new Mat();
        var scale = Math.Min(1, 1920d / gray.Width);
        Cv2.Resize(gray, result, new Size(), scale, scale, InterpolationFlags.Area);
        return result;
    }

    private static bool Same(Mat a, Mat b)
    {
        using var difference = new Mat();
        Cv2.Absdiff(a, b, difference); Cv2.Threshold(difference, difference, 10, 255, ThresholdTypes.Binary);
        return Cv2.CountNonZero(difference) <= Math.Max(12, a.Total() / 100000);
    }

    public void Dispose() => Reset();
}
