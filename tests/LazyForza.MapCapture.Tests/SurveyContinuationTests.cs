using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class SurveyContinuationTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void LowerRightSlideWithMovingCursorKeepsDescendingInsteadOfCorrectingTheViewCenter()
    {
        var route = new MapNavigationRoute(3432, 1640, 10079, 5726, new(11223, 6142, 1144, 546), 70, preferView: true);
        var down = new NavigationStep(false, 1, 984);
        // Actual last successful S movement in the user's 17:23 task.
        route.Observe(down, new(-186, 109, Math.Sqrt(8 * 8 + 14 * 14), 338, -8, -14), 9354.5, 4176);
        var next = route.Next(9354.5, 4176);
        Assert.IsFalse(next.Horizontal, "X already contains the whole target; centering must not undo the boundary slide.");
        Assert.AreEqual(1, next.Sign);
        // The viewport is sufficiently far down even though its center is not the preferred pose.
        Assert.IsTrue(route.Arrived(9000, 5050));
    }

    [TestMethod]
    public void AUsefulBroadStepDoesNotEndWithASmallCenteringMove()
    {
        var route = new MapNavigationRoute(3432, 1640, 0, 984, new(1144, 1640, 1144, 546), 70, preferView: true);
        Assert.IsFalse(route.Arrived(0, 0));
        Assert.IsTrue(route.Next(0, 0).Pixels >= 980);
        Assert.IsTrue(route.Arrived(0, 760), "The cell is fully covered; use the next large sweep instead of a short correction.");
    }

    [TestMethod]
    public void SlopedCornerStopsAfterMeasuredDirectionsCannotReachTheVisibleRegion()
    {
        var route = new MapNavigationRoute(3432, 1640, 10079, 5726, new(11223, 6142, 1144, 546), 70, preferView: true);
        double x = 10000, y = 4000; var stopped = false; var moves = 0;
        for (; moves < 12; moves++)
        {
            try
            {
                var step = route.Next(x, y);
                // Camera projection along a south-east limit, including a reticle
                // which keeps drifting rather than becoming stationary.
                var projected = step.Sign * step.Pixels * (step.Horizontal ? 1 : -.5) / 1.25;
                x += projected; y -= projected * .5;
                TestContext.WriteLine($"{moves}: {step}, camera={x:F2},{y:F2}");
                route.Observe(step, new(projected, -projected * .5, 40, (int)Math.Round(step.Pixels), -24, -32), x, y);
            }
            catch (NavigationUnavailableException) { stopped = true; break; }
        }
        Assert.IsTrue(stopped); Assert.IsTrue(moves < 9);
    }

    [TestMethod]
    public void FourKFreeSweepKeepsUsefulStridesAcrossSuccessiveTargets()
    {
        var profile = new CaptureProfile { Width = 3840, Height = 2160, Crop = new(204, 240, 3432, 1640), MapGuard = new(120, 1965, 2300, 95) };
        var plan = SurveyPlan.Create([new(0, 0, 3432, 12000)], new(1, 0, 0), profile, true);
        var missing = MapRegions.Subtract(plan.RequiredRegions, [new(0, 0, 3432, 1640)]);
        var timing = new PanTiming(220); timing.Observe("S", new(0, 215, 0, 114), false, 1, 1500);
        double y = 0; var moves = new List<double>();
        while (missing.Count != 0 && moves.Count < 60)
        {
            var target = plan.Next(missing, 1716, y + 820)!; var aim = SurveyPlan.Aim(target, missing);
            var view = plan.ViewFor(target, aim, profile, 0, y);
            var route = new MapNavigationRoute(3432, 1640, view.X, view.Y, aim, timing.PositionTolerance, true);
            for (var i = 0; !route.Arrived(0, y) && i < 10; i++)
            {
                var step = route.Next(0, y); Assert.IsFalse(step.Horizontal);
                var duration = timing.Duration("S", step.Pixels, 984, 1500, 1);
                var dy = Math.Round(duration * 1.5); y += dy; moves.Add(dy);
                var motion = new MapMotion(0, dy, 0, duration); timing.Observe("S", motion, false, 1, 1500);
                route.Observe(step, motion, 0, y);
            }
            missing = MapRegions.Subtract(missing, [new(0, (int)Math.Round(y), 3432, 1640)]);
        }
        TestContext.WriteLine($"4K inputs: {string.Join(",", moves)}");
        Assert.AreEqual(0, missing.Count); Assert.IsTrue(moves.Count < 22);
        Assert.IsTrue(moves.Count(d => d >= 550) >= moves.Count * .8, "A long free sweep must not consist mainly of short corrections.");
        TestContext.WriteLine($"4K strip: {moves.Count} inputs, average {moves.Average():F0} pixels, maximum {moves.Max():F0}.");
    }

    [TestMethod]
    public void LargeSurveyViewUsesTheNextOverlapStrideInsteadOfCellCenter()
    {
        var profile = new CaptureProfile { Width = 3840, Height = 2160, Crop = new(204, 240, 3432, 1640), MapGuard = new(120, 1965, 2300, 95) };
        var plan = SurveyPlan.Create([new(0, 0, 20000, 20000)], new(1, 0, 0), profile, true);
        var target = new SurveyTarget { Region = new(1144, 1640, 1144, 546) };
        var view = plan.ViewFor(target, target.Region, profile, 0, 0);
        Assert.AreEqual(0, view.X);
        Assert.AreEqual(984, view.Y, 1);
    }

    [TestMethod]
    public void LargeHorizontalStepAlsoPreservesVerticalOverlapOnASteepBoundary()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(500, 0, 0, 300), true, 1, 2350);
        timing.Observe("A", new(-60, 500, 30, 300, -30, 0), true, -1, 1500);
        var duration = timing.Duration("A", 2059, 2059, 1500, -1, maximumCrossPixels: 984);
        Assert.IsTrue(duration <= 492, "Horizontal input must preserve overlap when the camera slides mostly vertically.");
    }

    [TestMethod]
    public void MouseRecenteringDoesNotPoisonLaterCrossAxisSpeedLimits()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(420, 0, 0, 300), true, 1, 2350);
        timing.CursorRepositioned();
        timing.Observe("D", new(1220, 900, 1345, 220, -1000, -900), true, 1, 2350);
        Assert.IsTrue(timing.Duration("D", 1000, 2059, 2350, 1, maximumCrossPixels: 984) > 500);
    }

    [TestMethod]
    public void AFailedCornerDoesNotKeepChoosingItsAdjacentUntriedCells()
    {
        var plan = new SurveyPlan { RequiredRegions = [new(0, 0, 10000, 10000)], Targets =
        [new() { Region = new(0, 0, 100, 100), Attempts = 1, ApproachViews = [new(0, 0, 300, 300)] },
         new() { Region = new(100, 0, 100, 100) }, new() { Region = new(2000, 2000, 100, 100) }] };
        var target = plan.Next([new(0, 0, 10000, 10000)], 50, 50);
        Assert.AreSame(plan.Targets[2], target, "Try a different frontier before spending another route budget in the same failed corner.");
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedOceanFailureAndLastSavedFrameCanBeRegisteredWithoutEditingTheTask()
    {
        var path = LocalMapEvidence.PathFor("map-capture", "fh6-japan-20261107-172313-2c20ee90");
        if (!File.Exists(Path.Combine(path, "diagnostic.png"))) Assert.Inconclusive("Local capture is unavailable.");
        if (CaptureSession.Hash(Path.Combine(path, "diagnostic.png")) != "ACBF13E5C6808F06D487732EDFBC8CABA2F06535AACCB7CF64B5939C4BED8370")
            Assert.Inconclusive("The task has continued and replaced the saved diagnostic.");
        var session = CaptureSession.Open(path);
        using var before = Cv2.ImRead(Path.Combine(path, "diagnostic-reference.png"), ImreadModes.Unchanged);
        using var after = Cv2.ImRead(Path.Combine(path, "diagnostic.png"), ImreadModes.Unchanged);
        using var cursor = new MapCursor(); var oldCursor = cursor.Locate(before); var newCursor = cursor.Locate(after);
        var crop = session.Manifest.Profile.Crop;
        using var a = Vision.CropAndMask(before, crop, [oldCursor.Exclusion(3840).Offset(-crop.X, -crop.Y)], 0, 0);
        using var b = Vision.CropAndMask(after, crop, [newCursor.Exclusion(3840).Offset(-crop.X, -crop.Y)], 0, 0);
        var motion = Vision.Register(a, b);
        TestContext.WriteLine($"Saved failure translation: {motion}");
        Assert.AreEqual(-156, motion.X, .01); Assert.AreEqual(86, motion.Y, .01);
        Vision.VerifyPlacement(a, b, -156, 86);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(a, b, -152, 86));
        using var last = session.Load(session.Manifest.Tiles[284]);
        var recovered = Vision.Register(last, b);
        TestContext.WriteLine($"Translation from last saved frame: {recovered}");
        Assert.AreEqual(-1223, recovered.X, .01); Assert.AreEqual(597, recovered.Y, .01);
        Vision.VerifyPlacement(last, b, recovered.X, recovered.Y);
        Assert.AreEqual(1d, MapZoom.Measure(last, b).Scale);
        Assert.IsTrue(session.Manifest.Tiles.Count >= 285);
    }

    [TestMethod]
    public void LowContrastDetailRegistersButFlatOrRepeatingTextureCannotAuthorizePlacement()
    {
        using var world = CaptureTests.Terrain(1500, 1000);
        using var low = new Mat(); world.ConvertTo(low, world.Type(), .12, 90);
        using var alpha = new Mat(low.Size(), MatType.CV_8UC1, Scalar.All(255)); Cv2.InsertChannel(alpha, low, 3);
        using var a = new Mat(low, new Rect(0, 0, 1100, 750));
        using var b = new Mat(low, new Rect(200, 120, 1100, 750));
        Vision.VerifyPlacement(a, b, 200, 120);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(a, b, 204, 120));
        using var flat = new Mat(750, 1100, MatType.CV_8UC4, new Scalar(70, 90, 100, 255));
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(flat, flat, 0, 0));
        using var stripes = new Mat(750, 1100, MatType.CV_8UC4, new Scalar(96, 96, 96, 255));
        for (var x = 0; x < stripes.Width; x += 6)
            Cv2.Rectangle(stripes, new Rect(x, 0, 2, stripes.Height), new Scalar(112, 112, 112, 255), -1);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(stripes, stripes, 0, 0));
    }
}
