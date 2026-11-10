using System.Threading.Channels;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Storage;
using LazyForza.Telemetry;

namespace LazyForza.IntegrationTests;

public sealed partial class LapAnalysisBehaviorTests
{
    [TestMethod]
    public async Task CompetitionLapsAndFootprintsRecordTogetherThroughTheSameHub()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-parallel-recording-" + Guid.NewGuid());
        try
        {
            var directories = new DataDirectoryService(root); directories.EnsureCreated();
            using var store = new LazyForzaStore(directories.DatabasePath);
            var track = SaveCircleTrack(store) with { Source = TelemetryDataPartition.TrackSource(TelemetrySourceKind.Live) };
            store.SaveTrack(track, LazyForza.Analysis.TrackAlgorithms.CreateSectors(track));
            var source = new SharedRecordingSource();
            await using var hub = new TelemetryHub(source, new TelemetryOptions(SubscriberCapacity: 2048));
            await using var module = new LapAnalysisModule(store, TelemetrySourceKind.Live);
            await module.InitializeAsync(new RecordedWindowContext(hub, new RecordingHud(), store, store, _ => { }), default);
            await module.StartAsync(default); module.SelectTrack(track.Id);
            await using var recorder = new FootprintRecorder(hub, store, directories, TelemetrySourceKind.Live, _ => { });
            await recorder.ConfigureAsync(true, false);
            var arrival = DateTimeOffset.UtcNow;
            long sequence = 0;
            async Task Send(int frame, bool race = true, bool active = true)
            {
                var raw = new Fh6RawTelemetry
                {
                    IsRaceOn = active ? 1 : 0, TimestampMS = (uint)(sequence * 100), Position = Position(frame % 240),
                    Speed = 40, EngineMaxRpm = 8000, CurrentEngineRpm = 5000, CarOrdinal = 1,
                    CarClass = 4, CarPerformanceIndex = 800, DrivetrainType = 1, NumCylinders = 6,
                    CurrentLap = frame % 240 / 10f, CurrentRaceTime = race ? frame / 10f + .1f : 0,
                    LapNumber = (ushort)(frame / 240), RacePosition = race ? (byte)1 : (byte)0, Accel = 200, Gear = 3
                };
                var stamp = sequence++;
                await source.SendAsync(new(stamp, arrival.AddMilliseconds(stamp * 100), TelemetrySourceKind.Live,
                    raw, new(144, 89.5, 200, 200 / 255d, 0, 0, 0, .625, default), ReadOnlyMemory<byte>.Empty));
            }
            for (var i = 0; i <= 720; i++) await Send(i);
            await Send(721, active: false);
            await Until(() => store.CountLaps(track.Id) >= 2 && store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Count > 0);
            var competitionTrails = store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue);
            Assert.IsTrue(competitionTrails.Sum(t => t.DistanceMeters) > 2400);
            Assert.IsTrue(competitionTrails.Sum(t => t.DrivingSeconds) >= 71);
            Assert.IsTrue(competitionTrails.All(t => File.Exists(FootprintFile.ResolvePath(directories.FootprintsPath, t.RelativePath))));
            var before = competitionTrails.Sum(t => t.DistanceMeters);
            await module.StopAsync(default);
            for (var i = 722; i < 760; i++) await Send(i, race: false);
            await Send(760, race: false, active: false);
            await Until(() => store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Sum(t => t.DistanceMeters) > before + 100);
            Assert.IsTrue(recorder.Enabled); Assert.IsFalse(recorder.Paused); Assert.IsNull(recorder.Error);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        static async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 500; i++) { if (condition()) return; await Task.Delay(10); }
            Assert.Fail("Concurrent recorders did not save the expected data.");
        }
    }

    private sealed class SharedRecordingSource : ITelemetrySource
    {
        private readonly Channel<(TelemetryFrame Frame, TaskCompletionSource Sent)> frames = Channel.CreateUnbounded<(TelemetryFrame, TaskCompletionSource)>();
        public TelemetrySourceKind Kind => TelemetrySourceKind.Live;
        public string Description => "Deterministic Live frames for independent-subscriber regression";
        public async Task SendAsync(TelemetryFrame frame)
        {
            var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await frames.Writer.WriteAsync((frame, sent)); await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        public async Task RunAsync(Func<TelemetryFrame, ValueTask> publish, Action<string> onInvalid, CancellationToken cancellationToken)
        {
            await foreach (var item in frames.Reader.ReadAllAsync(cancellationToken))
            { await publish(item.Frame); item.Sent.SetResult(); }
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class RecordingHud : IHudHost
    {
        public ValueTask AttachAsync(IHudContribution contribution, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask DetachAsync(string contributionId, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask SetLayoutAsync(OverlayLayout layout, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
