using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;
using System.Text.Json;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class RegistrationGraphTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NativeLoopClosureCorrectsTheWholeLongPath()
    {
        var manifest = new CaptureManifest();
        for (var i = 0; i < 400; i++)
        {
            manifest.Tiles.Add(new(i, $"tile-{i:D6}.png", "", i * 20.05, i * .03, false));
            if (i > 0) manifest.Edges.Add(new(i - 1, i, 20, 0, 100));
        }
        manifest.Edges.Add(new(0, 399, 7980, 0, 100));
        Mosaic.Optimize(manifest);
        foreach (var tile in manifest.Tiles)
        {
            Assert.AreEqual(tile.Index * 20d, tile.X, .0001);
            Assert.AreEqual(0d, tile.Y, .0001);
        }
    }

    [TestMethod]
    public void LegacyMovementSumsAreReplacedByNativeEdgesWithoutChangingImages()
    {
        var root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.GraphTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var profile = new CaptureProfile { Width = 1280, Height = 720, Crop = new(10, 80, 800, 480),
                MapGuard = new(10, 650, 600, 40), CalibrateCoordinates = false };
            var session = CaptureSession.Create(root, profile);
            using var world = CaptureTests.Terrain(1400, 480);
            for (var i = 0; i < 3; i++)
            {
                using var image = new Mat(world, new Rect(i * 300, 0, 800, 480));
                session.Add(image, i * 310, i * 2, false, i == 0 ? null : new(i - 1, i, 310, 2, 100));
            }
            session.Manifest.NativeRegistrationVersion = 0;
            session.Manifest.InitialPlayerExclusion = session.Manifest.CurrentPlayerExclusion = new(120, 100, 40, 40);
            session.Manifest.CalibrationTargets = [new(1, 2, 1000, 200, false)]; session.Save();
            var hashes = session.Manifest.Tiles.Select(t => t.Sha256).ToArray();
            MapRegistration.EnsureNativeConnections(session, _ => { }, default);
            Assert.AreEqual(1, session.Manifest.NativeRegistrationVersion);
            for (var i = 0; i < 3; i++)
            {
                Assert.AreEqual(i * 300d, session.Manifest.Tiles[i].X, .00001);
                Assert.AreEqual(0d, session.Manifest.Tiles[i].Y, .00001);
                Assert.AreEqual(hashes[i], CaptureSession.Hash(Path.Combine(session.DirectoryPath, "frames", session.Manifest.Tiles[i].FileName)));
            }
            Assert.AreEqual(session.Manifest.InitialPlayerExclusion, session.Manifest.CurrentPlayerExclusion,
                "An initial player anchored to tile zero must not move with the current camera correction.");
            Assert.AreEqual(980d, session.Manifest.CalibrationTargets[0].X, .00001);
            Assert.AreEqual(196d, session.Manifest.CalibrationTargets[0].Y, .00001);
            Assert.IsTrue(File.Exists(Path.Combine(session.DirectoryPath, "session-before-native-registration.json")));
        }
        finally
        {
            if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.GraphTests") + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void ConflictingLoopCannotPartiallyReplaceSavedPositions()
    {
        var m = new CaptureManifest { Tiles = [new(0, "a", "a", 0, 0, false), new(1, "b", "b", 500, 0, false), new(2, "c", "c", 1000, 0, false)],
            Edges = [new(0, 1, 500, 0, 100), new(1, 2, 500, 0, 100)], CurrentPlayerExclusion = new(100, 100, 40, 40) };
        var tiles = m.Tiles.ToArray(); var edges = m.Edges.ToArray(); var player = m.CurrentPlayerExclusion;
        Assert.ThrowsExactly<InvalidDataException>(() => MapRegistration.Apply(m, m.Edges.Append(new(0, 2, 1030, 0, 100))));
        CollectionAssert.AreEqual(tiles, m.Tiles.ToArray()); CollectionAssert.AreEqual(edges, m.Edges.ToArray());
        Assert.AreEqual(player, m.CurrentPlayerExclusion);
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedSurveyLoopClosureRestoresEveryOverlapWithoutChangingSources()
    {
        var review = LocalMapEvidence.PathFor("map-drift-review-20261107");
        var path = LocalMapEvidence.PathFor("map-capture", "fh6-japan-20261107-172313-2c20ee90");
        var snapshot = Path.Combine(review, "session.json"); var audit = Path.Combine(review, "edges.json");
        if (!File.Exists(snapshot) || !File.Exists(audit) || !Directory.Exists(Path.Combine(path, "frames")))
            Assert.Inconclusive("The recorded survey is unavailable.");
        Assert.AreEqual("605ADC4CA78D0A76BE9A068F4F5374AFBA08E3C2053055AD61296F9B14BA1F11", CaptureSession.Hash(snapshot));
        var manifest = JsonSerializer.Deserialize<CaptureManifest>(File.ReadAllText(snapshot), CaptureJson.Options)!;
        var session = CaptureSession.Open(path); var measured = new List<RegistrationEdge>();
        using var data = JsonDocument.Parse(File.ReadAllText(audit));
        foreach (var item in data.RootElement.EnumerateArray())
        {
            var from = item.GetProperty("From").GetInt32(); var to = item.GetProperty("To").GetInt32();
            if (item.TryGetProperty("Failure", out _))
            {
                using var a = session.Load(manifest.Tiles[from]); using var b = session.Load(manifest.Tiles[to]);
                var old = manifest.Edges.Single(e => e.From == from && e.To == to);
                var actual = MapRegistration.Measure(a, b, old.Dx, old.Dy);
                measured.Add(new(from, to, actual.X, actual.Y, actual.Inliers));
            }
            else measured.Add(new(from, to, item.GetProperty("Dx").GetDouble(), item.GetProperty("Dy").GetDouble(), item.GetProperty("Inliers").GetInt32()));
        }
        var closing = measured.Single(e => e.From == 191 && e.To == 286);
        Assert.AreEqual(11.5, Math.Abs(manifest.Tiles[286].Y - manifest.Tiles[191].Y - closing.Dy), .01);
        MapRegistration.Apply(manifest, measured);
        foreach (var tile in manifest.Tiles)
            Assert.AreEqual(tile.Sha256, CaptureSession.Hash(Path.Combine(path, "frames", tile.FileName)));
        foreach (var edge in manifest.Edges)
        {
            var from = manifest.Tiles[edge.From]; var to = manifest.Tiles[edge.To];
            using var a = session.Load(from, false); using var b = session.Load(to, false);
            Vision.VerifyPlacement(a, b, Math.Round(to.X) - Math.Round(from.X), Math.Round(to.Y) - Math.Round(from.Y));
        }
        TestContext.WriteLine($"Verified {manifest.Tiles.Count} original hashes and {manifest.Edges.Count} native image seams; no source task was saved.");
    }
}
