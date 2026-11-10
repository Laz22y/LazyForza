using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class DrivingMapTests
{
    [TestMethod]
    public async Task IgnoredMapKeyRequiresFreshCoordinatesAndKeepsBrakeUntilMapAppears()
    {
        using var game = new DrivingGame { IgnoreInputs = 1 };
        using var result = await Open(game);
        Assert.AreEqual(2, game.MapInputs); Assert.AreEqual(2, game.Samples);
        Assert.AreEqual(2, result.Position!.X);
        Assert.IsTrue(game.MapObservedWithBrake); Assert.IsFalse(game.Braking);
    }

    [TestMethod]
    public async Task LateMapDuringRetrySamplingNeverReceivesAnotherMapKey()
    {
        using var game = new DrivingGame { IgnoreInputs = 1, MapDuringRetrySample = true };
        using var result = await Open(game);
        Assert.AreEqual(1, game.MapInputs); Assert.AreEqual(1, result.Position!.X);
        Assert.IsFalse(game.Braking);
    }

    [TestMethod]
    public async Task MissingDrivingTelemetryPreventsRetry()
    {
        using var game = new DrivingGame { IgnoreInputs = 1, RetryTelemetryUnavailable = true };
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => Open(game));
        Assert.AreEqual(1, game.MapInputs); Assert.IsFalse(game.Braking);
    }

    [TestMethod]
    public async Task PersistentIgnoredKeysHaveFiniteAttemptsAndKeepFailureImage()
    {
        using var game = new DrivingGame { IgnoreInputs = int.MaxValue }; var recorded = false;
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => DrivingMap.OpenAsync(game, game.Profile,
            game.Guard, game.Button, game, _ => { }, (_, frame) => { recorded = true; Assert.IsFalse(frame.Empty()); }, default));
        Assert.AreEqual(3, game.MapInputs); Assert.AreEqual(3, game.Samples);
        Assert.IsTrue(recorded); Assert.IsFalse(game.Braking);
    }

    [TestMethod]
    public async Task SlowMapAnimationDoesNotCauseToggleOrBrakeRelease()
    {
        using var game = new DrivingGame { MapDelay = 4000 };
        using var result = await Open(game);
        Assert.AreEqual(1, game.MapInputs); Assert.IsTrue(game.MapObservedWithBrake);
        Assert.IsFalse(game.Braking);
    }

    [TestMethod]
    public async Task CancellationReleasesBrake()
    {
        using var game = new DrivingGame { IgnoreInputs = int.MaxValue, CancelOpening = true };
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => Open(game));
        Assert.AreEqual(1, game.MapInputs); Assert.IsFalse(game.Braking);
    }

    [DataTestMethod]
    [DataRow("map")]
    [DataRow("dialog")]
    public async Task MenuWithoutSampleDoesNotReceiveDrivingInput(string mode)
    {
        using var game = new DrivingGame { Mode = mode };
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => Open(game));
        Assert.AreEqual(0, game.MapInputs); Assert.AreEqual(0, game.Samples); Assert.IsFalse(game.Braking);
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task ImageOnlyCaptureDoesNotRetryWithoutDrivingEvidence(int ignored)
    {
        using var game = new DrivingGame { IgnoreInputs = ignored, RequireBrake = false };
        async Task<DrivingMapFrame> OpenImageOnly() => await DrivingMap.OpenAsync(game, game.Profile,
            game.Guard, game.Button, null, _ => { }, (_, _) => { }, default);
        if (ignored == 0)
        { using var result = await OpenImageOnly(); Assert.IsNull(result.Position); }
        else await Assert.ThrowsExactlyAsync<CaptureStoppedException>(OpenImageOnly);
        Assert.AreEqual(1, game.MapInputs); Assert.AreEqual(0, game.Samples); Assert.IsFalse(game.Braking);
    }

    private static Task<DrivingMapFrame> Open(DrivingGame game) => DrivingMap.OpenAsync(game, game.Profile,
        game.Guard, game.Button, game, _ => { }, (_, _) => { }, default);

    private sealed class DrivingGame : IGameDesktop, ICalibrationTelemetry
    {
        public CaptureProfile Profile { get; } = new() { Width = 640, Height = 480, MapGuard = new(10, 420, 300, 35) };
        public Mat Guard { get; } = CaptureTests.Terrain(300, 35);
        public Mat Button { get; } = CaptureTests.Terrain(180, 50);
        public string Mode { get; init; } = "driving";
        public int IgnoreInputs { get; init; }
        public int MapDelay { get; init; }
        public bool MapDuringRetrySample { get; init; }
        public bool RetryTelemetryUnavailable { get; init; }
        public bool CancelOpening { get; init; }
        public bool RequireBrake { get; init; } = true;
        public int MapInputs { get; private set; }
        public int Samples { get; private set; }
        public bool Braking { get; private set; }
        public bool MapObservedWithBrake { get; private set; }
        private int clock;
        private int mapAt = int.MaxValue;
        public Mat Capture(CancellationToken token)
        {
            Check(token); var frame = new Mat(480, 640, MatType.CV_8UC4, new Scalar(30, 30, 30, 255));
            if (Mode == "map" || clock >= mapAt)
            {
                MapObservedWithBrake |= Braking;
                using var part = new Mat(frame, Profile.MapGuard.Cv); Guard.CopyTo(part);
            }
            else if (Mode == "dialog")
            { using var part = new Mat(frame, new Rect(230, 280, 180, 50)); Button.CopyTo(part); }
            return frame;
        }
        public Task<PositionSample> SampleAsync(DateTimeOffset after, Action check, CancellationToken token)
        {
            Check(token); Samples++; Assert.IsTrue(Braking);
            if (Samples > 1 && MapDuringRetrySample) mapAt = clock;
            check();
            if (Samples > 1 && RetryTelemetryUnavailable) throw new CaptureStoppedException("No live driving telemetry");
            return Task.FromResult(new PositionSample(Samples, 0, 10, Samples * 20, Samples * 20 + 19,
                (uint)(Samples * 1000), after, after.AddSeconds(1), 20, 0));
        }
        public Task HoldAsync(string key, int milliseconds, CancellationToken token)
        {
            Check(token);
            if (key == "Space") { Braking = true; return HoldBrake(token); }
            Assert.AreEqual("M", key); Assert.AreEqual("driving", Mode);
            Assert.AreEqual(RequireBrake, Braking);
            Assert.IsTrue(clock < mapAt, "Do not toggle an already open map.");
            Assert.AreEqual(250, milliseconds);
            if (++MapInputs > IgnoreInputs) mapAt = clock + MapDelay;
            return Task.CompletedTask;
        }
        private async Task HoldBrake(CancellationToken token)
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Braking = false; }
        }
        public void Check(CancellationToken token) => token.ThrowIfCancellationRequested();
        public Task DelayAsync(int milliseconds, CancellationToken token)
        {
            Check(token); clock += milliseconds;
            if (CancelOpening && MapInputs > 0) throw new OperationCanceledException();
            return Task.CompletedTask;
        }
        public (int Width, int Height) Size() => (640, 480);
        public Task ParkCursorAsync(CancellationToken token) => throw new AssertFailedException();
        public void MoveCursor(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public Task ZoomAsync(int steps, CancellationToken token) => throw new AssertFailedException();
        public Task ClickAsync(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public void Dispose() { Guard.Dispose(); Button.Dispose(); }
    }
}
