using System.Runtime.InteropServices;
using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class CaptureTests
{
    private string root = null!;
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        var resolved = Path.GetFullPath(root);
        if (!resolved.StartsWith(Path.Combine(Path.GetTempPath(), "LazyForza.MapCapture.Tests") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected test directory.");
        Directory.Delete(resolved, true);
    }

    internal static Mat Terrain(int width, int height)
    {
        var image = new Mat(height, width, MatType.CV_8UC4); var random = new Random(514);
        var bytes = new byte[width * height * 4]; random.NextBytes(bytes);
        for (var i = 0; i < bytes.Length; i += 4) { bytes[i] = (byte)(bytes[i] / 2); bytes[i + 1] = (byte)(60 + bytes[i + 1] / 2); bytes[i + 2] = (byte)(bytes[i + 2] / 2); bytes[i + 3] = 255; }
        Marshal.Copy(bytes, 0, image.Data, bytes.Length);
        for (var i = 0; i < 180; i++) Cv2.Line(image, new(random.Next(width), random.Next(height)), new(random.Next(width), random.Next(height)), Scalar.All(255), 2);
        return image;
    }

    private static CaptureProfile Profile(string id = "fh6-japan") => new()
    { MapId = id, Width = 1280, Height = 720, Crop = new(10, 80, 800, 480), MapGuard = new(10, 650, 600, 40), MaximumPixels = 20_000_000, CalibrateCoordinates = false };

    [TestMethod]
    public async Task ProgressSaveSurvivesBriefWindowsReaderAndRemainsAtomic()
    {
        var path = Path.Combine(root, "progress.json");
        CaptureSession.WriteJson(path, new { Count = 1 });
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var started = new ManualResetEventSlim();
        var writer = Task.Run(() => { started.Set(); CaptureSession.WriteJson(path, new { Count = 2 }); });
        try
        {
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
            await Task.Delay(150); // Exercise real Windows sharing, not a simulated retry.
            Assert.IsFalse(writer.IsCompleted, "A brief reader must not abort or partially replace the progress record.");
            using var before = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            Assert.AreEqual(1, before.RootElement.GetProperty("count").GetInt32());
        }
        finally { reader.Dispose(); await writer; }
        using var after = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        Assert.AreEqual(2, after.RootElement.GetProperty("count").GetInt32());
        Assert.AreEqual(0, Directory.GetFiles(root, "*.tmp").Length);
    }

    [TestMethod]
    public void PersistentReaderPreservesOldRecordAndReportsFailure()
    {
        var path = Path.Combine(root, "progress.json");
        CaptureSession.WriteJson(path, new { Count = 1 });
        var original = File.ReadAllBytes(path);
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Exception? failure = null;
        try { CaptureSession.WriteJson(path, new { Count = 2 }); }
        catch (Exception error) { failure = error; }
        Assert.IsTrue(failure is IOException or UnauthorizedAccessException);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        Assert.AreEqual(1, Directory.GetFiles(root, "*.tmp").Length, "The complete replacement remains available after a persistent failure.");
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void InterruptedFrameConnectionRequiresRealNativePixelOverlap(bool matching)
    {
        var session = CaptureSession.Create(root, Profile());
        using var world = Terrain(1100, 480);
        using var first = new Mat(world, new Rect(0, 0, 800, 480));
        using var second = new Mat(world, new Rect(matching ? 300 : 0, 0, 800, 480));
        session.Add(first, 0, 0, false); session.Add(second, 300, 0, false);
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true; session.Save();
        if (!matching)
        {
            Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
            Assert.IsFalse(session.Manifest.RawCleaned); return;
        }
        Mosaic.Build(session, _ => { }, default);
        Assert.IsTrue(session.Manifest.RawCleaned);
        using var actual = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual(world.Size(), actual.Size()); Assert.AreEqual(0, Cv2.Norm(world, actual));
    }

    [TestMethod]
    public void FrameAndConnectionArePublishedInOneProgressRecord()
    {
        var session = CaptureSession.Create(root, Profile()); using var image = Terrain(800, 480);
        session.Add(image, 0, 0, false);
        session.Add(image, 10, 0, false, new(0, 1, 10, 0, 100));
        var saved = CaptureSession.Open(session.DirectoryPath).Manifest;
        Assert.AreEqual(2, saved.Tiles.Count); Assert.AreEqual(1, saved.Edges.Count);
        Assert.AreEqual(1, saved.Edges[0].To);
    }

    [TestMethod]
    public void NewCoordinateSessionsUseVersionTwoAndLegacyImageSessionsStillOpen()
    {
        var legacy = CaptureSession.Create(root, Profile("legacy")); legacy.Manifest.FormatVersion = 1; legacy.Save();
        Assert.AreEqual(1, CaptureSession.Open(legacy.DirectoryPath).Manifest.FormatVersion);
        var calibrated = CaptureSession.Create(root, Profile("calibrated") with { CalibrateCoordinates = true });
        Assert.AreEqual(3, CaptureSession.Open(calibrated.DirectoryPath).Manifest.FormatVersion);
        calibrated.Manifest.FormatVersion = 2;
        calibrated.Manifest.CalibrationRequired = false;
        Assert.ThrowsExactly<InvalidDataException>(calibrated.Save);
    }

    [TestMethod]
    public void CleanupRequiresIntactCoordinateMetadataAndKeepsCalibrationEvidence()
    {
        var known = CalibrationTests.KnownCalibration();
        var session = CaptureSession.Create(root, known.Profile);
        using var terrain = Terrain(known.Profile.Crop.Width, known.Profile.Crop.Height);
        session.Add(terrain, -200, -300, false);
        using var thumbnail = new Mat(terrain, new Rect(0, 0, 80, 60));
        foreach (var point in known.CalibrationPoints)
        {
            var evidence = session.SaveCalibrationEvidence(point.TargetId, thumbnail);
            session.Manifest.CalibrationPoints.Add(point with { EvidenceFile = evidence.FileName, EvidenceSha256 = evidence.Sha256 });
        }
        session.Manifest.CalibrationTargets = known.CalibrationTargets;
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true; session.Save();
        byte[] metadata = [];
        var metadataPath = Path.Combine(session.DirectoryPath, "map.json");
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, message =>
        {
            if (!message.StartsWith("地图已保存", StringComparison.Ordinal)) return;
            metadata = File.ReadAllBytes(metadataPath); File.AppendAllText(metadataPath, "changed");
        }, default));
        var raw = Path.Combine(session.DirectoryPath, "frames", "tile-000000.png"); Assert.IsTrue(File.Exists(raw));
        File.WriteAllBytes(metadataPath, metadata);
        var evidencePath = Path.Combine(session.DirectoryPath, "calibration", session.Manifest.CalibrationPoints[0].EvidenceFile);
        var bytes = File.ReadAllBytes(evidencePath); File.AppendAllText(evidencePath, "changed");
        Assert.ThrowsExactly<InvalidDataException>(() => session.CleanupRaw(default)); Assert.IsTrue(File.Exists(raw));
        File.WriteAllBytes(evidencePath, bytes); session.CleanupRaw(default);
        Assert.IsFalse(File.Exists(raw)); Assert.IsTrue(File.Exists(evidencePath)); Assert.IsTrue(session.Manifest.RawCleaned);
    }

    [TestMethod]
    public void RegistrationFindsTranslationAndIgnoresMaskedMarker()
    {
        using var world = Terrain(1500, 900);
        using var a = new Mat(world, new Rect(100, 100, 1000, 600)).Clone();
        using var b = new Mat(world, new Rect(350, 175, 1000, 600)).Clone();
        using (var mask = new Mat(a, new Rect(450, 160, 160, 140))) mask.SetTo(Scalar.All(0));
        var result = Vision.Register(a, b);
        Assert.AreEqual(250, result.X, .25); Assert.AreEqual(75, result.Y, .25);
        Assert.IsTrue(result.Inliers >= 24);
    }

    [TestMethod]
    public void RegistrationUsesSmallerPatchesBesideMarkerInNarrowOverlap()
    {
        using var world = Terrain(1088, 1000);
        using var before = new Mat(world, new Rect(0, 0, 1088, 524)).Clone();
        using var after = new Mat(world, new Rect(0, 314, 1088, 524));
        using (var mask = new Mat(before, new Rect(387, 160, 313, 250))) mask.SetTo(Scalar.All(0));
        var result = Vision.Register(before, after);
        Assert.AreEqual(0, result.X, .25); Assert.AreEqual(314, result.Y, .25);
    }

    [TestMethod]
    public void RegistrationRejectsZoomAndTexturelessFrames()
    {
        using var image = Terrain(1000, 600); using var zoomed = new Mat();
        using var transform = Cv2.GetRotationMatrix2D(new Point2f(500, 300), 0, 1.08);
        Cv2.WarpAffine(image, zoomed, transform, image.Size());
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.Register(image, zoomed));
        using var empty = new Mat(image.Size(), MatType.CV_8UC4, Scalar.All(100));
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.Register(empty, empty));
    }

    [TestMethod]
    public void RegistrationConfirmsStationaryImage()
    {
        using var image = Terrain(1000, 600); var result = Vision.Register(image, image);
        Assert.AreEqual(0, result.X); Assert.AreEqual(0, result.Y);
    }

    [TestMethod]
    public void RegistrationAt4kScaleReturnsNativePixelDisplacement()
    {
        using var world = Terrain(4400, 2400);
        using var before = new Mat(world, new Rect(0, 0, 3688, 1640));
        using var after = new Mat(world, new Rect(613, 411, 3688, 1640));
        var result = Vision.Register(before, after);
        Assert.AreEqual(613, result.X, .25); Assert.AreEqual(411, result.Y, .25);
    }

    [DataTestMethod]
    [DataRow(1d, 0d)]
    [DataRow(1.01, 0d)]
    [DataRow(1d, .8)]
    [TestCategory("LocalEvidence")]
    public void RecordedSparseForestStepRequiresNativeAgreementAndRejectsZoomOrRotation(double scale, double angle)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        var evidence = Path.Combine(directory?.FullName ?? "", "artifacts", "map-capture", "registration-check-20261108");
        if (!File.Exists(Path.Combine(evidence, "reference.png")))
        { Assert.Inconclusive("Local FH6 registration evidence is absent."); return; }
        using var before = Cv2.ImRead(Path.Combine(evidence, "reference.png"), ImreadModes.Unchanged);
        using var full = Cv2.ImRead(Path.Combine(evidence, "next.png"), ImreadModes.Unchanged);
        using var cursor = new MapCursor(); var location = cursor.Locate(full);
        var crop = new PixelRect(204, 240, 3432, 1640);
        using var after = Vision.CropAndMask(full, crop, [location.Exclusion(3840).Offset(-crop.X, -crop.Y)], 0, 0);
        if (scale != 1 || angle != 0)
        {
            using var transform = Cv2.GetRotationMatrix2D(new Point2f(after.Width / 2f, after.Height / 2f), angle, scale);
            using var changed = new Mat(); Cv2.WarpAffine(after, changed, transform, after.Size());
            Assert.ThrowsExactly<InvalidDataException>(() => Vision.Register(before, changed)); return;
        }
        var actual = Vision.Register(before, after);
        Assert.AreEqual(148, actual.X); Assert.AreEqual(1096, actual.Y);
        Assert.IsTrue(actual.Inliers < 24 && actual.Inliers >= 12, "This pair must exercise sparse coarse features.");
        Assert.AreEqual(0, actual.Error);
        Vision.VerifyPlacement(before, after, actual.X, actual.Y);
        Assert.ThrowsExactly<InvalidDataException>(() => Vision.VerifyPlacement(before, after, actual.X + 4, actual.Y));
    }

    [TestMethod]
    public void PngStreamingRoundTripAndCorruptionDetection()
    {
        var path = Path.Combine(root, "test.png"); var row = new byte[80 * 4];
        for (var i = 0; i < row.Length; i += 4) { row[i] = 240; row[i + 1] = 100; row[i + 2] = 30; row[i + 3] = 255; }
        using (var writer = new StreamingPng(path, 80, 50)) for (var y = 0; y < 50; y++) writer.WriteRow(row);
        StreamingPng.Verify(path, 80, 50, default);
        using var decoded = Cv2.ImRead(path, ImreadModes.Unchanged);
        Assert.AreEqual(new Vec4b(30, 100, 240, 255), decoded.At<Vec4b>(0, 0));
        var bytes = File.ReadAllBytes(path); bytes[50] ^= 0x80; File.WriteAllBytes(path, bytes);
        Assert.ThrowsExactly<InvalidDataException>(() => StreamingPng.Verify(path, 80, 50, default));
    }

    [TestMethod]
    public void IncompletePngAndTransparentPixelsAreRejected()
    {
        var incomplete = Path.Combine(root, "short.png");
        using (var writer = new StreamingPng(incomplete, 20, 2)) writer.WriteRow(new byte[80]);
        Assert.ThrowsExactly<InvalidDataException>(() => StreamingPng.Verify(incomplete, 20, 2, default));
        var transparent = Path.Combine(root, "alpha.png");
        using (var writer = new StreamingPng(transparent, 20, 2)) { writer.WriteRow(new byte[80]); writer.WriteRow(new byte[80]); }
        Assert.ThrowsExactly<InvalidDataException>(() => StreamingPng.Verify(transparent, 20, 2, default));
    }

    [TestMethod]
    public void StitchRepairsHoleThenDeletesOnlyOwnedFrames()
    {
        var session = CaptureSession.Create(root, Profile("future-dlc"));
        using var world = Terrain(1300, 780);
        var positions = new[] { (0, 0), (500, 0), (0, 300), (500, 300), (0, 0) };
        foreach (var (x, y) in positions)
        {
            using var tile = new Mat(world, new Rect(x, y, 800, 480)).Clone();
            if (session.Manifest.Tiles.Count == 0) using (var hole = new Mat(tile, new Rect(80, 80, 100, 100))) hole.SetTo(Scalar.All(0));
            var added = session.Add(tile, x, y, session.Manifest.Tiles.Count == 4);
            if (added.Index > 0) session.Manifest.Edges.Add(new(0, added.Index, x, y, 80));
        }
        var keep = Path.Combine(session.DirectoryPath, "frames", "my-photo.png"); File.WriteAllText(keep, "keep");
        var outside = Path.Combine(root, "personal.db"); File.WriteAllText(outside, "keep");
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Mosaic.Build(session, _ => { }, default);
        using var result = Cv2.ImRead(Path.Combine(session.DirectoryPath, "map.png"), ImreadModes.Unchanged);
        Assert.AreEqual(world.Size(), result.Size()); Assert.AreEqual(0, Cv2.Norm(world, result));
        Assert.IsTrue(session.Manifest.RawCleaned); Assert.IsTrue(File.Exists(keep)); Assert.IsTrue(File.Exists(outside));
        Assert.AreEqual(0, Directory.GetFiles(Path.Combine(session.DirectoryPath, "frames"), "tile-*.png").Length);
        Assert.AreEqual("future-dlc", CaptureSession.Open(session.DirectoryPath).Manifest.Profile.MapId);
    }

    [TestMethod]
    public void MissingCoveragePreservesOriginals()
    {
        var session = CaptureSession.Create(root, Profile()); using var image = Terrain(800, 480);
        using (var hole = new Mat(image, new Rect(10, 10, 20, 20))) hole.SetTo(Scalar.All(0));
        session.Add(image, 0, 0, false); session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Build(session, _ => { }, default));
        Assert.IsTrue(File.Exists(Path.Combine(session.DirectoryPath, "frames", "tile-000000.png")));
        Assert.IsFalse(File.Exists(Path.Combine(session.DirectoryPath, "map.png")));
        Assert.ThrowsExactly<InvalidOperationException>(() => session.CleanupRaw(default));
    }

    [TestMethod]
    public void CorruptFinalCannotTriggerCleanup()
    {
        var session = CaptureSession.Create(root, Profile()); using var image = Terrain(800, 480);
        session.Add(image, 0, 0, false); session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        session.Manifest.Status = "complete"; session.Manifest.MapSha256 = "bad";
        File.WriteAllText(Path.Combine(session.DirectoryPath, "map.png"), "corrupt");
        Assert.ThrowsExactly<InvalidDataException>(() => session.CleanupRaw(default));
        Assert.IsTrue(File.Exists(Path.Combine(session.DirectoryPath, "frames", "tile-000000.png")));
    }

    [TestMethod]
    public void TraversalAndForeignDirectoriesAreRejected()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => CaptureSession.Create(root, Profile("../release")));
        var session = CaptureSession.Create(root, Profile()); using var image = Terrain(800, 480);
        var tile = session.Add(image, 0, 0, false);
        Assert.ThrowsExactly<InvalidDataException>(() => session.Load(tile with { FileName = "../../personal.png" }));
        File.WriteAllText(Path.Combine(session.DirectoryPath, ".map-capture-owner"), "foreign");
        Assert.ThrowsExactly<InvalidDataException>(() => session.Save());
    }

    [TestMethod]
    public void GraphRejectsDisconnectedOrConflictingRegions()
    {
        var m = new CaptureManifest(); m.Tiles.Add(new(0, "tile-000000.png", "", 0, 0, false)); m.Tiles.Add(new(1, "tile-000001.png", "", 100, 0, false));
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Optimize(m));
        m.Edges.Add(new(0, 1, 100, 0, 50)); m.Edges.Add(new(0, 1, 130, 0, 50));
        Assert.ThrowsExactly<InvalidDataException>(() => Mosaic.Optimize(m));
    }

    [TestMethod]
    public void RepeatedDialogButtonsAreNotClickable()
    {
        using var button = Terrain(120, 40); using var frame = new Mat(400, 500, MatType.CV_8UC4, Scalar.All(50));
        using (var area = new Mat(frame, new Rect(50, 50, 120, 40))) button.CopyTo(area);
        Assert.IsNotNull(Vision.FindTemplate(frame, button));
        using (var area = new Mat(frame, new Rect(250, 250, 120, 40))) button.CopyTo(area);
        Assert.IsNull(Vision.FindTemplate(frame, button));
    }

    [TestMethod]
    public void MapGuardIgnoresTerrainUnderTranslucentBar()
    {
        using var before = new Mat(80, 900, MatType.CV_8UC4, new Scalar(30, 40, 20, 255));
        using var after = new Mat(80, 900, MatType.CV_8UC4, new Scalar(100, 70, 60, 255));
        Cv2.PutText(before, "ENTER ROUTE   ESC MAP   X TRAVEL", new(20, 50), HersheyFonts.HersheySimplex, 1, Scalar.All(255), 2);
        Cv2.PutText(after, "ENTER ROUTE   ESC MAP   X TRAVEL", new(20, 50), HersheyFonts.HersheySimplex, 1, Scalar.All(255), 2);
        Assert.IsTrue(Vision.MatchesAt(after, new(0, 0, 900, 80), before));
        after.SetTo(new Scalar(20, 20, 20, 255));
        Cv2.PutText(after, "ENTER ACCEPT   ESC CANCEL", new(20, 50), HersheyFonts.HersheySimplex, 1, Scalar.All(255), 2);
        Assert.IsFalse(Vision.MatchesAt(after, new(0, 0, 900, 80), before));
    }

    [TestMethod]
    public void CleanupCanResumeAfterCancellationAndChecksAllRawFilesBeforeDeleting()
    {
        var session = CaptureSession.Create(root, Profile()); using var image = Terrain(800, 480);
        session.Add(image, 0, 0, false); session.Add(image, 0, 0, true);
        session.Manifest.Edges.Add(new(0, 1, 0, 0, 100));
        session.Manifest.SurveyComplete = session.Manifest.RepairComplete = true;
        using var cancellation = new CancellationTokenSource();
        Assert.ThrowsExactly<OperationCanceledException>(() => Mosaic.Build(session, text =>
        { if (text.Contains("清理", StringComparison.Ordinal)) cancellation.Cancel(); }, cancellation.Token));
        Assert.AreEqual("complete", session.Manifest.Status);
        var second = Path.Combine(session.DirectoryPath, "frames", "tile-000001.png"); var bytes = File.ReadAllBytes(second);
        File.WriteAllText(second, "corrupt");
        Assert.ThrowsExactly<InvalidDataException>(() => session.CleanupRaw(default));
        Assert.IsTrue(File.Exists(Path.Combine(session.DirectoryPath, "frames", "tile-000000.png")));
        File.WriteAllBytes(second, bytes);
        var reopened = CaptureSession.Open(session.DirectoryPath); reopened.CleanupRaw(default);
        Assert.IsTrue(reopened.Manifest.RawCleaned);
        Assert.IsTrue(File.Exists(Path.Combine(session.DirectoryPath, "map.json")));
    }
}
