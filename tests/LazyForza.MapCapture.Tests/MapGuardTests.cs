using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class MapGuardTests
{
    private static Mat Bar(byte background)
    {
        var result = new Mat(80, 960, MatType.CV_8UC4, new Scalar(background, background, background, 255));
        for (var i = 0; i < 6; i++)
        {
            var x = 10 + i * 160;
            Cv2.Rectangle(result, new Rect(x, 18, 68, 44), Scalar.Black, -1);
            Cv2.Rectangle(result, new Rect(x + 5, 23, 58, 34), Scalar.White, -1);
            Cv2.PutText(result, (i + 1).ToString(), new(x + 21, 49), HersheyFonts.HersheySimplex, .8, Scalar.Black, 2);
            Cv2.PutText(result, "Map", new(x + 75, 49), HersheyFonts.HersheySimplex, .65, Scalar.White, 2);
        }
        return result;
    }

    [TestMethod]
    public void BrightTerrainBehindTheBarDoesNotChangeOpaqueKeycaps()
    {
        using var template = Bar(60); using var snow = Bar(215);
        Assert.IsTrue(Vision.MatchesAt(snow, new(0, 0, 960, 80), template));
    }

    [TestMethod]
    public void MissingOrDimmedKeysMustNotAuthorizeMapInput()
    {
        using var template = Bar(60); using var missing = Bar(215);
        using (var area = new Mat(missing, new Rect(0, 0, 640, 80))) area.SetTo(Scalar.All(215));
        Assert.IsFalse(Vision.MatchesAt(missing, new(0, 0, 960, 80), template));
        using var dimmed = new Mat(); template.ConvertTo(dimmed, template.Type(), .55);
        Assert.IsFalse(Vision.MatchesAt(dimmed, new(0, 0, 960, 80), template));
        missing.SetTo(Scalar.White);
        Assert.IsFalse(Vision.MatchesAt(missing, new(0, 0, 960, 80), template));
    }

    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void CapturedSnowFailureIsStillTheCalibratedMap()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var directory = Path.Combine(root?.FullName ?? "", "artifacts", "map-capture", "fh6-japan-20261107-165238-b3a0fbb2");
        if (!File.Exists(Path.Combine(directory, "diagnostic.png"))) { Assert.Inconclusive("Local FH6 failure frame is not present."); return; }
        if (CaptureSession.Hash(Path.Combine(directory, "diagnostic.png")) != "B4403AAECF5B53600B11F53CD1A4CBC79D6A4D7F363ABB1EC1910A74421A00C5")
        { Assert.Inconclusive("The task has replaced its original failure evidence."); return; }
        using var template = Cv2.ImRead(Path.Combine(directory, "map-guard.png"), ImreadModes.Unchanged);
        using (var gray = Vision.Gray(template)) Assert.AreEqual(6, MapGuardMatcher.FindKeys(gray).Count);
        var region = new PixelRect(120, 1965, 2300, 95);
        foreach (var file in new[] { "diagnostic-reference.png", "diagnostic.png" })
        {
            using var frame = Cv2.ImRead(Path.Combine(directory, file), ImreadModes.Unchanged);
            Assert.IsTrue(Vision.MatchesAt(frame, region, template), file + ": only the terrain behind the controls changed.");
            using var dimmed = new Mat(); frame.ConvertTo(dimmed, frame.Type(), .55);
            Assert.IsFalse(Vision.MatchesAt(dimmed, region, template), "A darkened underlying map must not authorize input into a dialog.");
            using var actualBar = new Mat(frame, region.Cv);
            foreach (var scale in new[] { 2d / 3, .5, 1d / 3 })
            {
                using var resizedTemplate = template.Resize(new Size(), scale, scale, InterpolationFlags.Area);
                using var resizedBar = actualBar.Resize(new Size(), scale, scale, InterpolationFlags.Area);
                Assert.IsTrue(Vision.MatchesAt(resizedBar, new(0, 0, resizedBar.Width, resizedBar.Height), resizedTemplate),
                    $"{file} at scale {scale:F3}");
            }
        }
    }
}
