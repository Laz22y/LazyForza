using System.Text.Json;
using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class CompositeTests
{
    private string root = null!;
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.CompositeTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.CompositeTests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        Directory.Delete(root, true);
    }

    private CaptureSession Create(bool detailHole = false, bool overviewHole = false)
    {
        var profile = new CaptureProfile { Width = 1280, Height = 720, Crop = new(10, 80, 800, 480),
            MapGuard = new(10, 650, 600, 40), CalibrateCoordinates = false };
        var plan = new SurveyPlan { Location = new(.25, 100, 100), RequiredRegions = [new(-100, -30, 1000, 580)],
            RectangularOutput = true, Targets = [new() { Region = new(-100, -30, 1000, 580) }] };
        var session = CaptureSession.Create(root, profile, plan);
        using var source = new Mat(480, 800, MatType.CV_8UC4, new Scalar(50, 100, 150, 255));
        if (detailHole) using (var hole = new Mat(source, new Rect(100, 100, 10, 10))) hole.SetTo(Scalar.All(0));
        session.Add(source, 0, 0, false);
        var bounds = new PixelRect(-50, -20, 900, 520);
        var detail = new PixelRect(0, 0, 650, 480);
        session.Manifest.Composite = new() { OutputBounds = bounds, DetailRegions = [detail], BackgroundRegions = MapRegions.Subtract([bounds], [detail]) };
        using var overview = new Mat(300, 400, MatType.CV_8UC4, new Scalar(20, 40, 60, 255));
        if (overviewHole) using (var hole = new Mat(overview, new Rect(85, 93, 5, 5))) hole.SetTo(Scalar.All(0));
        var path = Path.Combine(session.DirectoryPath, "overview.png"); Cv2.ImWrite(path, overview);
        plan.OverviewSha256 = CaptureSession.Hash(path);
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true; session.Save();
        return session;
    }

    [TestMethod]
    public void ExportFillsOnlySelectedBackgroundAndKeepsNativePixelsAndRawFiles()
    {
        var session = Create(); var original = session.Manifest.Tiles[0];
        session.Manifest.Composite!.VerifyBackground(session, default);
        Assert.AreEqual(0L, MapCoverage.Inspect(session, default).MissingPixels);
        Assert.AreEqual(0, session.Manifest.SurveyPlan!.Missing(session, false).Count);
        Mosaic.Build(session, _ => { }, default);
        using var image = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual(new Size(900, 520), image.Size());
        Assert.AreEqual(new Vec4b(20, 40, 60, 255), image.At<Vec4b>(0, 0));
        Assert.AreEqual(new Vec4b(50, 100, 150, 255), image.At<Vec4b>(200, 750), "Native content wins even inside an allowed background region.");
        Assert.AreEqual(-50, session.Manifest.OriginX); Assert.AreEqual(-20, session.Manifest.OriginY);
        Assert.IsFalse(session.Manifest.RawCleaned);
        Assert.AreEqual(original.Sha256, CaptureSession.Hash(Path.Combine(session.DirectoryPath, "frames", original.FileName)));
        using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(session.DirectoryPath, "map.json")));
        Assert.AreEqual(5, metadata.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.AreEqual(900L * 520 - 800L * 480, metadata.RootElement.GetProperty("imageComposition").GetProperty("overviewPixels").GetInt64());
        Assert.AreEqual(session.Manifest.Composite!.OutputBounds, CaptureSession.Open(session.DirectoryPath).Manifest.Composite!.OutputBounds);
    }

    [TestMethod]
    public void InteriorHoleIsStillRequiredAndCannotBeHiddenByOverview()
    {
        var session = Create(detailHole: true);
        Assert.AreEqual(100L, MapCoverage.Inspect(session, default).MissingPixels);
        Assert.AreEqual(100L, MapRegions.Area(session.Manifest.SurveyPlan!.Missing(session, false)));
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
        Assert.IsFalse(File.Exists(Path.Combine(session.DirectoryPath, "map.png")));
        Assert.IsFalse(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public void MissingOverviewPixelsCannotBecomeSolidOrCompletedMap()
    {
        var session = Create(overviewHole: true);
        Assert.ThrowsExactly<InvalidDataException>(() => session.Manifest.Composite!.VerifyBackground(session, default));
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
        Assert.IsTrue(session.Manifest.MissingPixels > 0);
        Assert.IsFalse(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public void ChangedOverviewAndOverlappingQualityRegionsAreRejected()
    {
        var session = Create();
        File.AppendAllText(Path.Combine(session.DirectoryPath, "overview.png"), "changed");
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
        session.Manifest.Composite!.BackgroundRegions.Add(new(10, 10, 10, 10));
        Assert.ThrowsExactly<InvalidDataException>(() => session.Manifest.Composite.Validate(session.Manifest));
    }

    [TestMethod]
    public void ExplicitExteriorVoidRemainsTransparentAndIsRecordedInMetadata()
    {
        var session = Create(overviewHole: true); var prior = session.Manifest.Composite!;
        var empty = new PixelRect(-50, -20, 30, 30);
        session.Manifest.Composite = new() { OutputBounds = prior.OutputBounds, DetailRegions = prior.DetailRegions,
            BackgroundRegions = MapRegions.Subtract(prior.BackgroundRegions, [empty]), TransparentRegions = [empty] };
        session.Manifest.Composite.VerifyBackground(session, default);
        Mosaic.Build(session, _ => { }, default);
        using var image = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual((byte)0, image.At<Vec4b>(0, 0).Item3);
        Assert.AreEqual((byte)255, image.At<Vec4b>(40, 0).Item3);
        Assert.AreEqual("complete", session.Manifest.Status); Assert.IsFalse(session.Manifest.RawCleaned);
        using var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(session.DirectoryPath, "map.json")));
        Assert.AreEqual(1, metadata.RootElement.GetProperty("imageComposition").GetProperty("transparentRegions").GetArrayLength());
        StreamingPng.Verify(Path.Combine(session.DirectoryPath, "map.png"), image.Width, image.Height, default, MapCoverage.ImageBands(session.Manifest));
    }
}
