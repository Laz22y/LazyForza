using System.Text.Json;
using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class OverviewRecordingTests
{
    private string root = null!;
    [TestInitialize] public void Initialize() => root = Path.Combine(Path.GetTempPath(), "LazyForza.OverviewRecording.Tests", Guid.NewGuid().ToString("N"));
    [TestCleanup] public void Cleanup()
    {
        var resolved = Path.GetFullPath(root);
        if (!resolved.StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.OverviewRecording.Tests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
    }

    [TestMethod]
    public void ContinuousMovementWithoutStationaryFramesExtendsInBothDirections()
    {
        using var world = CaptureTests.Terrain(2000, 1300);
        using var atlas = new OverviewAtlas("japan", 1);
        using var recorder = new OverviewRecorder(atlas);
        for (var i = 0; i <= 12; i++)
        {
            using var frame = new Mat(world, new Rect(800 - i * 50, 600 - i * 30, 1000, 600));
            recorder.Push(frame, TimeSpan.FromMilliseconds(i * 125));
        }
        recorder.Finish();
        Assert.AreEqual(1600, atlas.Image.Width); Assert.AreEqual(960, atlas.Image.Height);
        Assert.AreEqual(13, recorder.Progress.Tracked); Assert.IsTrue(recorder.Progress.Saved < 13);
        Assert.IsTrue(atlas.HasExpandedCoverage);
        using var expected = new Mat(world, new Rect(200, 240, 1600, 960));
        using var valid = Vision.ValidMask(atlas.Image, atlas.Image.Size());
        Assert.AreEqual(0, Cv2.Norm(expected, atlas.Image, NormTypes.L1, valid));
    }

    [TestMethod]
    public void BadFrameCanRecoverButPersistentFailureStopsWithEvidence()
    {
        using var world = CaptureTests.Terrain(1700, 800);
        using var first = new Mat(world, new Rect(0, 0, 1000, 600));
        using var next = new Mat(world, new Rect(120, 0, 1000, 600));
        using var bad = new Mat(first.Size(), MatType.CV_8UC4, new Scalar(60, 80, 60, 255));
        using var atlas = new OverviewAtlas("japan", 1); using var recorder = new OverviewRecorder(atlas);
        recorder.Push(first, TimeSpan.Zero);
        Assert.AreEqual("reconnecting", recorder.Push(bad, TimeSpan.FromMilliseconds(125)).State);
        Assert.AreEqual("recording", recorder.Push(next, TimeSpan.FromMilliseconds(250)).State);
        recorder.Push(bad, TimeSpan.FromSeconds(1));
        var error = Assert.ThrowsExactly<CaptureStoppedException>(() => recorder.Push(bad, TimeSpan.FromSeconds(3)));
        StringAssert.Contains(error.Message, "登记已暂停"); Assert.IsNotNull(recorder.Progress.Detail);
        Assert.IsFalse(atlas.HasExpandedCoverage);
        Assert.ThrowsExactly<InvalidDataException>(atlas.Confirm);
    }

    [TestMethod]
    public void ReopenedAtlasRelocatesBeforeExtendingAndKeepsPriorPixels()
    {
        using var world = CaptureTests.Terrain(1800, 1000);
        using var a = new Mat(world, new Rect(200, 200, 1000, 600));
        using var b = new Mat(world, new Rect(450, 200, 1000, 600));
        string path;
        using (var atlas = new OverviewAtlas("japan", 1)) { atlas.Add(a); atlas.Add(b); path = atlas.Save(root); }
        using var loaded = OverviewAtlas.Open(path); using var recorder = new OverviewRecorder(loaded);
        recorder.Push(a, TimeSpan.Zero);
        using var c = new Mat(world, new Rect(50, 100, 1000, 600));
        recorder.Push(c, TimeSpan.FromMilliseconds(125)); recorder.Finish();
        Assert.AreEqual(1400, loaded.Image.Width); Assert.AreEqual(700, loaded.Image.Height);
        Assert.AreEqual(world.At<Vec4b>(250, 1400), loaded.Image.At<Vec4b>(150, 1350));
    }

    [TestMethod]
    public void RectangularRangeIncludesUnseenCornersAndCannotExcludeThem()
    {
        using var world = CaptureTests.Terrain(1700, 1000);
        using var first = new Mat(world, new Rect(0, 0, 1000, 600));
        using var second = new Mat(world, new Rect(400, 300, 1000, 600));
        using var atlas = new OverviewAtlas("japan", 1); atlas.Add(first); atlas.Add(second);
        atlas.RequireRectangle(); atlas.Confirm();
        Assert.AreEqual(new PixelRect(0, 0, 1400, 900), atlas.Record.RequiredRegions.Single());
        Assert.IsTrue(MapRegions.Subtract(atlas.Record.RequiredRegions, atlas.Record.SeenRegions).Count > 0);
        Assert.ThrowsExactly<InvalidOperationException>(() => atlas.Select(new(0, 700, 100, 100), false));
        using var reopened = OverviewAtlas.Open(atlas.Save(root)); Assert.IsTrue(reopened.Record.RectangularCoverage);
        var profile = new CaptureProfile { CalibrateCoordinates = false };
        var plan = SurveyPlan.Create(reopened.Record.RequiredRegions, new(.5, 0, 0), profile, rectangularOutput: true);
        Assert.AreEqual(new PixelRect(0, 0, 2800, 1800), plan.RequiredRegions.Single());
        var session = CaptureSession.Create(root, profile, plan);
        Assert.ThrowsExactly<InvalidOperationException>(() => plan.ExcludeUncaptured(session, new(0, 700, 100, 100)));
        Assert.AreEqual(plan.RequiredRegions.Single(), MapCoverage.Layout(session.Manifest).Bands.Single());
    }

    [TestMethod]
    public void ProgressNoticeStaysOutsideMapPixelsAndMapGuardAt4k()
    {
        var profile = new CaptureProfile().WithSafeCaptureArea();
        var place = OverviewProgressWindow.FindSpace(profile, 540, 87);
        Assert.IsNotNull(place); Assert.IsFalse(place.Intersects(profile.Crop)); Assert.IsFalse(place.Intersects(profile.MapGuard));
        place.Validate(profile.Width, profile.Height);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    public async Task ActualCaptureLoopRecordsManualMotionAndWritesReasonForEnd(int scale)
    {
        using var game = new ManualMap(scale); using var setup = game.Render(0);
        var arrow = PlayerMarker.SelectNear(setup, 600 * scale, 370 * scale);
        using var atlas = new OverviewAtlas("manual", 1d / scale);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var error = await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => OverviewCapture.RunAsync(game,
            game.Profile, setup, arrow, atlas, root, _ => game.Processed(), timeout.Token));
        Assert.AreEqual("模拟手动登记结束", error.Message);
        Assert.IsTrue(atlas.Image.Width >= game.Profile.Crop.Width / scale + 600, "All input frames move; no pause is supplied.");
        Assert.IsTrue(atlas.Record.RecordedViews >= 3);
        var run = Directory.GetDirectories(Path.Combine(root, "overview-runs")).Single();
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(run, "recording.json")));
        Assert.AreEqual("模拟手动登记结束", record.RootElement.GetProperty("reason").GetString());
        Assert.AreEqual(12, record.RootElement.GetProperty("progress").GetProperty("tracked").GetInt32());
        Assert.IsTrue(File.ReadAllLines(Path.Combine(run, "events.jsonl")).Length >= 12);
        Assert.AreEqual(1, Directory.GetFiles(Path.Combine(root, "profiles"), "*.png").Length);
    }

    [TestMethod]
    public void RectangleRequiresEveryCornerAndPreservesNativePixelsInFinishedPng()
    {
        var profile = new CaptureProfile
        { MapId = "rectangle", Width = 1280, Height = 720, Crop = new(200, 100, 800, 480), MapGuard = new(10, 660, 600, 40), CalibrateCoordinates = false };
        var plan = SurveyPlan.Create([new(0, 0, 1200, 720)], new(1, 0, 0), profile, rectangularOutput: true);
        var session = CaptureSession.Create(root, profile, plan);
        using var world = CaptureTests.Terrain(1200, 720);
        var positions = new[] { new Point(0, 0), new Point(400, 0), new Point(0, 240), new Point(400, 240) };
        for (var i = 0; i < positions.Length; i++)
        {
            if (i == 3)
            {
                Assert.IsTrue(MapCoverage.Inspect(session, default).MissingPixels > 0);
                Assert.IsTrue(plan.Missing(session, false).Any(r => r.Contains(1100, 650)));
                Assert.ThrowsExactly<InvalidOperationException>(() => session.CleanupRaw(default));
            }
            var p = positions[i]; using var tile = new Mat(world, new Rect(p.X, p.Y, 800, 480));
            session.Add(tile, p.X, p.Y, false);
            if (i > 0) session.Manifest.Edges.Add(new(0, i, p.X, p.Y, 100));
        }
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true; session.Save();
        Mosaic.Build(session, _ => { }, default);
        using var output = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual(world.Size(), output.Size()); Assert.AreEqual(0, Cv2.Norm(world, output, NormTypes.L1));
        Assert.AreEqual(0L, session.Manifest.MissingPixels); Assert.IsTrue(session.Manifest.RawCleaned);
    }

    private sealed class ManualMap(int scale) : IGameDesktop
    {
        private readonly Mat world = CaptureTests.Terrain(2300, 900);
        private readonly Mat guard = CaptureTests.Terrain(400, 36);
        private TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int frames;
        public CaptureProfile Profile { get; } = new()
        { MapId = "manual", Width = 1280 * scale, Height = 720 * scale, Crop = new(96 * scale, 100 * scale, 1088 * scale, 500 * scale),
            MapGuard = new(20 * scale, 665 * scale, 400 * scale, 36 * scale), CalibrateCoordinates = false };
        public Mat Render(int frame)
        {
            var result = new Mat(world, new Rect(frame * 60, 80, 1280, 720)).Clone();
            PlayerMarkerTests.DrawMarker(result, 600 - frame * 60, 370, frame * 11);
            NavigationTests.DrawCursor(result, 1240, 350);
            using (var bar = new Mat(result, new Rect(20, 665, 400, 36))) guard.CopyTo(bar);
            if (scale != 1) Cv2.Resize(result, result, new Size(1280 * scale, 720 * scale), interpolation: InterpolationFlags.Nearest);
            return result;
        }
        public Mat Capture(CancellationToken token)
        {
            Check(token); if (frames == 12) throw new CaptureStoppedException("模拟手动登记结束");
            signal = new(TaskCreationOptions.RunContinuationsAsynchronously); return Render(frames++);
        }
        public void Processed() => signal.TrySetResult();
        public Task DelayAsync(int milliseconds, CancellationToken token) => signal.Task.WaitAsync(token);
        public void Check(CancellationToken token) => token.ThrowIfCancellationRequested();
        public (int Width, int Height) Size() => (1280 * scale, 720 * scale);
        public Task ParkCursorAsync(CancellationToken token) => throw new AssertFailedException("Manual recording must not move input.");
        public void MoveCursor(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public Task HoldAsync(string key, int milliseconds, CancellationToken token) => throw new AssertFailedException();
        public Task ZoomAsync(int steps, CancellationToken token) => throw new AssertFailedException();
        public Task ClickAsync(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public void Dispose() { world.Dispose(); guard.Dispose(); }
    }
}
