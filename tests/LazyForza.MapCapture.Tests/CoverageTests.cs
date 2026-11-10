using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class CoverageTests
{
    private string root = null!;
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.CoverageTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.CoverageTests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        Directory.Delete(root, true);
    }

    private CaptureSession Session() => CaptureSession.Create(root, new CaptureProfile
    { Width = 1280, Height = 720, Crop = new(10, 80, 800, 480), MapGuard = new(10, 650, 600, 40), CalibrateCoordinates = false });

    [TestMethod]
    public void SlopingExteriorIsExplicitAndRepairViewsDoNotExpandOutput()
    {
        var session = Session(); using var world = CaptureTests.Terrain(1600, 900);
        foreach (var (x, y, repair) in new[] { (0, 0, false), (500, 100, false), (700, 200, true) })
        {
            using var tile = new Mat(world, new Rect(x, y, 800, 480));
            var added = session.Add(tile, x, y, repair);
            if (added.Index > 0) session.Manifest.Edges.Add(new(0, added.Index, x, y, 100));
        }
        var coverage = MapCoverage.Inspect(session, default);
        Assert.AreEqual(0L, coverage.MissingPixels);
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Mosaic.Build(session, _ => { }, default);
        Assert.AreEqual(1300, session.Manifest.OutputWidth); Assert.AreEqual(580, session.Manifest.OutputHeight);
        using var map = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual((byte)0, map.At<Vec4b>(0, 1299).Item3);
        Assert.AreEqual((byte)0, map.At<Vec4b>(579, 0).Item3);
        Assert.AreEqual(world.At<Vec4b>(500, 1000), map.At<Vec4b>(500, 1000));
        Assert.IsTrue(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public void InteriorGapAndReticleHoleAreFoundBeforeFinalOutput()
    {
        var session = Session(); using var world = CaptureTests.Terrain(1800, 900);
        foreach (var (x, y) in new[] { (0, 0), (1000, 0), (500, 400) })
        {
            using var tile = new Mat(world, new Rect(x, y, 800, 480)).Clone();
            if (x == 0) using (var hole = new Mat(tile, new Rect(50, 80, 90, 90))) hole.SetTo(Scalar.All(0));
            var added = session.Add(tile, x, y, false);
            if (added.Index > 0) session.Manifest.Edges.Add(new(0, added.Index, x, y, 100));
        }
        var coverage = MapCoverage.Inspect(session, default);
        Assert.AreEqual(200L * 400 + 90L * 90, coverage.MissingPixels);
        Assert.IsTrue(coverage.Gaps.Any(g => g.Contains(60, 90)));
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
        Assert.IsFalse(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public void CoverageInspectionChecksActualPixelsEvenIfTheCachedMaskSaysCovered()
    {
        var session = Session(); using var image = CaptureTests.Terrain(800, 480);
        var tile = session.Add(image, 0, 0, false);
        using (var hole = new Mat(image, new Rect(35, 70, 120, 40))) hole.SetTo(Scalar.All(0));
        Cv2.ImWrite(Path.Combine(session.DirectoryPath, "frames", tile.FileName), image);
        var coverage = MapCoverage.Inspect(session, default);
        Assert.AreEqual(4800L, coverage.MissingPixels);
        Assert.IsTrue(coverage.Gaps.Any(r => r.Contains(100, 90)));
    }

    [TestMethod]
    public void SuccessfulCleanupRemovesOnlyRegisteredDiagnosticImages()
    {
        var session = Session(); using var tile = CaptureTests.Terrain(800, 480);
        session.Add(tile, 0, 0, false);
        session.RecordDiagnostic("sample", new { Message = "saved" }, tile, tile);
        var keep = Path.Combine(session.DirectoryPath, "my-original.png"); File.WriteAllText(keep, "keep");
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Mosaic.Build(session, _ => { }, default);
        Assert.IsFalse(File.Exists(Path.Combine(session.DirectoryPath, "diagnostic.png")));
        Assert.IsFalse(File.Exists(Path.Combine(session.DirectoryPath, "diagnostic-reference.png")));
        Assert.IsTrue(File.Exists(keep));
    }

    [TestMethod]
    public void RepairTargetsRemainInsideMissingPixelsOfAnLShapedGap()
    {
        var session = Session(); using var tile = CaptureTests.Terrain(800, 480);
        using (var top = new Mat(tile, new Rect(10, 10, 120, 20))) top.SetTo(Scalar.All(0));
        using (var left = new Mat(tile, new Rect(10, 10, 20, 120))) left.SetTo(Scalar.All(0));
        session.Add(tile, 0, 0, false);
        var check = MapCoverage.Inspect(session, default);
        Assert.IsTrue(check.MissingPixels > 0); Assert.IsTrue(check.Gaps.Count > 0);
        foreach (var gap in check.Gaps)
            Assert.AreEqual((byte)0, tile.At<Vec4b>(gap.Y + gap.Height / 2, gap.X + gap.Width / 2).Item3);
    }
}
