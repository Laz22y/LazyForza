using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class EngineTests
{
    public TestContext TestContext { get; set; } = null!;
    private string root = null!;
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.EngineTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.EngineTests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        if (TestContext.CurrentTestOutcome != UnitTestOutcome.Passed)
        {
            foreach (var task in Directory.GetDirectories(root))
            foreach (var name in new[] { "session.json", "movement.jsonl" })
            {
                var source = Path.Combine(task, name); if (!File.Exists(source)) continue;
                var target = Path.Combine(TestContext.TestResultsDirectory!, $"{Guid.NewGuid():N}-{name}");
                File.Copy(source, target); TestContext.AddResultFile(target);
            }
        }
        Directory.Delete(root, true);
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(70)]
    public async Task SimulatedMapSweepsRelocatesRepairsAndCleans(int headingAfterTravel)
    {
        using var game = new FakeMap { HeadingAfterTravel = headingAfterTravel }; using var setup = game.Capture(default);
        var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        var messages = new List<string>();
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, messages.Add);
        try { await engine.RunAsync(default); }
        catch (Exception error) { Assert.Fail(error + "\n" + string.Join("\n", messages.TakeLast(12))); }
        Assert.AreEqual(1, game.TravelCount);
        Assert.AreEqual("complete", session.Manifest.Status);
        Assert.IsTrue(session.Manifest.RawCleaned);
        Assert.IsTrue(session.Manifest.Tiles.Any(t => t.Repair));
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        using var expected = new Mat(game.World, new Rect(game.Profile.Crop.X, game.Profile.Crop.Y,
            game.World.Width - game.Profile.Width + game.Profile.Crop.Width,
            game.World.Height - game.Profile.Height + game.Profile.Crop.Height));
        Assert.AreEqual(expected.Size(), actual.Size());
        Assert.AreEqual(0, Cv2.Norm(expected, actual), "Vehicle marker or a seam leaked into the final map.");
    }

    [TestMethod]
    public async Task StopPreservesRawAndDoesNotTravel()
    {
        using var game = new FakeMap { CancelAfterMoves = 3 }; using var setup = game.Capture(default);
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        Assert.AreEqual("stopped", session.Manifest.Status); Assert.AreEqual(0, game.TravelCount);
        Assert.IsTrue(Directory.GetFiles(Path.Combine(session.DirectoryPath, "frames"), "*.png").Length > 0);
    }

    [TestMethod]
    public async Task SmallCrossAxisMotionRetainsBothMeasuredCoordinates()
    {
        using var game = new FakeMap { FirstMoveCrossDrift = 5, CancelAfterMoves = 3 };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        Assert.IsTrue(session.Manifest.Tiles.Count >= 2);
        Assert.AreEqual(5, session.Manifest.Tiles[1].Y, .5);
        Assert.AreEqual(5, session.Manifest.Edges[0].Dy, .5);
        Assert.IsFalse(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public async Task BoundarySlideWithZeroRequestedAxisIsRecordedAndWholeMapStillStitches()
    {
        using var game = new FakeMap { SlideAtLeftEdge = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await engine.RunAsync(default);
        Assert.IsTrue(game.LeftEdgeSlideObserved);
        var observations = File.ReadLines(Path.Combine(session.DirectoryPath, "movement.jsonl"))
            .Select(line => System.Text.Json.JsonDocument.Parse(line)).ToArray();
        try
        {
            Assert.IsTrue(observations.Any(o => o.RootElement.GetProperty("details") is var d &&
                d.TryGetProperty("key", out var key) && key.GetString() == "A" &&
                Math.Abs(Math.Abs(d.GetProperty("delta").GetProperty("y").GetDouble()) - 50) < .5),
                "The measured two-dimensional slide must survive even when transient frames are not saved as individual PNGs.");
        }
        finally { foreach (var observation in observations) observation.Dispose(); }
        Assert.IsTrue(session.Manifest.RawCleaned);
        Assert.AreEqual(0, game.MouseMovesDuringSweep);
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        using var expected = new Mat(game.World, new Rect(game.Profile.Crop.X, game.Profile.Crop.Y,
            game.World.Width - game.Profile.Width + game.Profile.Crop.Width,
            game.World.Height - game.Profile.Height + game.Profile.Crop.Height));
        Assert.AreEqual(expected.Size(), actual.Size()); Assert.AreEqual(0, Cv2.Norm(expected, actual));
    }

    [TestMethod]
    public async Task MissingMapUiStopsBeforeAnyKey()
    {
        using var game = new FakeMap(); using var setup = game.Capture(default);
        game.HideGuard = true;
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => engine.RunAsync(default));
        Assert.AreEqual(0, game.Moves); Assert.AreEqual(0, game.TravelCount);
    }

    [TestMethod]
    public async Task DetachedRoadPointsAndEdgePulsesCannotEnterTheFinalMap()
    {
        using var game = new FakeMap { ShowRoadPoint = true, ShowPlayerPulse = true, ShowEdgeIndicators = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await engine.RunAsync(default);
        Assert.IsTrue(game.PulseFrames > 0); Assert.IsTrue(game.EdgePulseFrames > 0);
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        using var expected = new Mat(game.World, new Rect(game.Profile.Crop.X, game.Profile.Crop.Y,
            game.World.Width - game.Profile.Width + game.Profile.Crop.Width,
            game.World.Height - game.Profile.Height + game.Profile.Crop.Height));
        Assert.AreEqual(expected.Size(), actual.Size());
        Assert.AreEqual(0, Cv2.Norm(expected, actual), "A detached selection point or periodic edge pulse must not survive in the map.");
    }

    [TestMethod]
    public async Task IgnoredInputsCannotBeDeclaredACompletedMapBoundary()
    {
        using var game = new FakeMap { IgnoreNavigation = true }; using var setup = game.Capture(default);
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<SurveyPendingException>(() => engine.RunAsync(default));
        Assert.IsFalse(session.Manifest.SurveyComplete); Assert.IsFalse(session.Manifest.RawCleaned);
        Assert.AreEqual(0, game.TravelCount); Assert.IsTrue(game.Moves < 40);
        var moves = game.Moves; using var frame = game.Capture(default);
        using var template = new Mat(setup, game.InitialArrow.Cv);
        var reopened = CaptureSession.Open(session.DirectoryPath);
        using var resumed = new CaptureEngine(game, reopened, frame, game.InitialArrow, guard, game.Button, _ => { }, markerTemplate: template);
        await Assert.ThrowsExactlyAsync<SurveyPendingException>(() => resumed.ContinueSurveyAsync(default));
        Assert.AreEqual(moves, game.Moves, "Reopening an unchanged view must not refill the spent navigation budget.");
    }

    [TestMethod]
    public async Task SurveyWithoutConfirmedOverviewRejectsBeforeAnyGameInput()
    {
        using var game = new FakeMap(); using var setup = game.Capture(default);
        var session = CaptureSession.Create(root, game.Profile);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => engine.RunAsync(default));
        Assert.AreEqual(0, game.Moves); Assert.AreEqual(0, game.TravelCount); Assert.AreEqual(0, session.Manifest.Tiles.Count);
    }

    [TestMethod]
    public async Task ManualOverlappingViewContinuesPausedSurveyWithoutReplacingEarlierFrames()
    {
        using var game = new FakeMap { CancelBeforeNavigation = 2 }; using var setup = game.Capture(default);
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var marker = new Mat(setup, game.InitialArrow.Cv);
        using (var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }))
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        var saved = session.Manifest.Tiles.ToArray();
        var attempts = session.Manifest.SurveyPlan!.Targets.Sum(t => t.Attempts);
        game.CancelBeforeNavigation = int.MaxValue;
        game.SetView(700, 300);
        using var resumed = game.Capture(default); var reopened = CaptureSession.Open(session.DirectoryPath);
        using (var engine = new CaptureEngine(game, reopened, resumed, new(0, 0, marker.Width, marker.Height), guard, game.Button, _ => { }, markerTemplate: marker))
            await engine.ContinueSurveyAsync(default);
        Assert.AreEqual("complete", reopened.Manifest.Status);
        Assert.IsTrue(reopened.Manifest.SurveyPlan!.Targets.Sum(t => t.Attempts) >= attempts);
        CollectionAssert.AreEqual(saved.Select(t => t.Sha256).ToArray(), reopened.Manifest.Tiles.Take(saved.Length).Select(t => t.Sha256).ToArray());
        Assert.IsTrue(reopened.Manifest.RawCleaned);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MiddleIsSurveyedWhenSideBoundaryEndsEarlier(bool upper)
    {
        using var game = new FakeMap { CurvedBottom = !upper, CurvedTop = upper }; using var setup = game.Capture(default);
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        var messages = new List<string>();
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, messages.Add);
        try { await engine.RunAsync(default); }
        catch (SurveyPendingException)
        {
            var plan = session.Manifest.SurveyPlan!;
            Assert.AreEqual("needs-coverage", session.Manifest.Status);
            Assert.IsFalse(session.Manifest.RawCleaned); Assert.AreEqual(0, game.TravelCount);
            Assert.IsTrue(MapRegions.Area(plan.Missing(session, true)) < MapRegions.Area(plan.RequiredRegions) * .02,
                "The reachable map must be collected before leaving fine boundary gaps for manual repair.");
            Assert.IsTrue(plan.Targets.All(t => t.Attempts <= SurveyPlan.MaximumAttempts));
            Assert.IsTrue(session.Manifest.Tiles.Count < game.Profile.MaximumFrames, "The target budgets must stop the route before the storage cap.");
            if (upper) Assert.IsTrue(session.Manifest.Tiles.Min(t => t.Y) <= -270);
            else Assert.IsTrue(session.Manifest.Tiles.Max(t => t.Y) >= 450);
            return;
        }
        catch (Exception error) { Assert.Fail(error + "\n" + string.Join("\n", messages.TakeLast(20))); }
        // Initial camera Y is 300. The middle extends 180 pixels beyond both sides.
        if (upper) Assert.IsTrue(session.Manifest.Tiles.Where(t => !t.Repair).Min(t => t.Y) <= -270);
        else Assert.IsTrue(session.Manifest.Tiles.Where(t => !t.Repair).Max(t => t.Y) >= 450);
        Assert.IsTrue(session.Manifest.RawCleaned);
        using var map = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        var sourceX = 400 + game.Profile.Crop.X + session.Manifest.OriginX;
        var sourceY = 300 + game.Profile.Crop.Y + session.Manifest.OriginY;
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            var pixel = map.At<Vec4b>(y, x);
            if (pixel.Item3 != 0) Assert.AreEqual(game.World.At<Vec4b>(y + sourceY, x + sourceX), pixel);
        }
    }

    [DataTestMethod]
    [DataRow(70, false)]
    [DataRow(37, true)]
    public async Task AutomatedSurveyCapturesNineCoordinatesAndIndependentValidation(int heading, bool rotateEachTravel)
    {
        using var game = new FakeMap { HeadingAfterTravel = heading, RotateEachTravel = rotateEachTravel, ShowHoverCard = true, ShowEdgeIndicators = true };
        game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv); var messages = new List<string>();
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, messages.Add, game);
        try { await engine.RunAsync(default); }
        catch (Exception error) { Assert.Fail(error + "\n" + string.Join("\n", messages.TakeLast(15))); }
        Assert.AreEqual(9, game.TravelCount); Assert.AreEqual(10, game.Samples);
        Assert.IsTrue(game.HoverFrames > 0, "The map should initially reopen with the cursor over the player.");
        Assert.AreEqual(10, game.ReopenParkCount, "Every return to the map must park the cursor again before retaining an image.");
        Assert.IsTrue(game.EdgeIndicatorFrames > 0, "The survey should encounter off-screen indicators.");
        Assert.AreEqual(9, session.Manifest.CalibrationPoints.Count);
        Assert.IsTrue(session.Manifest.CalibrationComplete); Assert.IsTrue(session.Manifest.RawCleaned);
        var calibration = session.Manifest.WorldCalibration!;
        Assert.AreEqual(6, calibration.FitPointCount); Assert.AreEqual(3, calibration.ValidationPointCount);
        // This deliberately asymmetric test glyph rotates about an off-centre origin.
        // Its orientation-dependent anchor offset must pass the same held-out error
        // limit as a real observation; the fixed-heading subpixel check stays separate.
        Assert.IsTrue(calibration.MaximumErrorPixels < (rotateEachTravel ? game.Profile.MaximumCalibrationErrorPixels : 2),
            $"Maximum calibration error: {calibration.MaximumErrorPixels:F3} px");
        session.VerifyCalibrationEvidence();
        Assert.AreEqual(9, Directory.GetFiles(Path.Combine(session.DirectoryPath, "calibration"), "*.png").Length);
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        using var expected = new Mat(game.World, new Rect(game.Profile.Crop.X, game.Profile.Crop.Y,
            game.World.Width - game.Profile.Width + game.Profile.Crop.Width,
            game.World.Height - game.Profile.Height + game.Profile.Crop.Height));
        Assert.AreEqual(expected.Size(), actual.Size()); Assert.AreEqual(0, Cv2.Norm(expected, actual));
        using var metadata = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(session.DirectoryPath, "map.json")));
        Assert.AreEqual(4, metadata.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.AreEqual(9, metadata.RootElement.GetProperty("calibrationPoints").GetArrayLength());
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(3)]
    public async Task InterruptedCalibrationResumesWithoutRepeatingSurvey(int failAfter)
    {
        using var game = new FakeMap { FailSampleAfter = failAfter }; game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using (var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }, game))
            await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => engine.RunAsync(default));
        Assert.IsTrue(session.Manifest.SurveyComplete); Assert.AreEqual(failAfter > 1, session.Manifest.RepairComplete);
        Assert.AreEqual(failAfter - 1, session.Manifest.CalibrationPoints.Count);
        Assert.IsFalse(session.Manifest.RawCleaned);
        Assert.ThrowsExactly<InvalidOperationException>(() => session.CleanupRaw(default));
        var surveyed = session.Manifest.Tiles.Count(t => !t.Repair);
        game.FailSampleAfter = int.MaxValue; await game.HoldAsync("M", 100, default);
        using var resumed = game.Capture(default);
        using var continuing = new CaptureEngine(game, session, resumed, game.CurrentArrow, guard, game.Button, _ => { }, game);
        if (failAfter == 1)
        {
            session.Manifest.CalibrationTargets.Clear(); session.Save();
            await continuing.ContinueSurveyAsync(default);
        }
        else await continuing.ContinueCalibrationAsync(default);
        Assert.AreEqual(surveyed, session.Manifest.Tiles.Count(t => !t.Repair));
        Assert.IsTrue(session.Manifest.CalibrationComplete); Assert.IsTrue(session.Manifest.RawCleaned);
        Assert.AreEqual(9, session.Manifest.CalibrationPoints.Count);
    }

    [TestMethod]
    public async Task MissingTelemetryFailsBeforeScanningOrFastTravel()
    {
        using var game = new FakeMap { FailSampleAfter = 0 }; game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }, game);
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => engine.RunAsync(default));
        Assert.AreEqual(0, game.Moves); Assert.AreEqual(0, game.TravelCount); Assert.IsFalse(session.Manifest.SurveyComplete);
    }

    [DataTestMethod]
    [DataRow(0, 0)]
    [DataRow(35, -20)]
    public async Task CursorOcclusionIsRecapturedByPointerPlacementWithoutPanning(int placementX, int placementY)
    {
        using var game = new FakeMap { CancelBeforeNavigation = 1 };
        // Keep the initial cursor far enough inside the crop that the deliberate
        // two mouse warps (40 px vertically) do not move the test target outside it.
        game.Profile = game.Profile with { InitialHoldMs = 160 };
        using var setup = game.Capture(default);
        var session = CreateSession(game); using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        game.CancelBeforeNavigation = int.MaxValue;
        using var before = game.Capture(default); using var detector = new MapCursor();
        var cursor = detector.Locate(before); var previous = session.Manifest.Tiles[^1];
        var target = new PixelRect((int)Math.Round(previous.X + cursor.X - game.Profile.Crop.X),
            (int)Math.Round(previous.Y + cursor.Y - game.Profile.Crop.Y), 1, 1);
        var moves = game.Moves;
        game.PlacementDrift = new(placementX, placementY);
        await engine.ClearCursorFromAsync(target, default);
        Assert.AreEqual(moves, game.Moves, "Clearing the reticle must not rely on panning beyond a camera boundary.");
        var captured = session.Manifest.Tiles[^1]; using var tile = session.Load(captured);
        var lx = target.X - (int)Math.Round(captured.X); var ly = target.Y - (int)Math.Round(captured.Y);
        Assert.AreEqual((byte)255, tile.At<Vec4b>(ly, lx).Item3);
        Assert.AreEqual(game.World.At<Vec4b>(300 + game.Profile.Crop.Y + target.Y, 400 + game.Profile.Crop.X + target.X), tile.At<Vec4b>(ly, lx));
        Assert.AreEqual(previous.X + placementX * 2, captured.X, .5); Assert.AreEqual(previous.Y + placementY * 2, captured.Y, .5);
        Assert.IsTrue(session.Manifest.Edges.Any(e => e.From == previous.Index && e.To == captured.Index &&
            Math.Abs(e.Dx - placementX * 2) < .5 && Math.Abs(e.Dy - placementY * 2) < .5));
    }

    [TestMethod]
    public async Task RepeatedMousePositionStillClearsReticleWithoutSavingDuplicateViews()
    {
        using var game = new FakeMap { CancelBeforeNavigation = 1, IgnoreUnchangedMousePosition = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        game.CancelBeforeNavigation = int.MaxValue;
        using var before = game.Capture(default); using var detector = new MapCursor();
        var cursor = detector.Locate(before); var reference = session.Manifest.Tiles[^1];
        var target = new PixelRect((int)Math.Round(reference.X + cursor.X - game.Profile.Crop.X),
            (int)Math.Round(reference.Y + cursor.Y - game.Profile.Crop.Y), 1, 1);
        var screenTarget = target.Offset(game.Profile.Crop.X - (int)Math.Round(reference.X), game.Profile.Crop.Y - (int)Math.Round(reference.Y));
        var player = session.Manifest.CurrentPlayerExclusion!.Offset(game.Profile.Crop.X - (int)Math.Round(reference.X), game.Profile.Crop.Y - (int)Math.Round(reference.Y));
        var destination = MapCursor.PositionAwayFrom(game.Profile, screenTarget, player, cursor.Radius);
        game.RememberOsPointer(destination.X, destination.Y);
        await engine.ClearCursorFromAsync(target, default);
        var count = session.Manifest.Tiles.Count;
        using var cleared = game.Capture(default);
        Assert.IsFalse(detector.Locate(cleared).Exclusion(game.Profile.Width).Intersects(screenTarget));
        await engine.ClearCursorFromAsync(target, default);
        Assert.AreEqual(count, session.Manifest.Tiles.Count, "An already clear and covered region must not produce another image.");
    }

    [DataTestMethod]
    [DataRow(.5)]
    [DataRow(1d)]
    public async Task ReopenedMapRestoresNativeZoomBeforeLocatingPlayerAndSupportsResume(double resetZoom)
    {
        using var game = new FakeMap { ResetZoomOnOpen = resetZoom, CancelBeforeNavigation = 0, ShowHoverCard = true };
        game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var session = CreateSession(game);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var marker = new Mat(setup, game.InitialArrow.Cv);
        using (var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }, game))
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        Assert.AreEqual(1, game.Zoom, .0001); Assert.AreEqual(1, game.Samples);
        Assert.AreEqual(resetZoom < 1, game.WheelInputs > 0);
        Assert.IsTrue(session.Manifest.Tiles.Count >= 2, "The reopened frame must pass native-pixel registration.");
        Assert.IsFalse(session.Manifest.RawCleaned); Assert.AreEqual(0, game.Moves);
        var wheels = game.WheelInputs;
        await game.HoldAsync("Escape", 100, default); await game.HoldAsync("M", 100, default);
        using var resumed = game.Capture(default);
        using var continuing = new CaptureEngine(game, session, resumed, game.InitialArrow, guard, game.Button, _ => { }, game, marker);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => continuing.ContinueSurveyAsync(default));
        Assert.AreEqual(1, game.Zoom, .0001); Assert.AreEqual(resetZoom < 1, game.WheelInputs > wheels);
        Assert.AreEqual(1, game.Samples, "Resuming a survey should not repeat the initial telemetry check.");
        Assert.AreEqual(0, game.ZoomHoverInputs, "Zoom must not hover over the player.");
        foreach (var tile in session.Manifest.Tiles)
        {
            using var image = session.Load(tile);
            using var expected = new Mat(game.World, new Rect(400 + game.Profile.Crop.X + (int)Math.Round(tile.X),
                300 + game.Profile.Crop.Y + (int)Math.Round(tile.Y), image.Width, image.Height));
            using var mask = Vision.ValidMask(image, image.Size());
            Assert.AreEqual(0, Cv2.Norm(image, expected, NormTypes.L1, mask), "Zoomed pixels must never enter saved tiles.");
        }
    }

    [TestMethod]
    public async Task FastTravelRestoresZoomForEveryCoordinateAndKeepsNativeMapPixels()
    {
        using var game = new FakeMap { ResetZoomOnOpen = .5, ShowHoverCard = true, IgnoreFirstMapInput = true };
        game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var crop = game.Profile.Crop;
        var plan = SurveyPlan.Create([new(0, 0, crop.Width, crop.Height)], new(1, 0, 0), game.Profile);
        var session = CaptureSession.Create(root, game.Profile, plan);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }, game);
        await engine.RunAsync(default);
        Assert.AreEqual(9, game.TravelCount); Assert.AreEqual(11, game.Samples);
        Assert.AreEqual(11, game.MapInputs); Assert.AreEqual(0, game.UnbrakedMapOpens);
        Assert.AreEqual(10, game.ReopenParkCount); Assert.IsTrue(game.WheelInputs >= 10);
        Assert.AreEqual(0, game.ZoomHoverInputs);
        Assert.IsTrue(session.Manifest.CalibrationComplete); Assert.IsTrue(session.Manifest.RawCleaned);
        Assert.AreEqual(6, session.Manifest.WorldCalibration!.FitPointCount);
        Assert.AreEqual(3, session.Manifest.WorldCalibration.ValidationPointCount);
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        using var expected = new Mat(game.World, new Rect(400 + crop.X, 300 + crop.Y, crop.Width, crop.Height));
        Assert.AreEqual(expected.Size(), actual.Size()); Assert.AreEqual(0, Cv2.Norm(expected, actual));
    }

    [TestMethod]
    public async Task CompositeContinuationRepairsAndCalibratesWithoutScanningExterior()
    {
        using var game = new FakeMap { ResetZoomOnOpen = .5, CancelBeforeNavigation = 0 };
        game.Profile = game.Profile with { CalibrateCoordinates = true };
        using var setup = game.Capture(default); var crop = game.Profile.Crop;
        var output = new PixelRect(0, 0, 4200, crop.Height);
        var plan = SurveyPlan.Create([output], new(1, 0, 0), game.Profile, rectangularOutput: true);
        var session = CaptureSession.Create(root, game.Profile, plan);
        using var guard = new Mat(setup, game.Profile.MapGuard.Cv);
        using var marker = new Mat(setup, game.InitialArrow.Cv);
        using (var engine = new CaptureEngine(game, session, setup, game.InitialArrow, guard, game.Button, _ => { }, game))
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => engine.RunAsync(default));
        var originals = session.Manifest.Tiles.ToArray();
        var detail = new PixelRect(0, 0, crop.Width, crop.Height);
        session.Manifest.Composite = new() { OutputBounds = output, DetailRegions = [detail], BackgroundRegions = MapRegions.Subtract([output], [detail]) };
        session.Manifest.PendingViewTarget = detail;
        using var overview = new Mat(output.Height + 1, output.Width + 1, MatType.CV_8UC4, new Scalar(20, 40, 60, 255));
        var path = Path.Combine(session.DirectoryPath, "overview.png"); Cv2.ImWrite(path, overview);
        plan.OverviewSha256 = CaptureSession.Hash(path); session.Save();
        game.CancelBeforeNavigation = int.MaxValue;
        using var frame = game.Capture(default); var reopened = CaptureSession.Open(session.DirectoryPath);
        using (var engine = new CaptureEngine(game, reopened, frame, game.InitialArrow, guard, game.Button, _ => { }, game, marker))
            await engine.ContinueSurveyAsync(default);
        Assert.AreEqual("complete", reopened.Manifest.Status);
        Assert.AreEqual(9, game.TravelCount); Assert.IsTrue(reopened.Manifest.CalibrationComplete);
        Assert.AreEqual(6, reopened.Manifest.WorldCalibration!.FitPointCount);
        Assert.AreEqual(3, reopened.Manifest.WorldCalibration.ValidationPointCount);
        Assert.IsFalse(reopened.Manifest.RawCleaned);
        foreach (var tile in originals)
            Assert.AreEqual(tile.Sha256, CaptureSession.Hash(Path.Combine(session.DirectoryPath, "frames", tile.FileName)));
        using var image = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual(new Size(output.Width, output.Height), image.Size());
        Assert.AreEqual(new Vec4b(20, 40, 60, 255), image.At<Vec4b>(200, 4199));
        using var captured = new Mat(image, detail.Cv);
        using var expected = new Mat(game.World, new Rect(400 + crop.X, 300 + crop.Y, crop.Width, crop.Height));
        Assert.AreEqual(0, Cv2.Norm(expected, captured));
    }

    private CaptureSession CreateSession(FakeMap game)
    {
        // This is an independently supplied overview, not an extent inferred from the survey.
        var crop = game.Profile.Crop;
        var regions = Enumerable.Range(0, 65).Select(i =>
        {
            var x = i * 20;
            var top = game.CurvedTop ? (int)(Math.Abs(x - 640) * 180d / 640) : 0;
            var bottom = game.CurvedBottom ? 780 - (int)(Math.Abs(x - 640) * 180d / 640) : 780;
            return new PixelRect(x - 400, top - 300, crop.Width, bottom - top + crop.Height);
        });
        var plan = SurveyPlan.Create(regions, new(1, 0, 0), game.Profile);
        return CaptureSession.Create(root, game.Profile, plan);
    }

    private sealed class FakeMap : IGameDesktop, ICalibrationTelemetry
    {
        public Mat World { get; } = CaptureTests.Terrain(2560, 1500);
        public Mat Button { get; } = CaptureTests.Terrain(180, 50);
        private readonly Mat guard = CaptureTests.Terrain(300, 35);
        public CaptureProfile Profile { get; set; } = new CaptureProfile
        { MapId = "future-dlc-test", Width = 1280, Height = 720, Crop = new(10, 80, 1260, 540), MapGuard = new(10, 665, 300, 35), MaximumFrames = 250, MaximumPixels = 10_000_000, CalibrateCoordinates = false }.WithSafeCaptureArea(new(610, 332, 64, 52));
        public PixelRect InitialArrow => new(610, 332, 64, 52);
        public PixelRect CurrentArrow => new(playerX - cameraX - 30, playerY - cameraY - 28, 64, 52);
        private int cameraX = 400, cameraY = 300, playerX = 1040, playerY = 660;
        public double ResetZoomOnOpen { get; init; } = 1;
        public double Zoom { get; private set; } = 1;
        public int WheelInputs { get; private set; }
        public int ZoomHoverInputs { get; private set; }
        public bool IgnoreUnchangedMousePosition { get; init; }
        private int osX = 1248, osY = 360;
        public void RememberOsPointer(int x, int y) { osX = x; osY = y; }
        private int ViewWidth => (int)Math.Round(1280 / Zoom);
        private int ViewHeight => (int)Math.Round(720 / Zoom);
        private int cursorX = 1248, cursorY = 360;
        private bool mouseMode = true, slid;
        private string mode = "map";
        public int Moves { get; private set; }
        public int TravelCount { get; private set; }
        public int CancelAfterMoves { get; init; } = int.MaxValue;
        public int CancelBeforeNavigation { get; set; } = int.MaxValue;
        public Point PlacementDrift { get; set; }
        public int FirstMoveCrossDrift { get; init; }
        public bool SlideAtLeftEdge { get; init; }
        public bool LeftEdgeSlideObserved => slid;
        public bool CurvedBottom { get; init; }
        public bool CurvedTop { get; init; }
        public bool IgnoreNavigation { get; init; }
        public int MouseMovesDuringSweep { get; private set; }
        public bool HideGuard { get; set; }
        public int HeadingAfterTravel { get; init; }
        public bool RotateEachTravel { get; init; }
        public bool ShowHoverCard { get; init; }
        public bool ShowEdgeIndicators { get; init; }
        public bool ShowRoadPoint { get; init; }
        public bool ShowPlayerPulse { get; init; }
        public int PulseFrames { get; private set; }
        public int EdgePulseFrames { get; private set; }
        private long clockMilliseconds = 1000;
        public int HoverFrames { get; private set; }
        public int EdgeIndicatorFrames { get; private set; }
        public int ReopenParkCount { get; private set; }
        private bool reopened;
        public int Samples { get; private set; }
        public bool IgnoreFirstMapInput { get; init; }
        public int MapInputs { get; private set; }
        public int UnbrakedMapOpens { get; private set; }
        private bool braking;
        public int FailSampleAfter { get; set; } = int.MaxValue;
        public void SetView(int x, int y) { cameraX = x; cameraY = y; cursorX = 1248; cursorY = 360; mouseMode = true; }
        public Task<PositionSample> SampleAsync(DateTimeOffset after, Action check, CancellationToken token)
        {
            Check(token); check(); Assert.AreEqual("driving", mode); Assert.IsTrue(braking);
            if (Samples >= FailSampleAfter) throw new CaptureStoppedException("Simulated telemetry interruption");
            Samples++;
            var world = new AffineTransform(.5, .1, -1500, -.05, -.4, 3500).Inverse().Apply(playerX, playerY);
            return Task.FromResult(new PositionSample(world.X, 40, world.Y, Samples * 100, Samples * 100 + 60,
                (uint)(Samples * 1000), after, after.AddSeconds(1), 60, 0));
        }
        public void Check(CancellationToken token)
        { token.ThrowIfCancellationRequested(); if (Moves >= CancelAfterMoves) throw new OperationCanceledException(); }
        public (int Width, int Height) Size() => (1280, 720);
        public Mat Capture(CancellationToken token)
        {
            Check(token);
            if (mode != "map")
            {
                var result = new Mat(720, 1280, MatType.CV_8UC4, new Scalar(30, 30, 30, 255));
                if (mode == "dialog") using (var area = new Mat(result, new Rect(550, 420, 180, 50))) Button.CopyTo(area);
                return result;
            }
            using var areaOfWorld = new Mat(World, new Rect(cameraX, cameraY, ViewWidth, ViewHeight));
            var image = areaOfWorld.Resize(new Size(1280, 720), interpolation: InterpolationFlags.Area);
            var cx = (int)Math.Round((playerX - cameraX) * Zoom); var cy = (int)Math.Round((playerY - cameraY) * Zoom);
            var points = new[] { new Point(cx - 26 * Zoom, cy + 8 * Zoom), new Point(cx + 14 * Zoom, cy - 24 * Zoom),
                new Point(cx + 10 * Zoom, cy - 2 * Zoom), new Point(cx + 26 * Zoom, cy + 18 * Zoom) };
            if (TravelCount != 0)
            {
                var angle = HeadingAfterTravel * (RotateEachTravel ? TravelCount : 1) * Math.PI / 180;
                points = points.Select(p => new Point((int)Math.Round(cx + (p.X - cx) * Math.Cos(angle) - (p.Y - cy) * Math.Sin(angle)),
                    (int)Math.Round(cy + (p.X - cx) * Math.Sin(angle) + (p.Y - cy) * Math.Cos(angle)))).ToArray();
            }
            Cv2.FillPoly(image, [points], new Scalar(190, 190, 190, 255));
            Cv2.Polylines(image, [points], true, new Scalar(0, 0, 0, 255), Math.Max(1, (int)Math.Round(4 * Zoom)));
            if (ShowEdgeIndicators && (cx < 0 || cy < 0 || cx >= 1280 || cy >= 720))
            {
                PlayerMarkerTests.DrawMarker(image, Math.Clamp(cx, 40, 1240), Math.Clamp(cy, 40, 680), Moves * 17, .45);
                EdgeIndicatorFrames++;
            }
            if (ShowHoverCard && Math.Abs(cursorX - cx) < 50 && Math.Abs(cursorY - cy) < 50)
            {
                Cv2.Rectangle(image, new Rect(cx - 140, cy - 150, 280, 100), new Scalar(230, 50, 160, 255), -1);
                HoverFrames++;
            }
            NavigationTests.DrawCursor(image, cursorX, cursorY);
            if (ShowRoadPoint)
                MapArtifactTests.DrawRoadPoint(image, new(Math.Clamp(cursorX - 230, 120, 1160), Math.Clamp(cursorY + 140, 100, 600)), 1280d / 1920);
            var phase = clockMilliseconds % 3000;
            if (ShowPlayerPulse && phase < 800)
            {
                var offScreen = cx < 0 || cy < 0 || cx >= 1280 || cy >= 720;
                var center = offScreen ? new Point(Math.Clamp(cx, 40, 1240), Math.Clamp(cy, 40, 680)) : new Point(cx, cy);
                Cv2.Circle(image, center, 20 + (int)(phase * .2), new Scalar(190, 210, 190, 255), 1);
                PulseFrames++; if (offScreen) EdgePulseFrames++;
            }
            if (!HideGuard) using (var area = new Mat(image, Profile.MapGuard.Cv)) guard.CopyTo(area);
            return image;
        }
        public Task ParkCursorAsync(CancellationToken token)
        { Check(token); MoveCursor(1248, 360, token); if (reopened) { ReopenParkCount++; reopened = false; } return Task.CompletedTask; }
        public void MoveCursor(int x, int y, CancellationToken token)
        {
            Check(token);
            if (IgnoreUnchangedMousePosition && x == osX && y == osY) return;
            osX = x; osY = y;
            if (Moves > 0 && TravelCount == 0 && mode == "map" && !reopened && x == 640 && y == 360) MouseMovesDuringSweep++;
            cameraX = Math.Clamp(cameraX + PlacementDrift.X, 0, World.Width - ViewWidth);
            cameraY = Math.Clamp(cameraY + PlacementDrift.Y, 0, World.Height - ViewHeight);
            cursorX = x; cursorY = y; mouseMode = true;
        }
        public Task HoldAsync(string key, int milliseconds, CancellationToken token)
        {
            Check(token);
            if (key == "Enter" && mode == "dialog") { CompleteTravel(); return Task.CompletedTask; }
            if (key == "M" && mode == "driving")
            {
                MapInputs++;
                if (IgnoreFirstMapInput && MapInputs == 1) return Task.CompletedTask;
                if (!braking) UnbrakedMapOpens++;
                mode = "map"; reopened = true;
                if (ResetZoomOnOpen != 1)
                {
                    Zoom = ResetZoomOnOpen;
                    cameraX = Math.Clamp(playerX - ViewWidth / 2, 0, World.Width - ViewWidth);
                    cameraY = Math.Clamp(playerY - ViewHeight / 2, 0, World.Height - ViewHeight);
                }
                if (ShowHoverCard) { cursorX = (int)((playerX - cameraX) * Zoom); cursorY = (int)((playerY - cameraY) * Zoom); }
                return Task.CompletedTask;
            }
            if (key == "Escape" && mode == "map") { mode = "driving"; return Task.CompletedTask; }
            if (key == "Space" && mode == "driving") { braking = true; return HoldBrake(token); }
            if (mode != "map") throw new InvalidOperationException("Input was sent outside the map.");
            Assert.AreEqual(1, Zoom, .0001, "Do not navigate or select travel destinations before restoring zoom.");
            if (key == "X") { mode = "dialog"; return Task.CompletedTask; }
            if (Moves >= CancelBeforeNavigation) throw new OperationCanceledException();
            if (IgnoreNavigation) { Moves++; return Task.CompletedTask; }
            // Input mode changes recenter once. Keyboard-only navigation keeps its
            // cursor state; moving the mouse every pulse would restart this transition.
            if (mouseMode)
            {
                var wx = cameraX + cursorX; var wy = cameraY + cursorY;
                cameraX = Math.Clamp(wx - 640, 0, World.Width - 1280);
                cameraY = Math.Clamp(wy - 360, 0, World.Height - 720);
                cursorX = wx - cameraX; cursorY = wy - cameraY; mouseMode = false;
            }
            if (Moves == 0) cameraY = Math.Clamp(cameraY + FirstMoveCrossDrift, 0, World.Height - 720);
            switch (key)
            {
                case "A": cursorX -= milliseconds; break;
                case "D": cursorX += milliseconds; break;
                case "W": cursorY -= milliseconds; break;
                case "S": cursorY += milliseconds; break;
                default: throw new ArgumentException("Unexpected input");
            }
            if (cursorX < 40) { cameraX += cursorX - 40; cursorX = 40; }
            if (cursorX > 1240) { cameraX += cursorX - 1240; cursorX = 1240; }
            if (cursorY < 40) { cameraY += cursorY - 40; cursorY = 40; }
            if (cursorY > 640) { cameraY += cursorY - 640; cursorY = 640; }
            cameraX = Math.Clamp(cameraX, 0, World.Width - 1280);
            cameraY = Math.Clamp(cameraY, 0, World.Height - 720);
            if (CurvedBottom) cameraY = Math.Min(cameraY, 780 - (int)(Math.Abs(cameraX - 640) * 180d / 640));
            if (CurvedTop) cameraY = Math.Max(cameraY, (int)(Math.Abs(cameraX - 640) * 180d / 640));
            if (SlideAtLeftEdge && !slid && cameraX == 0 && key == "A")
            { cameraY += cameraY <= 730 ? 50 : -50; slid = true; }
            Moves++; return Task.CompletedTask;
        }
        public Task ZoomAsync(int steps, CancellationToken token)
        {
            Check(token); Assert.AreEqual("map", mode);
            Assert.AreNotEqual(1d, ResetZoomOnOpen, "A matching map scale must not receive wheel input.");
            if (Math.Abs(cursorX - (playerX - cameraX) * Zoom) < 50 && Math.Abs(cursorY - (playerY - cameraY) * Zoom) < 50) ZoomHoverInputs++;
            var anchorX = cameraX + cursorX / Zoom; var anchorY = cameraY + cursorY / Zoom;
            Zoom = Math.Clamp(Zoom * Math.Pow(1.25, steps), .5, 1);
            cameraX = Math.Clamp((int)Math.Round(anchorX - cursorX / Zoom), 0, World.Width - ViewWidth);
            cameraY = Math.Clamp((int)Math.Round(anchorY - cursorY / Zoom), 0, World.Height - ViewHeight);
            WheelInputs += Math.Abs(steps); return Task.CompletedTask;
        }
        public Task ClickAsync(int x, int y, CancellationToken token)
        {
            Check(token);
            if (mode != "dialog" || x < 550 || x > 730 || y < 420 || y > 470) throw new InvalidOperationException("Wrong dialog click");
            CompleteTravel(); return Task.CompletedTask;
        }
        private void CompleteTravel()
        {
            playerX = cameraX + cursorX; playerY = cameraY + cursorY;
            cameraX = Math.Clamp(playerX - 640, 0, World.Width - 1280); cameraY = Math.Clamp(playerY - 360, 0, World.Height - 720);
            TravelCount++; mode = "driving";
        }
        public Task DelayAsync(int milliseconds, CancellationToken token) { Check(token); clockMilliseconds += milliseconds; return Task.CompletedTask; }
        private async Task HoldBrake(CancellationToken token)
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { braking = false; }
        }
        public void Dispose() { World.Dispose(); Button.Dispose(); guard.Dispose(); }
    }
}
