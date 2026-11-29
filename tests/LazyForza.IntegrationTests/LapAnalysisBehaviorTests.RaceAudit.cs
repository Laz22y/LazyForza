using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Storage;
using LazyForza.Telemetry;

namespace LazyForza.IntegrationTests;

public sealed partial class LapAnalysisBehaviorTests
{
    public enum FinishFieldOrder { ResultFirst, ResultLate, CounterFirst, TimerFirst }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RaceAuditDeletingActiveBlueprintDrainsItsQueuedLapWrites(bool recordUnmatched)
    {
        var path = Path.Combine(Path.GetTempPath(), $"lfz-delete-active-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new LazyForzaStore(path);
            var route = new BlueprintCircuit(store);
            await using var hub = new TelemetryHub(new SharedRecordingSource(), new TelemetryOptions());
            await using var module = new LapAnalysisModule(store, TelemetrySourceKind.Simulator);
            await module.InitializeAsync(new RecordedWindowContext(hub, new RecordingHud(), store, store, _ => { }), default);
            await module.StartAsync(default);
            module.SetRecordUnmatchedTracks(recordUnmatched);
            var feed = new CircleFrameFeed(module);
            void Race()
            {
                route.Start(feed);
                route.Drive(feed, 0, 1, 959);
                route.Cross(feed, 1);
            }
            Race();
            Assert.AreEqual(1, module.CurrentSessionLaps.Count);
            module.DeleteCustomTrack(route.Id);
            Race();
            await module.FlushPendingLapsAsync();
            var tracks = store.ListTracks();
            Assert.HasCount(recordUnmatched ? 1 : 0, tracks);
            Assert.AreEqual(0, store.CountLaps(route.Id));
            if (recordUnmatched)
            {
                var saved = tracks.Single();
                Assert.IsTrue(saved.IsRecordOnly);
                AssertStoredTimes(store, saved.Id, module.CurrentSessionId, 96);
            }
            Assert.IsNull(module.PersistenceFailure);
        }
        finally { DeleteDatabase(path); }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void RaceAuditUsesCurrentBlueprintCatalog(bool recordUnmatched, bool delete)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            if (delete) store.DeleteTrack(route.Id);
            else store.RenameTrack(route.Id, "Renamed blueprint");
            route.Start(feed);
            for (ushort lap = 0; lap < 2; lap++)
            {
                route.Drive(feed, lap, 1, 959);
                route.Cross(feed, (ushort)(lap + 1));
            }
            var tracks = store.ListTracks();
            Assert.HasCount(delete && !recordUnmatched ? 0 : 1, tracks);
            if (tracks.Count > 0)
            {
                var saved = tracks.Single();
                Assert.AreEqual(delete, saved.IsRecordOnly);
                Assert.AreEqual(!delete, saved.Id == route.Id);
                Assert.AreEqual(saved.Name, module.CurrentTrack?.Name);
                AssertStoredTimes(store, saved.Id, module.CurrentSessionId, 96, 96);
            }
            Assert.AreEqual(delete ? 0 : 2, store.CountLaps(route.Id));
            Assert.IsNull(module.PersistenceFailure);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RaceAuditThirteenthRouteCanWinAfterSharedRoad(bool recordUnmatched)
    {
        WithBlueprintStore(store =>
        {
            for (var i = 0; i < 12; i++)
            {
                var excursion = 10 + i * 9;
                _ = new BlueprintCircuit(store, name: $"A{i:D2}", radialOffset: tick =>
                    tick is > 600 and < 920 ? -excursion * Math.Pow(Math.Sin(Math.PI * (tick - 600) / 320), 2) : 0);
            }
            var route = new BlueprintCircuit(store, fork: true, name: "Z");
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 560);
            Assert.IsNull(module.CurrentTrack);
            route.Drive(feed, 0, 561, 959);
            route.Cross(feed, 1);
            Assert.AreEqual(route.Id, module.CurrentTrack?.Id);
            AssertStoredTimes(store, route.Id, module.CurrentSessionId, 96);
            Assert.AreEqual(1, store.ListTracks().Sum(t => t.Laps));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RaceAuditShortGridPreservesFirstLap(bool recordUnmatched)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            feed.Send(0, 0, route.At(0) with { Z = -1 }, .07f, currentLapOverride: .07f);
            feed.Send(0, 0, route.At(0), .19f, currentLapOverride: .19f);
            feed.Send(0, 0, route.At(0), .25f);
            for (ushort lap = 0; lap < 2; lap++)
            {
                route.Drive(feed, lap, 1, 959);
                route.Cross(feed, (ushort)(lap + 1));
            }
            AssertStoredTimes(store, route.Id, module.CurrentSessionId, 96, 96);
        });
    }

