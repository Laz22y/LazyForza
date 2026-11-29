using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

public sealed partial class LapAnalysisBehaviorTests
{
    public enum OpeningInterruption { SilentPause, PauseMenu, StationaryWait }
    public enum NextGrid { NearbyAfterGap, NearbyWithoutGap, SameAfterGap }

    [TestMethod]
    [DataRow(false, OpeningInterruption.SilentPause)]
    [DataRow(true, OpeningInterruption.SilentPause)]
    [DataRow(false, OpeningInterruption.PauseMenu)]
    [DataRow(true, OpeningInterruption.PauseMenu)]
    [DataRow(false, OpeningInterruption.StationaryWait)]
    [DataRow(true, OpeningInterruption.StationaryWait)]
    public void EarlyPauseOrStationaryWaitPreservesBlueprintOpening(bool recordUnmatched, OpeningInterruption interruption)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 8);
            var session = module.CurrentSessionId;
            var wait = interruption == OpeningInterruption.StationaryWait ? 45 : 0;
            if (wait > 0)
            {
                for (var tick = 1; tick <= wait * 10; tick++)
                    route.Send(feed, 0, 8, tick / 10f, speed: 0);
            }
            else
            {
                if (interruption == OpeningInterruption.PauseMenu) feed.SendInactive();
                feed.AdvanceWithoutFrames(TimeSpan.FromSeconds(45));
            }
            route.Drive(feed, 0, 9, BlueprintCircuit.LapTicks - 1, wait);
            route.Cross(feed, 1, wait);
            Assert.AreEqual(session, module.CurrentSessionId);
            AssertBlueprintLaps(store, module, route, 1);
            Assert.AreEqual(BlueprintCircuit.LapSeconds + wait, store.LoadLapHistory(route.Id).Single().TotalSeconds, .001);
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void LongSharedOpeningWaitsForTheDrivenBranchAndRetainsFirstLap(bool recordUnmatched, bool driveBranch)
    {
        WithBlueprintStore(store =>
        {
            var original = new BlueprintCircuit(store);
            var branch = new BlueprintCircuit(store, fork: true);
            var route = driveBranch ? branch : original;
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 560); // Over 2 km of common road.
            Assert.IsNull(module.CurrentTrack);
            route.Drive(feed, 0, 561, 755);
            Assert.AreEqual(route.Id, module.CurrentTrack?.Id);
            Assert.IsTrue(Hud(module).Sectors[0].CurrentSeconds > 0);
            route.Drive(feed, 0, 756, BlueprintCircuit.LapTicks - 1);
            route.Cross(feed, 1);
            route.Drive(feed, 1, 1, BlueprintCircuit.LapTicks - 1);
            route.Cross(feed, 2);
            AssertBlueprintLaps(store, module, route, 2);
            Assert.AreEqual(0, store.CountLaps(driveBranch ? original.Id : branch.Id));
        });
    }

    [TestMethod]
    [DataRow(false, false, NextGrid.NearbyAfterGap)]
    [DataRow(true, false, NextGrid.NearbyAfterGap)]
    [DataRow(false, true, NextGrid.NearbyAfterGap)]
    [DataRow(true, true, NextGrid.NearbyAfterGap)]
    [DataRow(false, false, NextGrid.NearbyWithoutGap)]
    [DataRow(true, false, NextGrid.NearbyWithoutGap)]
    [DataRow(false, false, NextGrid.SameAfterGap)]
    [DataRow(true, false, NextGrid.SameAfterGap)]
    public void ConsecutiveBlueprintsStartANewSession(bool recordUnmatched, bool finishWithoutReset, NextGrid nextGrid)
    {
        WithBlueprintStore(store =>
        {
            var first = new BlueprintCircuit(store);
            var second = nextGrid == NextGrid.SameAfterGap ? first : new BlueprintCircuit(store, radius: 665);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            first.Start(feed);
            first.Drive(feed, 0, 1, BlueprintCircuit.LapTicks - 1);
            if (finishWithoutReset) first.Send(feed, 0, BlueprintCircuit.LapTicks, lastLap: BlueprintCircuit.LapSeconds);
            else first.Cross(feed, 1);
            AssertBlueprintLaps(store, module, first, 1);
            var firstSession = module.CurrentSessionId;
            if (nextGrid != NextGrid.NearbyWithoutGap) feed.AdvanceWithoutFrames(TimeSpan.FromSeconds(15));
            second.Start(feed);
            Assert.AreNotEqual(firstSession, module.CurrentSessionId);
            Assert.IsNull(module.CurrentTrack, "A fresh grid must identify its own route.");
            second.Drive(feed, 0, 1, BlueprintCircuit.LapTicks - 1);
            second.Cross(feed, 1);
            Assert.AreEqual(second.Id, module.CurrentTrack?.Id);
            var firstLaps = store.LoadLapHistory(first.Id);
            var secondLaps = store.LoadLapHistory(second.Id);
            Assert.HasCount(nextGrid == NextGrid.SameAfterGap ? 2 : 1, firstLaps);
            Assert.HasCount(firstLaps.Count, secondLaps);
            Assert.AreEqual(1, firstLaps.Count(lap => lap.IsValid && lap.SessionId == firstSession));
            Assert.AreEqual(1, secondLaps.Count(lap => lap.IsValid && lap.SessionId == module.CurrentSessionId));
            Assert.IsTrue(firstLaps.Concat(secondLaps).All(lap => Math.Abs(lap.TotalSeconds - BlueprintCircuit.LapSeconds) < .001));
            Assert.IsFalse(store.ListTracks().Any(track => track.IsRecordOnly));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void UnlistedBlueprintAfterResultsUsesTheNewSessionAndRecordingSetting(bool recordUnmatched)
    {
        WithBlueprintStore(store =>
        {
            var known = new BlueprintCircuit(store);
            var unlisted = new BlueprintCircuit(store, radius: 900, enrolled: false);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            known.Start(feed);
            known.Drive(feed, 0, 1, BlueprintCircuit.LapTicks - 1);
            known.Cross(feed, 1);
            var firstSession = module.CurrentSessionId;
            feed.AdvanceWithoutFrames(TimeSpan.FromSeconds(15));
            unlisted.Start(feed);
            Assert.AreNotEqual(firstSession, module.CurrentSessionId);
            Assert.IsNull(module.CurrentTrack);
            unlisted.Drive(feed, 0, 1, BlueprintCircuit.LapTicks - 1);
            unlisted.Cross(feed, 1);
            Assert.AreEqual(firstSession, store.LoadLapHistory(known.Id).Single().SessionId);
            var recorded = store.ListTracks().Where(track => track.IsRecordOnly).ToArray();
            Assert.HasCount(recordUnmatched ? 1 : 0, recorded);
            if (recordUnmatched)
            {
                var lap = store.LoadLapHistory(recorded[0].Id).Single();
                Assert.AreEqual(module.CurrentSessionId, lap.SessionId);
                Assert.IsTrue(lap.IsValid);
            }
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void RewindAfterAPreviousLapAndPauseKeepsTheSameBlueprintSession(bool recordUnmatched, bool rewindToGrid)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, BlueprintCircuit.LapTicks - 1);
            route.Cross(feed, 1);
            route.Drive(feed, 1, 1, 50);
            var session = module.CurrentSessionId;
            feed.SendInactive();
            feed.AdvanceWithoutFrames(TimeSpan.FromSeconds(15));
            if (rewindToGrid) route.SendGrid(feed); // Even the low-speed opening can recur after a rewind.
            else route.Send(feed, 1, 20, lastLap: BlueprintCircuit.LapSeconds);
            Assert.AreEqual(session, module.CurrentSessionId);
            Assert.AreEqual(route.Id, module.CurrentTrack?.Id);
            AssertStoredTimes(store, route.Id, session, BlueprintCircuit.LapSeconds);
            if (!rewindToGrid)
            {
                route.Drive(feed, 1, 21, BlueprintCircuit.LapTicks - 1);
                route.Cross(feed, 2);
                AssertStoredTimes(store, route.Id, session, BlueprintCircuit.LapSeconds, BlueprintCircuit.LapSeconds);
            }
        });
    }

    private static void WithBlueprintStore(Action<LazyForzaStore> run)
    {
        var path = Path.Combine(Path.GetTempPath(), $"lazyforza-blueprint-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new LazyForzaStore(path);
            run(store);
        }
        finally { DeleteDatabase(path); }
    }

    private static (LapAnalysisModule, CircleFrameFeed) StartBlueprintAnalysis(LazyForzaStore store, bool recordUnmatched)
    {
        var module = new LapAnalysisModule(store, TelemetrySourceKind.Simulator);
        module.SetRecordUnmatchedTracks(recordUnmatched);
        return (module, new CircleFrameFeed(module));
    }

    private static void AssertBlueprintLaps(LazyForzaStore store, LapAnalysisModule module, BlueprintCircuit route, int count)
    {
        Assert.AreEqual(route.Id, module.CurrentTrack?.Id, DescribeMatchDiagnostics(module));
        var laps = store.LoadLapHistory(route.Id);
        Assert.HasCount(count, laps);
        Assert.IsTrue(laps.All(lap => lap.IsValid && lap.SessionId == module.CurrentSessionId));
        Assert.IsFalse(store.ListTracks().Any(track => track.IsRecordOnly));
    }

    private sealed class BlueprintCircuit
    {
        public const int LapTicks = 960;
        public const float LapSeconds = LapTicks / 10f;
        private readonly Vector3F[] positions;
        public Guid Id { get; }

        public Vector3F At(int tick) => positions[tick];

        public BlueprintCircuit(LazyForzaStore store, double radius = 600, bool fork = false, bool enrolled = true,
            string? name = null, Func<int, double>? radialOffset = null)
        {
            positions = Enumerable.Range(0, LapTicks + 1).Select(tick =>
            {
                var angle = 2 * Math.PI * tick / LapTicks;
                var branch = radialOffset?.Invoke(tick) ??
                    (fork && tick > 560 ? 140 * Math.Pow(Math.Sin(Math.PI * (tick - 560) / 400), 2) : 0);
                return new Vector3F((float)((radius + branch) * Math.Cos(angle)), 0, (float)((radius + branch) * Math.Sin(angle)));
            }).ToArray();
            var track = TrackAlgorithms.BuildTemplate(name ?? $"Blueprint {radius} {fork}",
                positions.Select(p => new TrackPoint(p.X, p.Y, p.Z, 0, 0, 0)).ToArray()) with { Source = "simulator" };
            if (enrolled) store.SaveTrack(track, TrackAlgorithms.CreateSectors(track, requestedCount: 6));
            Id = track.Id;
        }

        public void Start(CircleFrameFeed feed)
        {
            SendGrid(feed);
            feed.Send(0, 15, positions[0] with { Z = -2 }, raceTimeOverride: 1.6f, speed: 8);
            Send(feed, 0, 0);
        }

        public void SendGrid(CircleFrameFeed feed) =>
            feed.Send(0, 0, positions[0] with { Z = -12 }, raceTimeOverride: .1f, speed: 1);

        public void Send(CircleFrameFeed feed, ushort lap, int tick, float wait = 0, float speed = 40, float lastLap = 0) =>
            feed.Send(lap, tick, positions[tick], raceTimeOverride: 2 + lap * LapSeconds + tick / 10f + wait,
                lastLapOverride: lastLap, currentLapOverride: tick / 10f + wait, speed: speed);

        public void Drive(CircleFrameFeed feed, ushort lap, int first, int last, float wait = 0)
        {
            for (var tick = first; tick <= last; tick++) Send(feed, lap, tick, wait, lastLap: lap > 0 ? LapSeconds : 0);
        }

        public void Cross(CircleFrameFeed feed, ushort lap, float wait = 0) =>
            feed.Send(lap, 0, positions[0], raceTimeOverride: 2 + lap * LapSeconds + wait, lastLapOverride: LapSeconds + wait);
    }
}
