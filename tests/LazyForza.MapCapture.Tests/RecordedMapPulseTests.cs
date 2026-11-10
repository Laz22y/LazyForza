using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class RecordedMapPulseTests
{
    public TestContext TestContext { get; set; } = null!;

    [DataTestMethod]
    [DataRow("光圈 屏幕内.mp4", true)]
    [DataRow("光圈 屏幕外.mp4", false)]
    [TestCategory("LocalEvidence")]
    public void RecordedPulseWindowsSelectCleanFrames(string fileName, bool playerVisible)
    {
        var path = LocalMapEvidence.PathFor("map-test-evidence", "videos", fileName);
        if (!File.Exists(path)) { Assert.Inconclusive("User-recorded video is not present."); return; }
        var expectedHash = playerVisible ? "C5DB726E11BAD40B48FEC1CCCC08A5AC4234F31D7FACBA3EC3843A24C0A6C5AB"
            : "F91E26DE853FE12D45A9977F5A9B4146EEAA08CD1B153B2352695A3C798806F5";
        if (CaptureSession.Hash(path) != expectedHash) { Assert.Inconclusive("The evidence video has been replaced."); return; }
        using var video = new VideoCapture(path, VideoCaptureAPIs.FFMPEG);
        Assert.IsTrue(video.IsOpened());
        Assert.AreEqual(2560, video.FrameWidth); Assert.AreEqual(1440, video.FrameHeight);
        // Scale the user's 3840x2160 capture rectangle into the recorded video.
        var crop = new PixelRect(136, 160, 2288, 1093);
        var masks = playerVisible
            ? new[] { Vision.PlayerExclusion(new(1210, 590, 110, 85), 2560).Offset(-crop.X, -crop.Y) }
            : Array.Empty<PixelRect>();
        // Measure the spreading player effect independently of the recorded OS
        // pointer and the separate selection reticle elsewhere in the picture.
        var pulseArea = playerVisible ? new Rect(614, 0, 1000, 1000) : new Rect(264, 580, 1000, 513);
        var starts = new[] { 0d, 300, 1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1800, 2800, 3800, 4100, 4400 };
        var windows = starts.Select(start => new Window(start)).ToArray();
        using var frame = new Mat(); using var difference = new Mat(); using var changed = new Mat();
        Mat? baseline = null; var maximumChange = 0; var decoded = 0;
        try
        {
            while (video.Read(frame))
            {
                decoded++; var at = video.PosMsec;
                using var image = Vision.CropAndMask(frame, crop, masks, 0, 0);
                using var gray = Vision.Gray(image);
                baseline ??= gray.Clone();
                Cv2.Absdiff(baseline, gray, difference);
                Cv2.Threshold(difference, changed, 12, 255, ThresholdTypes.Binary);
                using var pulse = new Mat(changed, pulseArea);
                var pixels = Cv2.CountNonZero(pulse); maximumChange = Math.Max(maximumChange, pixels);
                foreach (var window in windows.Where(w => w.AcceptedAt is null && at >= w.NextAt))
                {
                    window.NextAt = at + 80;
                    if (!window.Detector.Add(image)) continue;
                    window.AcceptedAt = at;
                    TestContext.WriteLine($"{fileName}: start {window.Start:F0} ms, accepted {at:F0} ms, changed pixels {pixels}");
                    Assert.IsTrue(pixels < 100,
                        $"Window starting at {window.Start:F0} ms accepted a visible pulse at {at:F0} ms ({pixels} pixels).");
                }
            }
            Assert.IsTrue(decoded >= 300); Assert.IsTrue(maximumChange > 20_000);
            // In the outside recording the mouse starts moving immediately
            // after the second pulse; the clip ends before another quiet window.
            Assert.IsTrue(windows.Where(w => playerVisible || w.Start <= 2800).All(w => w.AcceptedAt is not null),
                "The gate must find clean frames when the recording includes a subsequent quiet window.");
            TestContext.WriteLine($"Accepted {windows.Count(w => w.AcceptedAt is not null)} of {windows.Length} windows; remaining windows were still waiting when the clip ended.");
            TestContext.WriteLine($"Decoded {decoded} frames; maximum pulse change {maximumChange} pixels.");
        }
        finally
        {
            baseline?.Dispose();
            foreach (var window in windows) window.Detector.Dispose();
        }
    }

    private sealed class Window(double start)
    {
        public double Start { get; } = start;
        public double NextAt { get; set; } = start;
        public double? AcceptedAt { get; set; }
        public MapFrameStability Detector { get; } = new();
    }
}