    [TestMethod]
    [DataRow(false, FinishFieldOrder.ResultFirst)]
    [DataRow(true, FinishFieldOrder.ResultFirst)]
    [DataRow(false, FinishFieldOrder.ResultLate)]
    [DataRow(true, FinishFieldOrder.ResultLate)]
    [DataRow(false, FinishFieldOrder.CounterFirst)]
    [DataRow(true, FinishFieldOrder.CounterFirst)]
    [DataRow(false, FinishFieldOrder.TimerFirst)]
    [DataRow(true, FinishFieldOrder.TimerFirst)]
    public void RaceAuditSettlesEachFinishOnce(bool recordUnmatched, FinishFieldOrder order)
        => VerifyFinishOrder(recordUnmatched, order, enrolled: true);

    [TestMethod]
    [DataRow(false, FinishFieldOrder.ResultFirst)]
    [DataRow(true, FinishFieldOrder.ResultFirst)]
    [DataRow(false, FinishFieldOrder.ResultLate)]
    [DataRow(true, FinishFieldOrder.ResultLate)]
    [DataRow(false, FinishFieldOrder.CounterFirst)]
    [DataRow(true, FinishFieldOrder.CounterFirst)]
    public void RaceAuditUnlistedRouteHonorsFinishSignalsAndRecordingPreference(bool recordUnmatched, FinishFieldOrder order)
        => VerifyFinishOrder(recordUnmatched, order, enrolled: false);

