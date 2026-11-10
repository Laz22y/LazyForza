using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class OverviewDetailTests
{
    private static CaptureProfile Profile(int scale) => new()
    {
        Width = 1280 * scale, Height = 720 * scale,
        Crop = new(96 * scale, 100 * scale, 1088 * scale, 500 * scale),
        MapGuard = new(10 * scale, 660 * scale, 600 * scale, 40 * scale), CalibrateCoordinates = false
    };

    [TestMethod]
    [DataRow(1, false)]
    [DataRow(3, false)]
    [DataRow(1, true)]
    public void UnrecognizedReticleDoesNotPreventTerrainLocation(int scale, bool ambiguous)
    {
        using var world = CaptureTests.Terrain(2400, 1600);
        using var frame = new Mat(world, new Rect(600, 400, 1280, 720)).Clone();
        PlayerMarkerTests.DrawMarker(frame, 640, 370, 35);
        if (ambiguous)
        { NavigationTests.DrawCursor(frame, 400, 300); NavigationTests.DrawCursor(frame, 900, 300); }
        if (scale != 1) Cv2.Resize(frame, frame, new Size(1280 * scale, 720 * scale), interpolation: InterpolationFlags.Nearest);
        var player = PlayerMarker.SelectNear(frame, 640 * scale, 370 * scale);
        var profile = Profile(scale).WithSafeCaptureArea(player);
        using var detector = new MapCursor();
        // This is the former prerequisite for both automatic and landmark location.
        // It still rejects the frame in strict capture paths, but not in preparation.
        Assert.ThrowsExactly<InvalidDataException>(() => detector.Locate(frame));
        using var original = frame.Clone();
        using var detail = OverviewMatcher.PrepareDetail(frame, profile, player);
        var location = OverviewMatcher.Match(world, detail);
        Assert.AreEqual(1d / scale, location.Scale, .002);
        Assert.AreEqual(600 + profile.Crop.X / (double)scale, location.X, 1.5);
        Assert.AreEqual(400 + profile.Crop.Y / (double)scale, location.Y, 1.5);
        Assert.AreEqual(0, Cv2.Norm(original, frame, NormTypes.L1), "Preparing a view must preserve the source screenshot.");
        Assert.AreEqual((byte)0, detail.At<Vec4b>(370 * scale - profile.Crop.Y, 640 * scale - profile.Crop.X).Item3);
    }

    [TestMethod]
    public void RecognizedReticleIsExcludedWithoutChangingViewOrigin()
    {
        using var world = CaptureTests.Terrain(2400, 1600);
        using var frame = new Mat(world, new Rect(600, 400, 1280, 720)).Clone();
        PlayerMarkerTests.DrawMarker(frame, 640, 370, 35); NavigationTests.DrawCursor(frame, 300, 450);
        var player = PlayerMarker.SelectNear(frame, 640, 370); var profile = Profile(1).WithSafeCaptureArea(player);
        using var detail = OverviewMatcher.PrepareDetail(frame, profile, player);
        Assert.AreEqual(profile.Crop.Width, detail.Width); Assert.AreEqual(profile.Crop.Height, detail.Height);
        Assert.AreEqual((byte)0, detail.At<Vec4b>(450 - profile.Crop.Y, 300 + 25 - profile.Crop.X).Item3);
        var location = OverviewMatcher.Match(world, detail);
        Assert.AreEqual(1, location.Scale, .002);
        Assert.AreEqual(600 + profile.Crop.X, location.X, 1); Assert.AreEqual(400 + profile.Crop.Y, location.Y, 1);
    }

    [TestMethod]
    public void CursorAndPlayerAloneCannotSupplyAnAutomaticLocation()
    {
        using var world = CaptureTests.Terrain(2400, 1600);
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, new Scalar(30, 80, 40, 255));
        PlayerMarkerTests.DrawMarker(frame, 640, 370, 35); NavigationTests.DrawCursor(frame, 300, 450);
        var player = PlayerMarker.SelectNear(frame, 640, 370);
        using var detail = OverviewMatcher.PrepareDetail(frame, Profile(1).WithSafeCaptureArea(player), player);
        var error = Assert.ThrowsExactly<InvalidDataException>(() => OverviewMatcher.Match(world, detail));
        StringAssert.Contains(error.Message, "自动定位");
    }
}
