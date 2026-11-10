using System.Text.Json;
using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class SweepTests
{
    public TestContext TestContext { get; set; } = null!;
    private static CaptureProfile Profile => new() { Crop = new(204, 240, 3432, 1640) };

    [TestMethod]
    public void SeparatedCursorHolesCanBeClearedTogetherWithoutAvoidingTheirWholeBoundingBox()
    {
        var profile = Profile;
        PixelRect[] holes = [new(300, 300, 300, 300), new(3000, 1400, 300, 300)];
        var player = new PixelRect(700, 800, 200, 200);
        var point = MapCursor.PositionAwayFrom(profile, holes, player, 118);
        var exclusion = new CursorLocation(point.X, point.Y, 118).Exclusion(profile.Width);
        Assert.IsFalse(holes.Any(exclusion.Intersects));
        Assert.IsFalse(exclusion.Intersects(player));
        Assert.IsTrue(MapRegions.Bounds(holes).Contains(point.X, point.Y), "Already photographed space between holes remains a valid cursor destination.");
    }

    [DataTestMethod]
    [DataRow(0, 405)]
    [DataRow(0, -405)]
    [DataRow(810, 0)]
    [DataRow(-810, 0)]
    public void LargeOverlapMeasurementsWorkInBothDirectionsWithVehicleMask(int dx, int dy)
    {
        using var world = CaptureTests.Terrain(3200, 1500);
        using var a = new Mat(world, new Rect(900, 500, 1088, 524)).Clone();
        using var b = new Mat(world, new Rect(900 + dx, 500 + dy, 1088, 524)).Clone();
        Cv2.Rectangle(a, new Rect(790, 0, 298, 180), Scalar.All(0), -1);
        Vision.VerifyPlacement(a, b, dx, dy);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(a, b, dx + 4, dy));
    }

    [TestMethod]
    public void WindowsPartitionTheRectangleAndUseLargeAlternatingRows()
    {
        var plan = SurveyPlan.Create([new(-9369, -20066, 26081, 29401)], new(1, 0, 0), Profile, true);
        var sweep = SurveySweep.Create(plan, Profile);
        Assert.AreEqual(240, sweep.Views.Count);
        Assert.AreEqual(0, MapRegions.Subtract(plan.RequiredRegions, sweep.Views.Select(v => v.Region)).Count);
        Assert.AreEqual(MapRegions.Area(plan.RequiredRegions), MapRegions.Area(sweep.Views.Select(v => v.Region)));
        foreach (var row in sweep.Views.GroupBy(v => v.Row))
        {
            var views = row.ToArray();
            foreach (var pair in views.Zip(views.Skip(1)))
            {
                Assert.AreEqual(views[0].Direction, Math.Sign(pair.Second.View.X - pair.First.View.X));
                Assert.IsTrue(Math.Abs(pair.Second.View.X - pair.First.View.X) > Profile.Crop.Width * .7);
            }
        }
    }

    [TestMethod]
    public void CoveredWindowsAndSmallHolesDoNotInterruptTheMainSweep()
    {
        var plan = SurveyPlan.Create([new(0, 0, 13000, 10000)], new(1, 0, 0), Profile, true);
        var sweep = SurveySweep.Create(plan, Profile);
        var first = sweep.Views[0]; var second = sweep.Views[1];
        var tiny = new PixelRect(first.Region.X + 200, first.Region.Y + 100, 60, 60);
        var missing = new List<PixelRect> { tiny, second.Region };
        Assert.AreSame(second, sweep.Next(missing)); sweep.Finish(second, false);
        missing.Remove(second.Region);
        Assert.AreSame(first, sweep.Next(missing)); Assert.AreEqual(1, sweep.Pass);
        sweep.Finish(first, false); Assert.IsNull(sweep.Next([]));
    }

    [TestMethod]
    public void ABlockedRowEndIsDeferredWithoutProbingEveryOutsideCell()
    {
        var plan = SurveyPlan.Create([new(0, 0, 20000, 10000)], new(1, 0, 0), Profile, true);
        var sweep = SurveySweep.Create(plan, Profile);
        var first = sweep.Next(plan.RequiredRegions)!;
        sweep.Finish(first, true, new(first.View.X, first.View.Y, true, first.Direction));
        var next = sweep.Next(plan.RequiredRegions)!;
        Assert.AreNotEqual(first.Row, next.Row);
        Assert.IsTrue(sweep.Views.Where(v => v.Row == first.Row).Skip(1).All(v => v.Attempts == 0));
        Assert.AreEqual(MapRegions.Area(plan.RequiredRegions), MapRegions.Area(sweep.Views.Select(v => v.Region)));
    }

    [TestMethod]
    public void VerticalLimitDoesNotHideTheReachableMiddleOfARow()
    {
        var sweep = new SurveySweep(); sweep.Remember(new(0, 0, false, 1), 3432, 1640);
        var route = new SweepNavigation(3432, 1640, new(2600, 1200, 3432, 1640), new(3000, 1500, 2000, 1000), sweep);
        var step = route.Next(0, 0);
        Assert.IsTrue(step.Horizontal); Assert.AreEqual(1, step.Sign); Assert.IsTrue(step.Pixels > 2400);
        Assert.IsFalse(sweep.IsLimited(2600, 0, false, 1, 3432, 1640));
    }

    [TestMethod]
    public void OpposingBoundarySlidesStopAndAreRememberedAcrossTargets()
    {
        var sweep = new SurveySweep();
        var route = new SweepNavigation(3432, 1640, new(10079, 5726, 3432, 1640), new(11223, 6142, 1144, 546), sweep);
        route.Observe(new(false, 1, 1230), new(-900, 450, 40, 600), 10000, 4000, 9100, 4450);
        Assert.ThrowsExactly<NavigationUnavailableException>(() =>
            route.Observe(new(true, 1, 2574), new(500, -250, 40, 500), 9100, 4450, 9600, 4200));
        Assert.IsTrue(sweep.IsLimited(9600, 4200, true, 1, 3432, 1640));
        var again = new SweepNavigation(3432, 1640, new(10079, 5726, 3432, 1640), new(13050, 6200, 500, 300), sweep);
        Assert.IsFalse(again.Next(9600, 4200).Horizontal);
    }

    [TestMethod]
    public void LargeStrideIncludesKnownCursorTransitAndForgetsDistantSlopeSpeed()
    {
        var timing = new PanTiming(220);
        timing.Observe("D", new(840, 0, 0, 600), true, 1, 2350);
        timing.Observe("D", new(70, 500, 0, 300), true, 1, 2350);
        timing.Observe("D", new(840, 0, 0, 600), true, 1, 2350);
        var normal = timing.Duration("D", 2574, 2745, 2350, 1, 1312, broad: true);
        Assert.IsTrue(normal > 1600, $"A past slope must not throttle a later free sweep: {normal} ms.");
        var crossing = timing.Duration("D", 2574, 2745, 1000, 1, 1312, broad: true);
        Assert.IsTrue(crossing > normal); Assert.IsTrue(crossing <= 2200);
    }

    [TestMethod]
    public void FourKLongSweepUsesLargeCameraStepsInsteadOfRepeatedSmallCorrections()
    {
        var plan = SurveyPlan.Create([new(0, 0, 3432, 12000)], new(1, 0, 0), Profile, true);
        var sweep = SurveySweep.Create(plan, Profile);
        var missing = MapRegions.Subtract(plan.RequiredRegions, [new(0, 0, 3432, 1640)]);
        var timing = new PanTiming(220); timing.Observe("S", new(0, 840, 0, 600), false, 1, 1500);
        double y = 0; var movements = new List<double>();
        while (missing.Count > 0)
        {
            var target = sweep.Next(missing); Assert.IsNotNull(target);
            var route = new SweepNavigation(3432, 1640, target.View, SurveySweep.Aim(target, missing), sweep);
            while (!route.Arrived(0, y))
            {
                var step = route.Next(0, y); Assert.IsFalse(step.Horizontal);
                var key = step.Sign > 0 ? "S" : "W";
                var duration = timing.Duration(key, step.Pixels, 1230, 1500, step.Sign, 2574, broad: true);
                var dy = Math.Round(duration * 1.4) * step.Sign; var before = y; y += dy; movements.Add(Math.Abs(dy));
                var motion = new MapMotion(0, dy, 0, duration);
                timing.Observe(key, motion, false, step.Sign, 1500);
                if (!route.Arrived(0, y)) route.Observe(step, motion, 0, before, 0, y);
                missing = MapRegions.Subtract(missing, [new(0, (int)y, 3432, 1640)]);
                Assert.IsTrue(movements.Count < 15, "The long strip must be collected in screen-sized advances.");
            }
            sweep.Finish(target, false);
        }
        Assert.IsTrue(movements.Count(m => m >= 900) >= movements.Count * .8);
        TestContext.WriteLine($"4K strip: {movements.Count} moves, mean {movements.Average():F0}px, maximum {movements.Max():F0}px.");
    }

    [TestMethod]
    public void AFailedOutwardApproachDoesNotForbidUsefulMotionAlongTheBoundary()
    {
        var sweep = new SurveySweep();
        sweep.Remember(new(9600, 4200, true, 1, new(13050, 6200, 500, 1000)), 3432, 1640);
        Assert.IsTrue(sweep.IsLimited(9600, 4200, true, 1, 3432, 1640, new(13060, 6250, 500, 1000)));
        Assert.IsFalse(sweep.IsLimited(9600, 4200, true, 1, 3432, 1640, new(13200, 2000, 100, 100)));
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedQuarterOverlapViewsStillPassNativePixelChecks()
    {
        var path = LocalMapEvidence.PathFor("map-capture", "fh6-japan-20261107-172313-2c20ee90");
        if (!File.Exists(Path.Combine(path, "session.json"))) Assert.Inconclusive("Local images are unavailable.");
        var session = CaptureSession.Open(path);
        (int From, int To)[] pairs = [(36, 322), (418, 436), (67, 69), (111, 113), (221, 224), (277, 280)];
        if (pairs.SelectMany(pair => new[] { pair.From, pair.To }).Any(index =>
            !File.Exists(Path.Combine(path, "frames", session.Manifest.Tiles[index].FileName))))
            Assert.Inconclusive("Required local images are unavailable.");
        foreach (var (from, to) in pairs)
        {
            using var a = session.Load(session.Manifest.Tiles[from]); using var b = session.Load(session.Manifest.Tiles[to]);
            var result = Vision.Register(a, b); Vision.VerifyPlacement(a, b, result.X, result.Y);
            Assert.IsTrue(Math.Abs(result.Y) / a.Height >= .7 && Math.Abs(result.Y) / a.Height <= .8);
            TestContext.WriteLine($"Native views {from}/{to}: {result.X},{result.Y}, {result.Inliers} matches, {result.Error:F3}px residual.");
        }
    }

    [TestMethod]
    public void SavedSweepRetainsCurrentAttemptAndBoundaryBudget()
    {
        var plan = SurveyPlan.Create([new(0, 0, 13000, 10000)], new(1, 0, 0), Profile, true);
        var sweep = SurveySweep.Create(plan, Profile);
        var active = sweep.Next(plan.RequiredRegions)!; sweep.ActiveInputs = 7;
        sweep.Remember(new(100, 200, true, -1), 3432, 1640);
        var restored = JsonSerializer.Deserialize<SurveySweep>(JsonSerializer.Serialize(sweep, CaptureJson.Options), CaptureJson.Options)!;
        restored.Validate(); var resumed = restored.Next(plan.RequiredRegions)!;
        Assert.AreEqual(active.View, resumed.View); Assert.AreEqual(1, resumed.Attempts); Assert.AreEqual(7, restored.ActiveInputs);
        Assert.IsTrue(restored.IsLimited(100, 200, true, -1, 3432, 1640));
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void Recorded509FrameTaskMigratesWithoutChangingAnyImagePositionOrCoverage()
    {
        var source = LocalMapEvidence.PathFor("map-sweep-review-20261107", "session-before-sweep.json");
        if (!File.Exists(source)) Assert.Inconclusive("Local task snapshot is unavailable.");
        var path = Path.Combine(Path.GetTempPath(), "LazyForza.SweepTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            var before = File.ReadAllText(source); var original = JsonSerializer.Deserialize<CaptureManifest>(before, CaptureJson.Options)!;
            File.WriteAllText(Path.Combine(path, "session.json"), before);
            File.WriteAllText(Path.Combine(path, ".map-capture-owner"), original.SessionId);
            var session = CaptureSession.Open(path); SurveySweep.Ensure(session);
            var loaded = CaptureSession.Open(path); var m = loaded.Manifest;
            Assert.AreEqual(509, m.Tiles.Count); Assert.AreEqual(1141, m.Edges.Count);
            Assert.AreEqual(JsonSerializer.Serialize(original.Tiles), JsonSerializer.Serialize(m.Tiles));
            CollectionAssert.AreEqual(original.Edges.ToArray(), m.Edges.ToArray());
            Assert.AreEqual(JsonSerializer.Serialize(original.SurveyPlan!.Targets), JsonSerializer.Serialize(m.SurveyPlan!.Targets));
            Assert.AreEqual(original.SurveyPlan.ProgressArea, m.SurveyPlan.ProgressArea);
            Assert.AreEqual(before, File.ReadAllText(Path.Combine(path, "session-before-row-sweep.json")));
            Assert.AreEqual(240, m.SurveyPlan.Sweep!.Views.Count);
            var saved = File.ReadAllText(Path.Combine(path, "session.json")); SurveySweep.Ensure(loaded);
            Assert.AreEqual(saved, File.ReadAllText(Path.Combine(path, "session.json")), "Migration is idempotent.");
        }
        finally { Directory.Delete(path, true); }
    }
}