    private static void VerifyFinishOrder(bool recordUnmatched, FinishFieldOrder order, bool enrolled)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store, enrolled: enrolled);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            var session = module.CurrentSessionId;
            var firstOfficial = order == FinishFieldOrder.ResultLate ? 96.037f : 96f;
            float[] times = [96, 93, 98];
            var baseTime = 2f;
            for (ushort lap = 0; lap < times.Length; lap++)
            {
                var duration = times[lap];
                for (var i = 1; i < 960; i++)
                {
                    var time = duration * i / 960;
                    var lastOfficial = lap switch { 0 => 0, 1 => firstOfficial, _ => times[lap - 1] };
                    feed.Send(lap, i, route.At(i), baseTime + time, lastOfficial, currentLapOverride: time);
                }
                baseTime += duration;
                var next = (ushort)(lap + 1);
                if (lap == 0 && order is FinishFieldOrder.ResultFirst or FinishFieldOrder.CounterFirst)
                    feed.Send(order == FinishFieldOrder.CounterFirst ? next : lap, 0, route.At(0),
                        baseTime, duration, currentLapOverride: duration);
                if (lap == 0 && order == FinishFieldOrder.TimerFirst)
                    feed.Send(lap, 0, route.At(0), baseTime, duration, currentLapOverride: 0);
                feed.Send(next, 0, route.At(0), baseTime, lap == 0 && order == FinishFieldOrder.ResultLate ? 0 : duration);
            }
            var tracks = store.ListTracks();
            Assert.HasCount(enrolled || recordUnmatched ? 1 : 0, tracks);
            if (!enrolled && !recordUnmatched) return;
            var saved = tracks.Single();
            Assert.AreEqual(enrolled, saved.Id == route.Id);
            Assert.AreEqual(!enrolled, saved.IsRecordOnly);
            AssertStoredTimes(store, saved.Id, session, firstOfficial, 93, 98);
            var laps = store.LoadLapHistory(saved.Id).OrderBy(l => l.StartedAt).ToArray();
            Assert.IsTrue((laps[1].StartedAt - laps[0].StartedAt).TotalSeconds is >= 95.9 and <= 96.2);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RaceAuditLateOfficialTimeRestoresTheActualBestReference(bool recordUnmatched)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 959);
            route.Send(feed, 1, 0, lastLap: 96.020f);
            var first = store.LoadLapHistory(route.Id).Single();
            for (var tick = 1; tick < 960; tick++) route.Send(feed, 1, tick, lastLap: 96.020f);
            route.Send(feed, 2, 0, lastLap: 96.020f);
            var provisional = store.LoadLapHistory(route.Id).Single(l => l.Id != first.Id);
            Assert.AreEqual(provisional.Id, Hud(module).DeltaReferenceLapId);
            route.Send(feed, 2, 1, lastLap: 96.037f);
            Assert.AreEqual(first.Id, Hud(module).DeltaReferenceLapId);
            AssertStoredTimes(store, route.Id, first.SessionId, 96.020, 96.037);
        });
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    public void RaceAuditSprintRequiresFinishEvidenceForDelayedOfficialResult(bool recordUnmatched, bool droveThroughFinish)
    {
        WithBlueprintStore(store =>
        {
            var track = SavePointToPointTrack(store);
            var (module, _) = StartBlueprintAnalysis(store, recordUnmatched);
            var feed = new PointToPointFrameFeed(module);
            feed.Drive(1, droveThroughFinish ? 200 : 180);
            var session = module.CurrentSessionId;
            for (var i = droveThroughFinish ? 201 : 208; i <= 218; i++)
                feed.Send(i, lastLapOverride: i >= 208 ? 20 : 0, currentLapOverride: 20, raceTimeOverride: i / 10f + .1f);
            for (var i = 0; i < 25; i++) feed.SendFreeRoam();
            AssertStoredTimes(store, track.Id, session, droveThroughFinish ? [20] : []);
        });
    }

    [TestMethod]
    [DataRow(false, 50)]
    [DataRow(true, 50)]
    [DataRow(false, 0)]
    [DataRow(true, 0)]
    public void RaceAuditRewindBeforeForkKeepsOnlyRedrivenSamples(bool recordUnmatched, int resumeTick)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            _ = new BlueprintCircuit(store, fork: true);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 150);
            Assert.IsNull(module.CurrentTrack);
            var session = module.CurrentSessionId;
            feed.SendInactive();
            for (var i = resumeTick; i < 960; i++)
                feed.Send(0, i, route.At(i), 2 + i / 10f, rpm: 6400);
            route.Cross(feed, 1);
            AssertStoredTimes(store, route.Id, session, 96);
            var redriven = store.LoadLaps(route.Id).Single().Samples.Where(s => s.ElapsedSeconds is >= 8 and <= 10).ToList();
            Assert.IsNotEmpty(redriven);
            Assert.IsTrue(redriven.All(s => s.Rpm == 6400));
            Assert.IsFalse(store.ListTracks().Any(t => t.IsRecordOnly));
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void RaceAuditRewindRetainsOnlyEarlierProjectionFaults(bool recordUnmatched, bool undoExcursion)
    {
        WithBlueprintStore(store =>
        {
            var route = new BlueprintCircuit(store);
            var (module, feed) = StartBlueprintAnalysis(store, recordUnmatched);
            route.Start(feed);
            route.Drive(feed, 0, 1, 60);
            var session = module.CurrentSessionId;
            for (var i = 1; i <= 120; i++)
            {
                var offset = 40 * Math.Min(1, Math.Min(i, 120 - i) / 20f);
                var p = route.At(60);
                feed.Send(0, 60, p with { X = p.X + offset }, 8 + i / 10f, currentLapOverride: 6 + i / 10f);
            }
            route.Drive(feed, 0, 61, 380, 12);
            feed.SendInactive();
            var wait = undoExcursion ? 0 : 12;
            route.Drive(feed, 0, undoExcursion ? 50 : 350, 959, wait);
            route.Cross(feed, 1, wait);
            var lap = store.LoadLapHistory(route.Id).Single();
            Assert.AreEqual(session, lap.SessionId);
            Assert.AreEqual(96 + wait, lap.TotalSeconds, .001);
            Assert.AreEqual(undoExcursion, lap.IsValid, lap.InvalidReason);
        });
    }

    private static void AssertStoredTimes(LazyForzaStore store, Guid trackId, Guid session, params double[] times)
    {
        var laps = store.LoadLaps(trackId).OrderBy(l => l.StartedAt).ToArray();
        Assert.HasCount(times.Length, laps);
        for (var i = 0; i < laps.Length; i++)
        {
            Assert.AreEqual(trackId, laps[i].TrackId);
            Assert.AreEqual(session, laps[i].SessionId);
            Assert.IsTrue(laps[i].IsValid, laps[i].InvalidReason);
            Assert.AreEqual(times[i], laps[i].TotalSeconds, .001);
            Assert.AreEqual(times[i], laps[i].Segments.Sum(s => s.TimeSeconds), .001);
            Assert.IsTrue(laps[i].Segments.All(s => s.IsValid && s.TimeSeconds > 0));
        }
    }
}
