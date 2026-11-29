using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

public sealed partial class LapAnalysisBehaviorTests
{
    [TestMethod]
    public void HudSeparatesSessionPreviousLapFromHistoricalReferenceAndGameLapNumber()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-formula-metadata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var store = new LazyForzaStore(Path.Combine(root, "test.db"));
            SaveCircleTrack(store);
            var firstModule = new LapAnalysisModule(store, TelemetrySourceKind.Simulator);
            var firstFeed = new CircleFrameFeed(firstModule);
            firstFeed.Send(0, 20, raceTimeOverride: 2.1f); firstFeed.Send(0, 0, raceTimeOverride: 2.2f);
            firstFeed.Drive(0, 1, 100);
            Assert.AreEqual(1, Hud(firstModule).CurrentLapNumber);
            Assert.IsNull(Hud(firstModule).PreviousLapSeconds);
            Assert.IsNull(Hud(firstModule).ReferenceLapSeconds);
            var previous = Hud(firstModule);
            var advancedWithinSector = false;
            var enteredNextSector = false;
            for (var frame = 101; frame <= 155; frame++)
            {
                firstFeed.Send(0, frame);
                var current = Hud(firstModule);
                Assert.IsTrue(current.CurrentSectorProgress is >= 0 and <= 1);
                if (current.CurrentSector == previous.CurrentSector)
                    advancedWithinSector |= current.CurrentSectorProgress > previous.CurrentSectorProgress;
                else
                    enteredNextSector |= current.CurrentSectorProgress < .1;
                previous = current;
            }
            Assert.IsTrue(advancedWithinSector && enteredNextSector, "Projected sector progress must advance within a segment and restart at its next boundary.");
            firstFeed.Drive(0, 156, 239); firstFeed.Send(1, 0); firstFeed.Drive(1, 1, 50);
            Assert.AreEqual(2, Hud(firstModule).CurrentLapNumber);
            Assert.IsNotNull(Hud(firstModule).PreviousLapSeconds);
            var nextSession = new LapAnalysisModule(store, TelemetrySourceKind.Simulator);
            nextSession.SetDeltaOptions(new(true));
            var nextFeed = new CircleFrameFeed(nextSession);
            nextFeed.Send(0, 20, raceTimeOverride: 2.1f); nextFeed.Send(0, 0, raceTimeOverride: 2.2f); nextFeed.Drive(0, 1, 100);
            Assert.AreEqual(1, Hud(nextSession).CurrentLapNumber, "Saved history must not be counted as current-session laps.");
            Assert.IsNull(Hud(nextSession).PreviousLapSeconds, "The new session has not completed a lap.");
            Assert.IsNotNull(Hud(nextSession).ReferenceLapSeconds, "An existing compatible historical lap is independent of LAST.");
            Assert.IsNotNull(Hud(nextSession).ContinuousDeltaSeconds);
        }
        finally { Directory.Delete(root, true); }
    }
}
