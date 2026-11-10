using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class PlayerMarkerTests
{
    internal static void DrawMarker(Mat frame, int x, int y, double angle, double scale = 1, bool hollow = false)
    {
        var outline = new[] { new Point(-32, 24), new Point(0, -36), new Point(32, 24), new Point(0, 12) };
        Point Transform(Point p)
        {
            var a = angle * Math.PI / 180;
            return new((int)Math.Round(x + scale * (p.X * Math.Cos(a) - p.Y * Math.Sin(a))),
                (int)Math.Round(y + scale * (p.X * Math.Sin(a) + p.Y * Math.Cos(a))));
        }
        var points = outline.Select(Transform).ToArray();
        Cv2.FillPoly(frame, [points], new Scalar(175, 175, 175, 255));
        Cv2.FillPoly(frame, [new[] { Transform(new(-32, 24)), Transform(new(0, -36)), Transform(new(0, 12)) }], new Scalar(218, 218, 218, 255));
        if (hollow) Cv2.FillPoly(frame, [outline.Select(p => Transform(new((int)(p.X * .65), (int)(p.Y * .65)))).ToArray()], new Scalar(30, 30, 30, 255));
        Cv2.Polylines(frame, [points], true, new Scalar(0, 0, 0, 255), Math.Max(1, (int)(4 * scale)));
    }

    private static Mat Template(bool hollow = false)
    {
        var template = new Mat(100, 100, MatType.CV_8UC4, new Scalar(30, 75, 30, 255));
        DrawMarker(template, 50, 50, 0, hollow: hollow); return template;
    }

    [DataTestMethod]
    [DataRow(37, 250, 220, false)]
    [DataRow(143, 950, 480, false)]
    [DataRow(271, 400, 500, false)]
    [DataRow(77, 920, 220, true)]
    public void ShadedOrHollowMarkerIsLocatedAfterRotationAndTranslation(int angle, int x, int y, bool hollow)
    {
        using var template = Template(hollow); using var marker = new PlayerMarker(template);
        using var frame = CaptureTests.Terrain(1280, 720);
        DrawMarker(frame, x, y, angle, hollow: hollow);
        DrawMarker(frame, 40, 340, 193, .45); // Off-screen indicator.
        var location = marker.Locate(frame, new(100, 100, 1080, 520), default);
        // Circumcenter lies slightly above the drawing origin and rotates with the shape.
        var a = angle * Math.PI / 180; const double localY = 2;
        Assert.AreEqual(x - localY * Math.Sin(a), location.X, 2);
        Assert.AreEqual(y + localY * Math.Cos(a), location.Y, 2);
        Assert.IsTrue(location.Score >= .9);
    }

    [TestMethod]
    public void EdgeIndicatorsCannotBecomeCalibrationPoints()
    {
        using var template = Template(); using var marker = new PlayerMarker(template);
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, new Scalar(30, 75, 30, 255));
        DrawMarker(frame, 45, 350, 90); DrawMarker(frame, 600, 350, 180, .45);
        Assert.ThrowsExactly<InvalidDataException>(() => marker.Locate(frame, new(100, 100, 1080, 520), default));
    }

    [TestMethod]
    public void TwoIdenticalMarkersAreAmbiguous()
    {
        using var template = Template(); using var marker = new PlayerMarker(template);
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, new Scalar(30, 75, 30, 255));
        DrawMarker(frame, 320, 350, 0); DrawMarker(frame, 900, 350, 0);
        var error = Assert.ThrowsExactly<InvalidDataException>(() => marker.Locate(frame, new(100, 100, 1080, 520), default));
        StringAssert.Contains(error.Message, "多个");
    }

    [TestMethod]
    public void IncompleteSelectionIsRejectedBeforeCapture()
    {
        using var empty = new Mat(100, 100, MatType.CV_8UC4, new Scalar(30, 75, 30, 255));
        Cv2.Line(empty, new(0, 50), new(99, 50), Scalar.White, 5);
        Assert.ThrowsExactly<InvalidDataException>(() => new PlayerMarker(empty));
    }

    [TestMethod]
    public void CaptureCropExcludesIndicatorsAlongAllFourEdgesAt4k()
    {
        var requested = new CaptureProfile { Crop = new(5, 168, 3835, 1784) };
        var safe = requested.WithSafeCaptureArea(new(1800, 900, 109, 89));
        Assert.AreEqual(new PixelRect(192, 192, 3456, 1760), safe.Crop);
        Assert.AreEqual(safe, safe.WithSafeCaptureArea(new(1800, 900, 109, 89)));
        using var frame = new Mat(2160, 3840, MatType.CV_8UC4, new Scalar(30, 75, 30, 255));
        using var original = frame.Clone();
        DrawMarker(frame, 80, 1000, 0); DrawMarker(frame, 3750, 1100, 77);
        DrawMarker(frame, 1900, 80, 145); DrawMarker(frame, 1800, 2080, 270);
        using var captured = Vision.CropAndMask(frame, safe.Crop, [], 0, 0);
        using var expected = new Mat(original, safe.Crop.Cv);
        Assert.AreEqual(0, Cv2.Norm(expected, captured));
    }
}
