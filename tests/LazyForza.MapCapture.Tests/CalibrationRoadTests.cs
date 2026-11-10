using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class CalibrationRoadTests
{
    [TestMethod]
    [TestCategory("LocalEvidence")]
    public void RecordedRoadsRemainEligibleWhileTheNineOldBrightPixelCandidatesAreChecked()
    {
        var directory = LocalMapEvidence.PathFor("map-capture", "fh6-japan-20261107-172313-2c20ee90");
        if (!File.Exists(Path.Combine(directory, "frames", "tile-000376.png")))
        { Assert.Inconclusive("Local map evidence is absent."); return; }
        var source = CaptureSession.Open(directory);
        var samples = new[] { (324, 256, 132, false), (230, 2888, 252, false), (422, 2652, 964, false),
            (281, 464, 732, false), (45, 1380, 892, false), (88, 1488, 704, false),
            (376, 1308, 200, true), (262, 916, 704, false), (67, 1776, 860, true) };
        foreach (var (index, x, y, road) in samples)
        {
            using var image = source.Load(source.Manifest.Tiles[index]);
            var candidates = CalibrationPlanner.RoadCandidates(image, 3840);
            if (road) Assert.IsTrue(candidates.Any(p => Math.Abs(p.X - x) + Math.Abs(p.Y - y) < 240), $"Known paved road in tile {index}.");
            else Assert.IsFalse(candidates.Any(p => Math.Abs(p.X - x) + Math.Abs(p.Y - y) < 25), $"Non-road bright patch in tile {index}.");
        }
    }

    [TestMethod]
    public void RoadSelectionRejectsSnowFoamAndSmallBrightBuildings()
    {
        using var image = new Mat(600, 1000, MatType.CV_8UC4, new Scalar(40, 80, 50, 255));
        Cv2.Line(image, new(50, 500), new(950, 500), Scalar.All(255), 8);
        Cv2.Line(image, new(650, 50), new(900, 350), Scalar.All(255), 8);
        Cv2.Rectangle(image, new Rect(40, 40, 250, 250), Scalar.All(255), -1);
        for (var i = 0; i < 12; i++) Cv2.Circle(image, new(350 + i * 20, 100), 6, new Scalar(245, 255, 250, 255), -1);
        Cv2.Rectangle(image, new Rect(340, 220, 55, 25), Scalar.All(255), -1);
        var points = CalibrationPlanner.RoadCandidates(image, 1920);
        Assert.IsTrue(points.Any(p => Math.Abs(p.Y - 500) < 5));
        Assert.IsTrue(points.Any(p => p.X > 650 && p.Y < 360));
        Assert.IsFalse(points.Any(p => p.X < 600 && p.Y < 400));
    }
}
