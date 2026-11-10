using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class MapArtifactTests
{
    [TestMethod]
    public void RoadPointIsFoundFarFromReticleWithoutRemovingRoundabouts()
    {
        using var image = CaptureTests.Terrain(1280, 720);
        Cv2.Line(image, new(850, 500), new(1100, 200), Scalar.White, 5);
        DrawRoadPoint(image, new(1000, 320));
        Cv2.Circle(image, new(220, 300), 17, Scalar.White, 3);
        NavigationTests.DrawCursor(image, 600, 450);
        var masks = RoadPointer.Find(image, 1920);
        Assert.IsTrue(masks.Any(r => r.Contains(1000, 320)));
        Assert.IsFalse(masks.Any(r => r.Contains(220, 300)), "A terrain-filled circular road must remain map content.");
        RoadPointer.Mask(image, masks);
        Assert.AreEqual((byte)0, image.At<Vec4b>(320, 1000).Item3);
        Assert.AreEqual((byte)255, image.At<Vec4b>(300, 220).Item3);
    }

    internal static void DrawRoadPoint(Mat image, Point point, double scale = 1)
    {
        Cv2.Circle(image, point, (int)Math.Round(17 * scale), new Scalar(210, 210, 210, 255), Math.Max(1, (int)Math.Round(3 * scale)));
        Cv2.Circle(image, point, (int)Math.Round(8 * scale), new Scalar(228, 228, 228, 255), -1);
    }

    [TestMethod]
    public void RoadPointOutsideCropCannotLeavePartOfItsRingInside()
    {
        using var full = CaptureTests.Terrain(1920, 1080);
        DrawRoadPoint(full, new(1005, 400));
        var profile = new CaptureProfile { Width = 1920, Height = 1080, Crop = new(100, 100, 900, 720),
            MapGuard = new(100, 900, 600, 60), CalibrateCoordinates = false };
        using var clean = OverviewMatcher.PrepareDetail(full, profile, new(250, 400, 40, 40));
        Assert.AreEqual((byte)0, clean.At<Vec4b>(300, 899).Item3,
            "Detect on the full screen before cropping: the UI centre can be outside the retained area.");
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void UserScreenshotFindsTheSeparateRoadPoint()
    {
        var path = LocalMapEvidence.PathFor("map-test-evidence", "road-point.png");
        if (!File.Exists(path)) { Assert.Inconclusive("Local user screenshot is not present."); return; }
        using var image = Cv2.ImRead(path, ImreadModes.Unchanged);
        var masks = RoadPointer.Find(image, 3840);
        Assert.IsTrue(masks.Any(r => r.Contains(2547, 903)), "The road point is about 970 pixels away from the masked reticle.");
        Assert.IsTrue(masks.Count <= 2, "Ordinary terrain and bends must not become capture holes.");
    }

    [TestMethod]
    public void LocalPulseCannotHideInTheFullFrameAverage()
    {
        using var before = new Mat(1640, 3432, MatType.CV_8UC4, new Scalar(40, 65, 45, 255));
        using var after = before.Clone();
        // A small part of a spreading effect can enter the image from an
        // off-screen player, while the rest of the map stays perfectly still.
        Cv2.Circle(after, new(1600, -100), 180, new Scalar(80, 105, 85, 255), 2);
        Assert.IsTrue(Vision.Difference(before, after) < .35);
        Assert.IsFalse(MapFrameStability.Quiet(before, after));
        Assert.IsTrue(MapFrameStability.Quiet(before, before));
    }

    [TestMethod]
    public void SlowlyFadingPulseMustStayQuietAcrossTheWholeWindow()
    {
        using var detector = new MapFrameStability();
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, new Scalar(40, 65, 45, 255));
        Assert.IsFalse(detector.Add(frame));
        for (var i = 1; i <= 8; i++)
        {
            Cv2.Circle(frame, new(600, 200), 90, new Scalar(40 + i * 4, 65 + i * 4, 45 + i * 4, 255), 3);
            Assert.IsFalse(detector.Add(frame), "Small adjacent-frame changes still accumulate into a visible effect.");
        }
        var ready = false;
        for (var i = 0; i < 6; i++) ready = detector.Add(frame);
        Assert.IsTrue(ready);
    }

    [TestMethod]
    public void MapCommandsCanChangeWithoutLosingIndependentMapAnchors()
    {
        using var template = CaptureTests.Terrain(600, 60);
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, Scalar.All(50));
        var guard = new PixelRect(20, 650, 600, 60);
        using (var bar = new Mat(frame, guard.Cv)) template.CopyTo(bar);
        using (var changed = new Mat(frame, new Rect(20, 650, 200, 60))) changed.SetTo(Scalar.All(0));
        Assert.IsTrue(Vision.MatchesAt(frame, guard, template));
        using (var missing = new Mat(frame, new Rect(220, 650, 200, 60))) missing.SetTo(Scalar.All(0));
        Assert.IsFalse(Vision.MatchesAt(frame, guard, template));
        frame.SetTo(Scalar.All(50)); Assert.IsFalse(Vision.MatchesAt(frame, guard, template));
    }

    [TestMethod]
    public void SlopeNavigationDoesNotAlternateOpposingCameraMotions()
    {
        var route = new MapNavigationRoute(3432, 1640, 1000, -18100, new(1146, -17901, 1144, 546), 45, preferView: true);
        var left = new NavigationStep(true, -1, 500);
        route.Observe(left, new(-75, 146, 2, 255, 2, 2), 1568, -17483);
        var step = route.Next(1568, -17483);
        Assert.IsFalse(step.Horizontal, "Moving left down the slope would undo the needed upward progress.");
        route.Observe(step, new(144, -279, 2, 316, 0, -2), 1712, -17762);
        // At the nearest reachable point the two known controls both move away
        // from the requested corner. It must leave this approach rather than loop.
        var stopped = false; double x = 1712, y = -17762;
        for (var i = 0; i < 12 && !stopped; i++)
        {
            try
            {
                step = route.Next(x, y);
                var dx = step.Horizontal ? -75d : 144; var dy = step.Horizontal ? 146d : -279;
                x += dx; y += dy;
                route.Observe(step, new(dx, dy, 2, 300), x, y);
            }
            catch (NavigationUnavailableException) { stopped = true; }
        }
        Assert.IsTrue(stopped, "A bounded approach must recognize projected camera motion which cannot reach the corner.");
    }

    [TestMethod]
    public void LegacyFrameKeepsItsOriginalFileButDoesNotCountRoadPointAsCoverage()
    {
        var root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.PointerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var profile = new CaptureProfile { Width = 1920, Height = 1080, Crop = new(100, 100, 1280, 720),
                MapGuard = new(100, 900, 600, 60), CalibrateCoordinates = false };
            var plan = SurveyPlan.Create([new(0, 0, 1280, 720)], new(1, 0, 0), profile, true);
            var session = CaptureSession.Create(root, profile, plan);
            using var image = CaptureTests.Terrain(1280, 720); DrawRoadPoint(image, new(1000, 320));
            var path = Path.Combine(session.DirectoryPath, "frames", "tile-000000.png"); Cv2.ImWrite(path, image);
            var hash = CaptureSession.Hash(path);
            session.Manifest.Tiles.Add(new(0, "tile-000000.png", hash, 0, 0, false, [new(0, 0, 1280, 720)]));
            session.Save();
            var resumed = CaptureSession.Open(session.DirectoryPath);
            var missing = resumed.Manifest.SurveyPlan!.Missing(resumed, false);
            Assert.IsTrue(missing.Any(r => r.Contains(1000, 320)));
            Assert.AreEqual(hash, CaptureSession.Hash(path), "Reading an old frame must not overwrite its source pixels.");
            using var filtered = resumed.Load(resumed.Manifest.Tiles[0]);
            Assert.AreEqual((byte)0, filtered.At<Vec4b>(320, 1000).Item3);
            resumed.Save();
            Assert.IsNotNull(CaptureSession.Open(session.DirectoryPath).Manifest.Tiles[0].RoadPointerExclusions);
        }
        finally { Directory.Delete(root, true); }
    }
}
