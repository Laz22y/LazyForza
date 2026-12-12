using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.Storage.Tests;

[TestClass]
public sealed class TrackWorldStorageTests
{
    [TestMethod]
    public void Schema17MigrationKeepsLapRevisionSectorsAndWorldBoundaries()
    {
        var directory = Directory.CreateTempSubdirectory("lfz-world-migration-");
        try
        {
            var file = Path.Combine(directory.FullName, "tracks.db");
            var entry = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks[0];
            var track = entry.Track;
            var revision = LapTrackRevision.Create(track);
            var lap = new LapRecord(Guid.NewGuid(), track.Id, track.Direction, entry.Sectors[0].SectorSchemaVersion,
                Guid.NewGuid(), new(1, 4, 800, 1, 6, 8000, "", ""), DateTimeOffset.UtcNow, 55, true, null, [], [])
                { TrackRevision = revision };
            using (var original = new LazyForzaStore(file))
            {
                original.SaveTrack(track, entry.Sectors);
                original.SaveLap(lap);
            }
            using (var db = new WinSqliteDatabase(file))
                db.Execute("DROP TRIGGER TR_TrackWorld; DROP INDEX IX_TrackTemplates_World; " +
                    "ALTER TABLE TrackTemplates DROP COLUMN WorldId; UPDATE SchemaVersion SET Version=17;");
            using var store = new LazyForzaStore(file);
            Assert.AreEqual(18, store.SchemaVersion);
            var saved = store.LoadTrack(track.Id)!.Value;
            Assert.AreEqual(TrackWorld.Japan, saved.Track.WorldId);
            Assert.AreEqual(revision, LapTrackRevision.Create(saved.Track));
            Assert.AreEqual(revision, store.LoadLap(lap.Id)?.TrackRevision);
            CollectionAssert.AreEqual(entry.Sectors.ToArray(), saved.Sectors.ToArray());
            var foreign = track with { WorldId = TrackWorld.Dlc2 };
            Assert.ThrowsExactly<InvalidOperationException>(() => store.SaveTrack(foreign, entry.Sectors));
            Assert.AreEqual(TrackWorld.Japan, store.LoadLatestTrack()!.Value.Track.WorldId);
            Assert.AreEqual(1, store.CountLaps());
            Assert.ThrowsExactly<ArgumentException>(() => store.SetWorldsForNextStartup(new(TrackWorld.Dlc2, EnableDlc1: true)));
            store.SetWorldsForNextStartup(new(TrackWorld.Dlc2, EnableDlc2: true));
            Assert.AreEqual(TrackWorld.Japan, store.DrivingWorldId);
            using var next = new LazyForzaStore(file);
            Assert.AreEqual(TrackWorld.Dlc2, next.DrivingWorldId);
            Assert.IsEmpty(next.DrivingTracks());
            Assert.IsEmpty(next.LoadRecentLapSummaries(worldId: next.DrivingWorldId));
            Assert.AreEqual(lap.Id, next.LoadRecentLapSummaries(track.Source, worldId: TrackWorld.Japan).Single().Id);
            Assert.HasCount(1, next.ListTracks(worldId: TrackWorld.Japan));
        }
        finally { directory.Delete(true); }
    }

    [TestMethod]
    public void IdenticalGeometryCannotBeMergedAcrossWorlds()
    {
        var entry = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks[0];
        var other = entry.Track with { Id = Guid.NewGuid(), WorldId = TrackWorld.Dlc1 };
        var match = RecordedRouteAssociation.Compare(entry.Track, other);
        Assert.IsFalse(match.CanAutoMerge);
        Assert.IsTrue(RecordedRouteAssociation.Compare(entry.Track, other, partial: true).IsSevereMismatch);
    }
}
