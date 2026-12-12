using System.Threading.Channels;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class MapFootprintIntegrationTests
{
    [TestMethod]
    [DataRow(TrackWorld.Japan)]
    [DataRow(TrackWorld.Dlc1)]
    [DataRow(TrackWorld.Dlc2)]
    public async Task RecordingRequiresConsentFlushesOnPauseAndNeverSubscribesToReplay(string worldId)
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-map-integration-" + Guid.NewGuid());
        try
        {
            var directories = new DataDirectoryService(root);
            using (var setup = new LazyForzaStore(directories.DatabasePath))
                setup.SetWorldsForNextStartup(new(worldId, true, true));
            using var store = new LazyForzaStore(directories.DatabasePath);
            var feed = new Feed();
            await using (var recorder = new FootprintRecorder(feed, store, directories, TelemetrySourceKind.Live, _ => { }))
            {
                await recorder.InitializeAsync(); Assert.AreEqual(0, feed.Subscriptions);
                await recorder.ConfigureAsync(true, false); Assert.AreEqual(1, feed.Subscriptions);
                for (var i = 0; i < 50; i++) feed.Publish(i);
                await WaitAsync(() => feed.Pending == 0);
                await recorder.ConfigureAsync(true, true);
                await WaitAsync(() => store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Count == 1);
                var summary = store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Single();
                Assert.AreEqual(49, summary.DistanceMeters, .001);
                await recorder.ConfigureAsync(true, false);
                for (var i = 60; i < 90; i++) feed.Publish(i);
                await WaitAsync(() => feed.Pending == 0);
                await recorder.ConfigureAsync(false, false);
                Assert.AreEqual(1, feed.Disposals);
                await recorder.ConfigureAsync(true, false);
                Assert.AreEqual(2, feed.Subscriptions);
            }
            Assert.AreEqual(2, feed.Disposals);
            var history = store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue);
            Assert.HasCount(2, history); Assert.AreEqual(78, history.Sum(s => s.DistanceMeters), .001);
            Assert.IsTrue(history.All(s => s.MapId == worldId && s.CoordinateRevision == TrackWorld.CoordinateRevision(worldId)));
            foreach (var id in store.Worlds.EnabledWorlds())
                Assert.HasCount(id == worldId ? 2 : 0, store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, worldId: id));
            Assert.IsTrue(history.All(s => File.Exists(FootprintFile.ResolvePath(directories.FootprintsPath, s.RelativePath))));
            var replay = new Feed();
            await using var ignored = new FootprintRecorder(replay, store, directories, TelemetrySourceKind.Replay, _ => { });
            await ignored.InitializeAsync(); await ignored.ConfigureAsync(true, false);
            Assert.AreEqual(0, replay.Subscriptions);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [TestMethod]
    public async Task PackageImportRejectsUnknownBytesWithoutTouchingExistingFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-map-resources-" + Guid.NewGuid()); Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "input.lfzmap"); await File.WriteAllTextAsync(source, "invalid package");
            var manager = new MapResourceManager(Path.Combine(root, "maps"));
            await Assert.ThrowsExactlyAsync<InvalidDataException>(() => manager.ImportAsync(source, CancellationToken.None));
            Assert.AreEqual("invalid package", await File.ReadAllTextAsync(source)); Assert.IsNull(manager.Preferred);
        }
        finally { Directory.Delete(root, true); }
    }
    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++) { if (condition()) return; await Task.Delay(10); }
        Assert.Fail("Footprint worker did not reach the expected checkpoint.");
    }
    [TestMethod]
    public void MapPreferencesAreIndependentPersistentAndFallBackWhenAResourceIsRemoved()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-map-preferences-" + Guid.NewGuid()); Directory.CreateDirectory(root);
        try
        {
            var manager = new MapResourceManager(root);
            File.WriteAllText(manager.PathFor(MapResourceManager.Full), "full"); File.WriteAllText(manager.PathFor(MapResourceManager.Roads), "roads");
            using (var store = new LazyForzaStore(Path.Combine(root, "data.db")))
            {
                var settings = new MapPreferences(store); Assert.IsFalse(settings.HoverRegions); Assert.IsTrue(settings.AutoPlaySummary);
                settings.AutoPlaySummary = false;
                settings.HoverRegions = true;
                settings.Select(0, MapResourceManager.Roads); settings.Select(1, MapResourceManager.Full); settings.Select(2, MapResourceManager.Full);
            }
            using (var store = new LazyForzaStore(Path.Combine(root, "data.db")))
            {
                var settings = new MapPreferences(store); Assert.IsTrue(settings.HoverRegions); Assert.IsFalse(settings.AutoPlaySummary);
                Assert.AreEqual(MapResourceManager.Roads, settings.Resolve(0, manager));
                Assert.AreEqual(MapResourceManager.Full, settings.Resolve(1, manager)); Assert.AreEqual(MapResourceManager.Full, settings.Resolve(2, manager));
                manager.Delete(MapResourceManager.Full); Assert.AreEqual(MapResourceManager.Roads, settings.Resolve(2, manager));
                File.WriteAllText(manager.PathFor(MapResourceManager.Full), "full"); Assert.AreEqual(MapResourceManager.Full, settings.Resolve(2, manager));
            }
        }
        finally { Directory.Delete(root, true); }
    }
    [TestMethod]
    public void DeletingOneMapKeepsOtherMapsAndHistoryAndRejectsUnknownTargets()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-map-delete-" + Guid.NewGuid()); Directory.CreateDirectory(root);
        try
        {
            var manager = new MapResourceManager(root);
            File.WriteAllText(manager.PathFor(MapResourceManager.Full), "full"); File.WriteAllText(manager.PathFor(MapResourceManager.Roads), "roads");
            var history = Path.Combine(root, "journey.lfzfoot"); File.WriteAllText(history, "history");
            using (File.Open(manager.PathFor(MapResourceManager.Full), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsExactly<IOException>(() => manager.Delete(MapResourceManager.Full));
            Assert.IsTrue(manager.Installed(MapResourceManager.Full));
            manager.Delete(MapResourceManager.Full); manager.Delete(MapResourceManager.Full);
            Assert.IsFalse(manager.Installed(MapResourceManager.Full)); Assert.AreEqual("roads", File.ReadAllText(manager.PathFor(MapResourceManager.Roads)));
            Assert.ThrowsExactly<ArgumentException>(() => manager.Delete(new("unknown", "journey.lfzfoot", 7, "")));
            Assert.AreEqual("history", File.ReadAllText(history));
        }
        finally { Directory.Delete(root, true); }
    }
    private sealed class Feed : ITelemetryFeed
    {
        private readonly Channel<TelemetryFrame> frames = Channel.CreateUnbounded<TelemetryFrame>();
        private readonly DateTimeOffset start = DateTimeOffset.UtcNow.AddSeconds(-1);
        public int Subscriptions { get; private set; }
        public int Disposals { get; private set; }
        public int Pending => frames.Reader.Count;
        public TelemetryFrame? Latest { get; private set; }
        public TelemetryDiagnostics Diagnostics { get; } = new("test", 0, TelemetryStreamState.Live, 0, 0, 0, 0, 0, 0, 0, null, null);
        public void Publish(int i)
        {
            Latest = new(i, start.AddMilliseconds(i * 20), TelemetrySourceKind.Live,
                new() { IsRaceOn = 1, TimestampMS = (uint)i * 20, Position = new(i, i * .1f, 12000), Speed = 50, CarOrdinal = 123 },
                new(180, 0, 0, 0, 0, 0, 0, 0, default), ReadOnlyMemory<byte>.Empty);
            Latest = Latest with { Raw = Latest.Raw with { Position = new(i, 0, 12000) } };
            frames.Writer.TryWrite(Latest);
        }
        public ValueTask<ITelemetrySubscription> SubscribeAsync(string consumerId, CancellationToken cancellationToken)
        { Subscriptions++; return ValueTask.FromResult<ITelemetrySubscription>(new Subscription(frames.Reader, () => Disposals++)); }
        public ValueTask DisposeAsync() { frames.Writer.TryComplete(); return ValueTask.CompletedTask; }
        private sealed class Subscription(ChannelReader<TelemetryFrame> frames, Action dispose) : ITelemetrySubscription
        { public ChannelReader<TelemetryFrame> Frames => frames; public ValueTask DisposeAsync() { dispose(); return ValueTask.CompletedTask; } }
    }
}
