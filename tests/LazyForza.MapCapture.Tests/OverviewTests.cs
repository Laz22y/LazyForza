using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class OverviewTests
{
    private string root = null!;
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.OverviewTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.OverviewTests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        Directory.Delete(root, true);
    }

    private static CaptureProfile Profile => new()
    { Width = 1280, Height = 720, Crop = new(10, 80, 800, 480), MapGuard = new(10, 650, 600, 40), CalibrateCoordinates = false };

    [TestMethod]
    public void OverviewExtendsLeftAndUpAndRetainsUserExclusionsWhenReopened()
    {
        using var world = CaptureTests.Terrain(1500, 1000);
        using var first = new Mat(world, new Rect(300, 250, 900, 600));
        using var second = new Mat(world, new Rect(100, 100, 900, 600));
        using var overview = new OverviewAtlas("dlc-a", .5);
        Assert.IsTrue(overview.Add(first)); Assert.IsFalse(overview.Add(first)); Assert.IsTrue(overview.Add(second));
        Assert.AreEqual(550, overview.Image.Width); Assert.AreEqual(375, overview.Image.Height);
        overview.Select(new(200, 160, 100, 80), false); overview.Confirm();
        var expected = overview.Record.RequiredRegions.ToArray();
        var path = overview.Save(root); overview.Save(root);
        Assert.AreEqual(1, Directory.GetFiles(root, "*.png").Length, "Saving replaces only the previous atlas image.");
        using var loaded = OverviewAtlas.Open(path);
        Assert.IsTrue(loaded.Record.Confirmed); CollectionAssert.AreEqual(expected, loaded.Record.RequiredRegions);
        Assert.IsTrue(loaded.Add(first), "A reopened atlas must find the current view without resetting its origin.");
        Assert.IsFalse(loaded.Record.Confirmed);
        using var scaled = new Mat(); Cv2.Resize(second, scaled, second.Size(), 0, 0);
        using var zoom = Cv2.GetRotationMatrix2D(new Point2f(450, 300), 0, 1.15);
        Cv2.WarpAffine(second, scaled, zoom, second.Size());
        Assert.ThrowsExactly<InvalidDataException>(() => loaded.Add(scaled));
    }

    [TestMethod]
    public void AutomaticLocationFindsHighDetailInsideLargerOverview()
    {
        using var world = CaptureTests.Terrain(2400, 1600);
        using var guide = new Mat(); Cv2.Resize(world, guide, new Size(1200, 800), 0, 0, InterpolationFlags.Area);
        using var detail = new Mat(world, new Rect(600, 400, 1280, 720)).Clone();
        using (var occlusion = new Mat(detail, new Rect(500, 200, 140, 100))) occlusion.SetTo(Scalar.All(0));
        var result = OverviewMatcher.Match(guide, detail);
        Assert.AreEqual(.5, result.Scale, .002); Assert.AreEqual(300, result.X, 1); Assert.AreEqual(200, result.Y, 1);
        using var blank = new Mat(detail.Size(), MatType.CV_8UC4, new Scalar(60, 100, 50, 255));
        Assert.ThrowsExactly<InvalidDataException>(() => OverviewMatcher.Match(guide, blank));
    }

    [TestMethod]
    public void NewOverviewReplacesOnlyThePreviouslyRegisteredImage()
    {
        using var terrain = CaptureTests.Terrain(900, 600);
        using (var first = new OverviewAtlas("japan", .5)) { first.Add(terrain); first.Save(root); }
        var personal = Path.Combine(root, "personal.png"); File.WriteAllText(personal, "keep");
        using (var next = new OverviewAtlas("japan", .5)) { next.Add(terrain); next.Save(root); }
        Assert.AreEqual(1, Directory.GetFiles(root, "japan.overview-*.png").Length);
        Assert.AreEqual("keep", File.ReadAllText(personal));
    }

    [TestMethod]
    public void LandmarkFallbackAcceptsOrdinaryClickErrorButRejectsWrongCorrespondence()
    {
        Point2d[] detail = [new(200, 100), new(1200, 180), new(600, 650)];
        Point2d[] guide = [new(241, 119), new(438, 138), new(322, 231)];
        var location = OverviewMatcher.FromLandmarks(guide, detail);
        Assert.AreEqual(.2, location.Scale, .005); Assert.AreEqual(200, location.X, 4); Assert.AreEqual(100, location.Y, 4);
        Assert.ThrowsExactly<InvalidDataException>(() => OverviewMatcher.FromLandmarks([guide[1], guide[0], guide[2]], detail));
        Assert.ThrowsExactly<InvalidDataException>(() => OverviewMatcher.FromLandmarks(guide, [new(100, 100), new(101, 101), new(110, 105)]));
    }

    [TestMethod]
    public void MissingAreaCannotDisappearWhenNoPhotographReachedIt()
    {
        var plan = SurveyPlan.Create([new(0, 0, 1200, 480)], new(1, 0, 0), Profile);
        var session = CaptureSession.Create(root, Profile, plan);
        using var image = CaptureTests.Terrain(800, 480); session.Add(image, 0, 0, false);
        Assert.AreEqual(400L * 480, MapRegions.Area(plan.Missing(session, false)));
        Assert.AreEqual(new PixelRect(0, 0, 1200, 480), MapCoverage.Layout(session.Manifest).Bounds);
        Assert.AreEqual(400L * 480, MapCoverage.Inspect(session, default).MissingPixels);
        foreach (var target in plan.Targets) target.Attempts = SurveyPlan.MaximumAttempts;
        plan.MovesWithoutCoverage = SurveyPlan.MaximumMovesWithoutCoverage; session.Save();
        var reopened = CaptureSession.Open(session.DirectoryPath); var persisted = reopened.Manifest.SurveyPlan!;
        Assert.IsNull(persisted.Next(persisted.Missing(reopened, false), 0, 0));
        Assert.AreEqual(SurveyPlan.MaximumMovesWithoutCoverage, persisted.MovesWithoutCoverage);
        reopened.Add(image, 400, 0, false);
        Assert.AreEqual(0, persisted.Missing(reopened, false).Count, "A manual overlapping photograph can fill the gap after the automated budget is spent.");
    }

    [TestMethod]
    public void BroadUserExclusionOnlyRemovesUncapturedPixelsAndCanBeUndoneAfterReload()
    {
        var plan = SurveyPlan.Create([new(0, 0, 1200, 480)], new(1, 0, 0), Profile);
        var session = CaptureSession.Create(root, Profile, plan);
        using var image = CaptureTests.Terrain(800, 480); session.Add(image, 0, 0, false);
        Assert.IsTrue(plan.ExcludeUncaptured(session, new(0, 0, 1200, 480)));
        Assert.AreEqual(800L * 480, MapRegions.Area(plan.RequiredRegions), "An imprecise selection must retain photographed pixels.");
        Assert.AreEqual(0, plan.Missing(session, false).Count);
        var reopened = CaptureSession.Open(session.DirectoryPath); var restored = reopened.Manifest.SurveyPlan!;
        restored.RestoreExclusions(reopened);
        Assert.AreEqual(1200L * 480, MapRegions.Area(restored.RequiredRegions));
        Assert.AreEqual(400L * 480, MapRegions.Area(restored.Missing(reopened, false)));
    }

    [TestMethod]
    public void ConcaveScopeIslandsAndHolesArePreservedThroughPngAndCleanup()
    {
        PixelRect[] requested = [new(0, 0, 300, 120), new(0, 120, 100, 220), new(220, 220, 80, 120), new(650, 420, 150, 60)];
        var plan = SurveyPlan.Create(requested, new(1, 0, 0), Profile);
        var session = CaptureSession.Create(root, Profile, plan);
        using var image = CaptureTests.Terrain(800, 480); session.Add(image, 0, 0, false);
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Mosaic.Build(session, _ => { }, default);
        Assert.IsTrue(session.Manifest.RawCleaned);
        using var map = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        for (var y = 0; y < 480; y++)
        for (var x = 0; x < 800; x++)
        {
            var expected = requested.Any(r => r.Contains(x, y)) ? image.At<Vec4b>(y, x) : default;
            Assert.AreEqual(expected, map.At<Vec4b>(y, x));
        }
        StreamingPng.Verify(Path.Combine(session.DirectoryPath, "map.png"), 800, 480, default, MapCoverage.ImageBands(session.Manifest));
    }

    [TestMethod]
    public void CoverageCacheRechecksAdjustedPosesAndPlayerRepair()
    {
        var plan = SurveyPlan.Create([new(0, 0, 900, 480)], new(1, 0, 0), Profile);
        var session = CaptureSession.Create(root, Profile, plan);
        session.Manifest.InitialPlayerExclusion = new(50, 50, 20, 20);
        using var image = CaptureTests.Terrain(800, 480);
        using (var hole = new Mat(image, new Rect(50, 50, 20, 20))) hole.SetTo(Scalar.All(0));
        session.Add(image, 0, 0, false);
        Assert.AreEqual(48000, MapRegions.Area(plan.Missing(session, true)));
        session.Manifest.RepairComplete = true;
        Assert.AreEqual(48400, MapRegions.Area(plan.Missing(session, true)));
        session.Manifest.Tiles[0] = session.Manifest.Tiles[0] with { X = 200 };
        Assert.AreEqual(96400, MapRegions.Area(plan.Missing(session, true)));
    }

    [TestMethod]
    public void PlannerPrioritizesBroadGapsAndRequestsAWholeAvailablePatch()
    {
        var plan = SurveyPlan.Create([new(0, 0, 1600, 960)], new(1, 0, 0), Profile);
        PixelRect[] gaps = [new(0, 0, 266, 2), new(800, 500, 200, 100)];
        var next = plan.Next(gaps, 100, 100)!;
        Assert.IsTrue(next.Region.Intersects(gaps[1]), "A nearby two-pixel rim must not starve a larger unphotographed region.");
        var aim = SurveyPlan.Aim(next, gaps);
        Assert.IsTrue(aim.Width > 1 && aim.Height > 1, "Capturing one midpoint repeatedly fragments the same missing patch.");
        next.Attempts = SurveyPlan.MaximumAttempts;
        Assert.AreNotSame(next, plan.Next(gaps, 100, 100));
    }

    [TestMethod]
    public void MovingBoundaryCycleStopsWithoutRequiringAStationaryCamera()
    {
        var observation = new NavigationProgress();
        // Representative north/west clamp positions observed in the interrupted run.
        Point[] poses = [new(595, -3853), new(-723, -330), new(596, -3853), new(0, -2000)];
        var stopped = false;
        for (var i = 0; i < 24; i++)
        {
            var p = poses[i % poses.Length]; var old = poses[(i + poses.Length - 1) % poses.Length];
            if (!observation.Add(p.X, p.Y, new(100, 100, 20), new(p.X - old.X, p.Y - old.Y, 0, 300)))
            { stopped = true; break; }
        }
        Assert.IsTrue(stopped);
    }

    [DataTestMethod]
    [DataRow(0)] [DataRow(73)] [DataRow(187)]
    public void PlayerSelectionNeedsOneApproximateClickAndAcceptsRotation(int angle)
    {
        using var frame = CaptureTests.Terrain(1280, 720);
        PlayerMarkerTests.DrawMarker(frame, 620, 350, angle, 1);
        var box = PlayerMarker.SelectNear(frame, 623, 353); box.Validate(1280, 720);
        using var selected = new Mat(frame, box.Cv); using var marker = new PlayerMarker(selected);
        var result = marker.Locate(frame, new(0, 0, 1280, 720), default);
        Assert.IsTrue(result.Bounds.Contains(620, 350));
    }
}
