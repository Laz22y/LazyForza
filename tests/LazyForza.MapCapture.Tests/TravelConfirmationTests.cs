using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCvSharp;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class TravelConfirmationTests
{
    [TestMethod]
    public async Task IgnoredFirstConfirmationRetriesOnlyInTheSameStableDialog()
    {
        using var game = new DialogGame { IgnoreAttempts = 1 };
        await TravelConfirmation.ConfirmAsync(game, game.Profile, game.Guard, game.Button, (_, _) => Assert.Fail(), default);
        Assert.AreEqual(2, game.Confirmations);
        Assert.IsTrue(game.FirstInputAt >= 750);
        Assert.IsTrue(game.Clock - game.LastInputAt >= 750);
    }

    [TestMethod]
    public async Task PersistentConfirmationStopsAfterThreeAttemptsAndRecordsEvidence()
    {
        using var game = new DialogGame { IgnoreAttempts = int.MaxValue }; var recorded = false;
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => TravelConfirmation.ConfirmAsync(game,
            game.Profile, game.Guard, game.Button, (_, frame) => { recorded = true; Assert.IsFalse(frame.Empty()); }, default));
        Assert.AreEqual(3, game.Confirmations); Assert.IsTrue(recorded);
    }

    [DataTestMethod]
    [DataRow("map")]
    [DataRow("loading")]
    public async Task MissingConfirmationNeverSendsEnter(string mode)
    {
        using var game = new DialogGame { Mode = mode };
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => TravelConfirmation.ConfirmAsync(game,
            game.Profile, game.Guard, game.Button, (_, _) => { }, default));
        Assert.AreEqual(0, game.Confirmations);
    }

    [TestMethod]
    public async Task ReturnToMapDoesNotReceiveAnotherConfirmation()
    {
        using var game = new DialogGame { ReturnToMap = true };
        await Assert.ThrowsExactlyAsync<CaptureStoppedException>(() => TravelConfirmation.ConfirmAsync(game,
            game.Profile, game.Guard, game.Button, (_, _) => { }, default));
        Assert.AreEqual(1, game.Confirmations);
    }

    private sealed class DialogGame : IGameDesktop
    {
        public CaptureProfile Profile { get; } = new() { Width = 640, Height = 480, MapGuard = new(10, 420, 300, 35) };
        public Mat Button { get; } = CaptureTests.Terrain(180, 50);
        public Mat Guard { get; } = CaptureTests.Terrain(300, 35);
        public int IgnoreAttempts { get; init; }
        public bool ReturnToMap { get; init; }
        public string Mode { get; init; } = "dialog";
        private bool submitted;
        public int Confirmations { get; private set; }
        public int Clock { get; private set; }
        public int FirstInputAt { get; private set; }
        public int LastInputAt { get; private set; }
        public Mat Capture(CancellationToken token)
        {
            Check(token);
            var frame = new Mat(480, 640, MatType.CV_8UC4, new Scalar(30, 30, 30, 255));
            if (Mode == "map" || submitted && ReturnToMap)
            { using var part = new Mat(frame, Profile.MapGuard.Cv); Guard.CopyTo(part); }
            else if (Mode == "dialog" && !submitted)
            { using var part = new Mat(frame, new Rect(230, 280, 180, 50)); Button.CopyTo(part); }
            return frame;
        }
        public Task HoldAsync(string key, int milliseconds, CancellationToken token)
        {
            Check(token); Assert.AreEqual("Enter", key); Assert.AreEqual("dialog", Mode);
            Assert.IsFalse(submitted, "Never send another confirmation to loading, driving or the map.");
            if (Confirmations == 0) FirstInputAt = Clock;
            Confirmations++; LastInputAt = Clock;
            if (Confirmations > IgnoreAttempts) submitted = true;
            return Task.CompletedTask;
        }
        public void Check(CancellationToken token) => token.ThrowIfCancellationRequested();
        public Task DelayAsync(int milliseconds, CancellationToken token) { Check(token); Clock += milliseconds; return Task.CompletedTask; }
        public (int Width, int Height) Size() => (640, 480);
        public Task ParkCursorAsync(CancellationToken token) => throw new AssertFailedException();
        public void MoveCursor(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public Task ZoomAsync(int steps, CancellationToken token) => throw new AssertFailedException();
        public Task ClickAsync(int x, int y, CancellationToken token) => throw new AssertFailedException();
        public void Dispose() { Button.Dispose(); Guard.Dispose(); }
    }
}
