using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class NavigationTests
{
    [TestMethod]
    public void VisibleHorizontalTargetDoesNotCauseReversalsWhileVerticalGapRemains()
    {
        var route = new MapNavigationRoute(1088, 524, -39, 480, new(505, 995, 1, 1), 38);
        var step = route.Next(-24, 465);
        Assert.IsFalse(step.Horizontal); Assert.AreEqual(1, step.Sign);
        Assert.IsTrue(step.Pixels >= 70, "Crossing the viewport must not be reduced to tiny corrective pulses.");
        Assert.IsTrue(route.Arrived(-24, 480));
    }

    [TestMethod]
    public void BlockedVerticalApproachUsesSidewaysMotionThenReturnsToTheGap()
    {
        var route = new MapNavigationRoute(1088, 524, -20, 411, new(505, 934, 1, 1), 38);
        for (var i = 0; i < 3; i++)
        {
            var step = route.Next(-24, 406); Assert.IsFalse(step.Horizontal);
            route.Observe(step, new(0, 0, 0, 220), -24, 406);
        }
        var side = route.Next(-24, 406); Assert.IsTrue(side.Horizontal); Assert.AreEqual(1, side.Sign);
        route.Observe(side, new(0, 0, 220, 220, 220, 0), -24, 406);
        Assert.IsTrue(route.Next(-24, 406).Sideways, "Cursor transit is not a completed camera sidestep.");
        route.Observe(side, new(100, 0, 0, 220), 76, 406);
        var down = route.Next(76, 406); Assert.IsFalse(down.Horizontal); Assert.AreEqual(1, down.Sign);
        Assert.IsTrue(route.Arrived(76, 420));
    }

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void SurveyMovesToABroadViewAndAcceptsAVisibleTargetAtTheActualLimit()
    {
        var target = new PixelRect(967, 1640, 1144, 380);
        var route = new MapNavigationRoute(3432, 1640, -177, 1010, target, 32, preferView: true);
        Assert.IsFalse(route.Arrived(0, 400), "Barely exposing one cell must not end a broad survey movement.");
        var step = route.Next(0, 0); Assert.IsFalse(step.Horizontal); Assert.IsTrue(step.Pixels >= 900);
        for (var i = 0; i < 3; i++) route.Observe(route.Next(0, 400), new(0, 0, 0, 300), 0, 400);
        Assert.IsTrue(route.Arrived(0, 400), "A proven camera limit must not cause a loop when the target is visible.");
    }

    [TestMethod]
    public void KnownCursorTransitIsIncludedInTheNextPanPulse()
    {
        var timing = new PanTiming(220);
        timing.Observe("S", new(540, 540, 0, 300), false, 1, 1510);
        timing.CursorRepositioned();
        var shortPulse = timing.Duration("S", 900, 984, 1510, 1);
        var transitPulse = timing.Duration("S", 900, 984, 650, 1);
        Assert.IsTrue(transitPulse > shortPulse);
        Assert.IsTrue(transitPulse <= 1200);
        Assert.IsTrue(timing.Duration("S", 100, 984, 1510, 1) < 100, "A nearby target still bounds camera travel.");
    }

    [TestMethod]
    public void FastSettlingCheckStillMeasuresSlowNativePixelMovement()
    {
        using var world = CaptureTests.Terrain(1500, 900);
        using var before = new Mat(world, new Rect(0, 0, 1280, 720));
        using var after = new Mat(world, new Rect(1, 0, 1280, 720));
        Assert.AreEqual(1, Vision.RegisterNear(before, after, 0, 0).X, .01);
        Assert.AreEqual(0, Vision.RegisterNear(before, before, 0, 0).X, .01);
    }

    [TestMethod]
    public void FourKHorizontalSweepUsesItsMeasuredOverlapBudget()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(840, 0, 0, 600), true, 1, 2350);
        var duration = timing.Duration("D", 2059, 2059, 2350, 1);
        Assert.IsTrue(duration > 1000, "A 4K horizontal view should not be split into multiple 600 ms photographic stops.");
        Assert.IsTrue(duration * 1.4 < 2059, "The learned speed and overlap still bound the camera travel.");
    }

    [TestMethod]
    public void CursorTravelAndPerpendicularCameraMovementDoNotCertifyBoundary()
    {
        var edge = new EdgeObservation();
        for (var i = 0; i < 10; i++) Assert.IsFalse(edge.Add(new(0, 0, 150, 600)));
        Assert.IsFalse(edge.Add(new(0, -266, 0, 600)));
        Assert.IsFalse(edge.Add(new(0, 0, 0, 600)));
        Assert.IsFalse(edge.Add(new(0, 0, 0, 600)));
        Assert.IsTrue(edge.Add(new(0, 0, 0, 600)));
        Assert.IsFalse(edge.Add(new(5, -374, 0, 600)));
    }

    [TestMethod]
    public void TimingDoesNotTreatBoundaryClippingAsSlowCamera()
    {
        var timing = new PanTiming(220);
        timing.Observe("A", new(-400, 0, 0, 600), true, -1);
        var normal = timing.Duration("A", 200);
        timing.Observe("A", new(-5, -20, 0, 600), true, -1);
        Assert.AreEqual(normal, timing.Duration("A", 200));
        Assert.AreEqual(220, timing.Duration("D", 200));
        timing.Observe("D", new(0, 0, 100, 220), true, 1);
        Assert.IsTrue(timing.Duration("D", 200) >= 220);
    }

    [TestMethod]
    public void CursorOnlyMovementBoundsTheFirstCameraStepAfterReversal()
    {
        var timing = new PanTiming(220);
        timing.Observe("S", new(0, 0, 220, 220, 0, 220), false, 1);
        timing.Observe("S", new(0, 60, 540, 600, 0, 540), false, 1);
        Assert.IsTrue(timing.Duration("S", 314, 314) <= 262,
            "The first clipped displacement must not allow a 600-pixel step in a 524-pixel crop.");
    }

    [TestMethod]
    public void CameraRecenteringIsNotMistakenForFastPanning()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(1820, 0, 1600, 220, -1600, 0), true, 1);
        Assert.IsTrue(timing.Duration("D", 500, 600) > 400);
    }

    [TestMethod]
    public void NearbyDestinationBoundsPulsesAfterCursorTransitAndReversal()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(420, 0, 0, 300), true, 1);
        timing.Observe("A", new(0, 0, 308, 220, -308, 0), true, -1);
        timing.Observe("A", new(0, 0, 308, 220, -308, 0), true, -1);
        var pulse = timing.Duration("A", 80, 650);
        Assert.IsTrue(pulse <= 60, "Camera start after cursor transit must not use the accumulated long hold.");
        Assert.IsTrue(timing.Duration("D", 80, 650) <= 60, "A reversal must obey the same distance bound.");
        // A 60 ms minimum pulse at 1.4 px/ms crosses 84 px. Every target inside
        // that interval has a reachable side within the navigation tolerance.
        for (var target = 0; target <= 84; target++)
            Assert.IsTrue(Math.Min(target, 84 - target) <= timing.PositionTolerance);
    }

    [TestMethod]
    public void FinalPlacementChecksPixelsRatherThanOnlyGraphConsistency()
    {
        using var world = CaptureTests.Terrain(1500, 900);
        using var a = new Mat(world, new Rect(0, 0, 1000, 600));
        using var b = new Mat(world, new Rect(300, 200, 1000, 600));
        Vision.VerifyPlacement(a, b, 300, 200);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(a, b, 304, 200));
    }

    internal static void DrawCursor(Mat image, int x, int y, double radius = 37)
    {
        var scale = image.Width / 1920d; var r = (int)Math.Round(radius * scale);
        Cv2.Circle(image, new(x, y), r + (int)(3 * scale), new Scalar(15, 18, 20, 255), Math.Max(1, (int)(4 * scale)));
        Cv2.Circle(image, new(x, y), r, new Scalar(210, 205, 200, 255), Math.Max(2, (int)(3 * scale)));
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            Cv2.Line(image, new(x + dx * r, y + dy * r), new(x + dx * (r + (int)(6 * scale)), y + dy * (r + (int)(6 * scale))),
                new Scalar(210, 205, 200, 255), Math.Max(2, (int)(3 * scale)));
    }

    [TestMethod]
    public void ReticleDetectionFollowsScreenPositionAndExcludesItsEntireRim()
    {
        using var detector = new MapCursor();
        foreach (var (x, y) in new[] { (1248, 360), (640, 300), (60, 100) })
        {
            using var frame = CaptureTests.Terrain(1280, 720); DrawCursor(frame, x, y);
            var actual = detector.Locate(frame);
            Assert.AreEqual(x, actual.X, 3); Assert.AreEqual(y, actual.Y, 3);
            Assert.IsTrue(actual.Exclusion(1280).Contains(x + 29, y));
        }
    }

    [DataTestMethod]
    [DataRow(12, 12, false)]
    [DataRow(1268, 708, false)]
    [DataRow(640, 300, true)]
    public void ReticleDetectionAcceptsScreenClippingAndReversedContrast(int x, int y, bool light)
    {
        using var detector = new MapCursor();
        using var frame = new Mat(720, 1280, MatType.CV_8UC4, light ? new Scalar(235, 235, 235, 255) : new Scalar(20, 20, 20, 255));
        DrawCursor(frame, x, y);
        if (light) Cv2.Circle(frame, new(x, y), 25, new Scalar(30, 30, 30, 255), 3);
        var actual = detector.Locate(frame);
        Assert.AreEqual(x, actual.X, 3); Assert.AreEqual(y, actual.Y, 3);
    }

    [TestMethod]
    public void TerrainWithoutReticleAndTwoEquivalentReticlesAreRejected()
    {
        using var detector = new MapCursor(); using var frame = CaptureTests.Terrain(1280, 720);
        Assert.ThrowsExactly<InvalidDataException>(() => detector.Locate(frame));
        DrawCursor(frame, 400, 300); DrawCursor(frame, 900, 300);
        Assert.ThrowsExactly<InvalidDataException>(() => detector.Locate(frame));
    }

    [DataTestMethod]
    [DataRow(1280, 720, 1248, 360)]
    [DataRow(3840, 2160, 3744, 1080)]
    public void ReticleSizeCanGrowAfterZoomAndItsClippedRimRemainsExcluded(int width, int height, int x, int y)
    {
        using var detector = new MapCursor();
        foreach (var radius in new[] { 37d, 54, 37 })
        {
            using var frame = CaptureTests.Terrain(width, height); DrawCursor(frame, x, y, radius);
            var actual = detector.Locate(frame);
            Assert.AreEqual(x, actual.X, 4); Assert.AreEqual(y, actual.Y, 4);
            Assert.IsTrue(actual.Exclusion(width).Contains(x - (int)Math.Ceiling(radius * width / 1920), y));
        }
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedFh6RestoredZoomKeepsNativePixelsAndRecognizesLargerReticle()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", "zoom-check-20261106");
        if (!File.Exists(Path.Combine(path, "diagnostic.png"))) { Assert.Inconclusive("Local FH6 evidence is not present."); return; }
        using var frame = Cv2.ImRead(Path.Combine(path, "diagnostic.png"), ImreadModes.Unchanged);
        using var detector = new MapCursor(); var location = detector.Locate(frame);
        Assert.AreEqual(3744, location.X, 4); Assert.AreEqual(1080, location.Y, 4);
        Assert.IsTrue(location.Radius >= 105, "The enlarged rim must be included in the capture mask.");
        using var template = Cv2.ImRead(Path.Combine(path, "player-template.png"), ImreadModes.Unchanged);
        using var marker = new PlayerMarker(template);
        var player = marker.Locate(frame, new(204, 240, 3432, 1640), default);
        Assert.IsTrue(player.Score >= .9, "The original high-zoom arrow template must recognize the reopened map after scale restoration.");
        using var reference = Cv2.ImRead(Path.Combine(path, "frames", "tile-000000.png"), ImreadModes.Unchanged);
        using var current = new Mat(frame, new Rect(204, 240, 3432, 1640));
        var measured = MapZoom.Measure(reference, current);
        Assert.AreEqual(1, measured.Scale, .002);
        var shift = Vision.Register(reference, current);
        Assert.IsTrue(shift.Inliers >= 24, "Restored map imagery must pass the native-pixel registration, not just a scale estimate.");
    }

    [DataTestMethod]
    [DataRow(0, 180, 40, 40)]
    [DataRow(1280, 180, 1240, 40)]
    public void FullReticleAtMapCornerIsNotConfusedWithPartialTerrainArcs(int cameraX, int cameraY, int cursorX, int cursorY)
    {
        using var world = CaptureTests.Terrain(2560, 1500);
        using var frame = new Mat(world, new Rect(cameraX, cameraY, 1280, 720)).Clone();
        DrawCursor(frame, cursorX, cursorY); using var detector = new MapCursor();
        CursorLocation actual;
        try { actual = detector.Locate(frame); }
        catch (InvalidDataException)
        { Assert.Fail($"Corner ({cameraX},{cameraY}): score={detector.LastScore:F3}, alternative={detector.LastAlternativeScore:F3}"); return; }
        Assert.AreEqual(cursorX, actual.X, 3); Assert.AreEqual(cursorY, actual.Y, 3);
    }

    [TestMethod]
    public void ReticleRemainsDistinctAcrossTerrainAndAllFourCameraCorners()
    {
        using var world = CaptureTests.Terrain(2560, 1500); using var detector = new MapCursor();
        foreach (var cameraX in new[] { 0, 315, 950, 1280 })
        foreach (var cameraY in new[] { 0, 180, 600, 780 })
        foreach (var (cursorX, cursorY) in new[] { (40, 40), (1240, 40), (40, 640), (1240, 640) })
        {
            using var frame = new Mat(world, new Rect(cameraX, cameraY, 1280, 720)).Clone();
            DrawCursor(frame, cursorX, cursorY);
            CursorLocation actual;
            try { actual = detector.Locate(frame); }
            catch (InvalidDataException)
            { Assert.Fail($"Camera ({cameraX},{cameraY}), cursor ({cursorX},{cursorY}): score={detector.LastScore:F3}, alternative={detector.LastAlternativeScore:F3}"); return; }
            Assert.AreEqual(cursorX, actual.X, 3); Assert.AreEqual(cursorY, actual.Y, 3);
        }
    }

    [DataTestMethod]
    [DataRow("fh6-japan-20261104-230308-5ce95e6e", 5, -374)]
    [DataRow("fh6-japan-20261104-232649-1bf9f6be", 0, -266)]
    [TestCategory("LocalEvidence")]
    public void RecordedFh6BoundaryFramesKeepBothAxesAndLocateReticle(string sessionName, int dx, int dy)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", sessionName);
        if (!File.Exists(Path.Combine(path, "diagnostic.png"))) { Assert.Inconclusive("Local FH6 evidence is not present."); return; }
        using var before = Cv2.ImRead(Path.Combine(path, "diagnostic-reference.png"), ImreadModes.Unchanged);
        using var after = Cv2.ImRead(Path.Combine(path, "diagnostic.png"), ImreadModes.Unchanged);
        using var detector = new MapCursor();
        foreach (var frame in new[] { before, after })
        {
            var actual = detector.Locate(frame);
            Assert.AreEqual(3744, actual.X, 4); Assert.AreEqual(1080, actual.Y, 4);
        }
        using var a = new Mat(before, new Rect(192, 240, 3456, 1640));
        using var b = new Mat(after, new Rect(192, 240, 3456, 1640));
        var delta = Vision.Register(a, b);
        Assert.AreEqual(dx, delta.X, 1); Assert.AreEqual(dy, delta.Y, 1);
        TestContext.WriteLine($"Recorded image displacement: {delta.X}, {delta.Y}; {delta.Inliers} inliers.");
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedSnowBoundaryReticleRemainsVisibleAcrossLightAndDarkTerrain()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", "fh6-japan-20261105-135046-a34fdea0");
        if (!File.Exists(Path.Combine(path, "diagnostic.png"))) { Assert.Inconclusive("Local FH6 evidence is not present."); return; }
        using var detector = new MapCursor();
        foreach (var (name, y) in new[] { ("diagnostic-reference.png", 330), ("diagnostic.png", 278) })
        {
            using var frame = Cv2.ImRead(Path.Combine(path, name), ImreadModes.Unchanged);
            CursorLocation actual;
            try { actual = detector.Locate(frame); }
            catch (InvalidDataException) { Assert.Fail($"{name}: score={detector.LastScore:F3}, alternative={detector.LastAlternativeScore:F3}"); return; }
            TestContext.WriteLine($"{name}: {actual}; score={detector.LastScore:F3}, alternative={detector.LastAlternativeScore:F3}");
            Assert.AreEqual(1920, actual.X, 4); Assert.AreEqual(y, actual.Y, 4);
        }
    }
}
