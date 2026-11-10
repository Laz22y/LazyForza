using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class MapZoomTests
{
    [DataTestMethod]
    [DataRow(-40)]
    [DataRow(15)]
    [DataRow(0)]
    public void FeedbackRestoresOriginalScaleWithoutAssumingWheelStepSize(int level)
    {
        var controller = new MapZoomControl(); var calls = 0;
        while (true)
        {
            var steps = controller.Next(Math.Pow(1.035, level));
            if (steps == 0) break;
            Assert.IsTrue(++calls <= 32); Assert.IsTrue(Math.Abs(steps) <= 6);
            level += steps;
        }
        Assert.AreEqual(0, level);
    }

    [TestMethod]
    public void FeedbackHandlesFasterPixelGrowthNearMaximumZoom()
    {
        var controller = new MapZoomControl(); var remaining = 25; var calls = 0;
        while (true)
        {
            var steps = controller.Next(1 / (1 + remaining * .115));
            if (steps == 0) break;
            Assert.IsTrue(++calls <= 10); remaining -= steps;
        }
        Assert.AreEqual(0, remaining);
    }

    [TestMethod]
    public void UnresponsiveOrUnreachableZoomStopsWithinFiniteInputBudget()
    {
        var frozen = new MapZoomControl(); var attempts = 0;
        Assert.ThrowsExactly<CaptureStoppedException>(() => { while (true) { frozen.Next(.25); attempts++; } });
        Assert.IsTrue(attempts <= 4);
        var unreachable = new MapZoomControl(); var level = 0; attempts = 0;
        Assert.ThrowsExactly<CaptureStoppedException>(() =>
        {
            while (true) { level += unreachable.Next(.98 * Math.Pow(1.1, level)); attempts++; }
        });
        Assert.IsTrue(attempts <= 32);
    }

    [DataTestMethod]
    [DataRow(1920, 1080)]
    [DataRow(210, 245)]
    [DataRow(3620, 1850)]
    public void MouseAnchorStaysInsideMapAndAwayFromPlayer(int x, int y)
    {
        var profile = new CaptureProfile { Width = 3840, Height = 2160, Crop = new(204, 240, 3432, 1640) };
        foreach (var direction in new[] { -1, 1 })
        {
            var pointer = MapZoom.Anchor(profile, new(1, 0, 0), new(x - profile.Crop.X, y - profile.Crop.Y), direction);
            Assert.IsTrue(profile.Crop.Contains(pointer.X, pointer.Y));
            Assert.IsTrue(Math.Sqrt(Math.Pow(pointer.X - x, 2) + Math.Pow(pointer.Y - y, 2)) > 240);
        }
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ZoomCanReplaceAnOffscreenReferenceAndDiagnosesTheCurrentFrame(bool loseTerrain)
    {
        using var world = CaptureTests.Terrain(2600, 1000);
        using var initial = world.Resize(new Size(1300, 500), 0, 0, InterpolationFlags.Area);
        using var right = new Mat(world, new Rect(1300, 250, 1300, 500));
        using var next = loseTerrain ? new Mat(500, 1300, MatType.CV_8UC4, new Scalar(10, 20, 30, 255))
            : right.Clone();
        TileRecord[] tiles = [new(0, "", "", 0, 250, false), new(1, "", "", 1300, 250, false)];
        using var references = new MapZoomReferences(tiles, tile =>
        {
            using var part = new Mat(world, new Rect((int)tile.X, (int)tile.Y, 1300, 500));
            return part.Clone();
        }, null);
        var before = references.Measure(initial, default);
        Assert.AreEqual(0, before.TileIndex); Assert.AreEqual(.5, before.Location.Scale, .002);
        Assert.ThrowsExactly<InvalidDataException>(() => MapZoom.Measure(references.Image!, next));
        using var game = new ZoomGame(next);
        var profile = new CaptureProfile { Width = 1300, Height = 500, Crop = new(0, 0, 1300, 500) };
        var diagnosed = false;
        async Task<Mat> Restore() => await MapZoom.RestoreAsync(game, profile, initial, references,
            t => Task.FromResult(game.Capture(t)), (frame, _) => frame.Clone(), _ => { }, _ => { },
            (_, frame) => { diagnosed = true; Assert.AreEqual(0, Cv2.Norm(next, frame)); }, default);
        if (loseTerrain)
        {
            await Assert.ThrowsExactlyAsync<InvalidDataException>(Restore);
            Assert.IsTrue(diagnosed); Assert.AreEqual(1, game.WheelCalls);
        }
        else
        {
            using var result = await Restore();
            Assert.AreEqual(0, Cv2.Norm(next, result)); Assert.AreEqual(1, references.TileIndex);
            Assert.AreEqual(1, game.WheelCalls); Assert.IsFalse(diagnosed);
        }
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedEastCoastZoomChoosesTerrainNearTheDestination()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", "zoom-reference-check-20261108");
        if (!File.Exists(Path.Combine(path, "initial.png"))) { Assert.Inconclusive("Local FH6 evidence is not present."); return; }
        using var frame = Cv2.ImRead(Path.Combine(path, "initial.png"), ImreadModes.Unchanged);
        using var current = new Mat(frame, new Rect(204, 240, 3432, 1640));
        TileRecord[] tiles = [new(602, "602.png", "", 3927.7538, -6106.4514, false),
            new(209, "209.png", "", 9954.9841, -5562.8481, false), new(265, "265.png", "", 12281.4523, -4938.4013, false)];
        using var references = new MapZoomReferences(tiles, t => Cv2.ImRead(Path.Combine(path, t.FileName), ImreadModes.Unchanged),
            new(12733.4523, -4582.4013));
        var measured = references.Measure(current, default);
        Assert.AreEqual(209, measured.TileIndex); Assert.AreEqual(.25, measured.Location.Scale, .002);
    }

    private sealed class ZoomGame(Mat next) : IGameDesktop
    {
        public int WheelCalls { get; private set; }
        public void Check(CancellationToken token) => token.ThrowIfCancellationRequested();
        public (int Width, int Height) Size() => (next.Width, next.Height);
        public Mat Capture(CancellationToken token) { Check(token); return next.Clone(); }
        public Task ParkCursorAsync(CancellationToken token) => Task.CompletedTask;
        public void MoveCursor(int x, int y, CancellationToken token) => Check(token);
        public Task ZoomAsync(int steps, CancellationToken token) { Check(token); WheelCalls++; return Task.CompletedTask; }
        public Task DelayAsync(int milliseconds, CancellationToken token) => Task.CompletedTask;
        public Task HoldAsync(string key, int milliseconds, CancellationToken token) => throw new AssertFailedException("Unexpected keyboard input.");
        public Task ClickAsync(int x, int y, CancellationToken token) => throw new AssertFailedException("Unexpected click.");
        public void Dispose() { }
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedFh6ReopenMeasuresFourfoldZoomResetFromTerrain()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var path = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", "fh6-japan-20261106-213738-ddb77385");
        if (!File.Exists(Path.Combine(path, "diagnostic.png"))) { Assert.Inconclusive("Local FH6 evidence is not present."); return; }
        using var reference = Cv2.ImRead(Path.Combine(path, "frames", "tile-000000.png"), ImreadModes.Unchanged);
        using var frame = Cv2.ImRead(Path.Combine(path, "diagnostic.png"), ImreadModes.Unchanged);
        using var current = new Mat(frame, new Rect(204, 240, 3432, 1640));
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.Register(reference, current));
        var measured = MapZoom.Measure(reference, current);
        Assert.AreEqual(.25, measured.Scale, .003);
        Assert.AreEqual(1299, measured.X, 3); Assert.AreEqual(614, measured.Y, 3);
        Assert.IsTrue(new MapZoomControl().Next(measured.Scale) > 0);
    }
}
