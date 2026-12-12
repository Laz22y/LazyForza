using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.Storage.Tests;

[TestClass]
public sealed class FootprintStorageTests
{
    private static FootprintChunk Chunk()
    {
        var id = Guid.NewGuid(); var start = DateTimeOffset.UtcNow;
        return new(new(id, "fh6-japan", start, start.AddSeconds(1), 480, 123, 4, 800, 2, 2, 10, 1, 1, 10,
            $"2026-11-10/{id:N}.lfzfoot"), [new(0, new(1234.1234f, 800.56f, -9000.123f), 10), new(1000, new(1244.1234f, 800.56f, -9000.123f), 10)]);
    }
    [TestMethod]
    [DataRow(TrackWorld.Japan)]
    [DataRow(TrackWorld.Dlc1)]
    [DataRow(TrackWorld.Dlc2)]
    public void CompressedFilesPreserveFloatPrecisionAndDetectCorruption(string worldId)
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-foot-test-" + Guid.NewGuid());
        try
        {
            var chunk = Chunk();
            chunk = chunk with { Summary = chunk.Summary with { MapId = worldId } };
            FootprintFile.Write(root, chunk);
            var path = FootprintFile.ResolvePath(root, chunk.Summary.RelativePath); var loaded = FootprintFile.Read(path);
            Assert.AreEqual(worldId, loaded.Summary.MapId);
            Assert.AreEqual(chunk.Summary, loaded.Summary); CollectionAssert.AreEqual(chunk.Points.ToArray(), loaded.Points.ToArray());
            var bytes = File.ReadAllBytes(path); bytes[^5] ^= 1; File.WriteAllBytes(path, bytes);
            Assert.ThrowsExactly<InvalidDataException>(() => FootprintFile.Read(path));
            Assert.ThrowsExactly<InvalidDataException>(() => FootprintFile.ResolvePath(root, "../outside.lfzfoot"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [TestMethod]
    public async Task ReadingActiveChunkDoesNotInterruptAtomicCheckpoints()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-foot-concurrent-" + Guid.NewGuid());
        try
        {
            var chunk = Chunk(); FootprintFile.Write(root, chunk);
            var path = FootprintFile.ResolvePath(root, chunk.Summary.RelativePath);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reader = Task.Run(async () =>
            {
                await start.Task;
                for (var i = 0; i < 800; i++)
                {
                    var loaded = FootprintFile.Read(path);
                    CollectionAssert.AreEqual(chunk.Points.ToArray(), loaded.Points.ToArray());
                }
            });
            var writer = Task.Run(async () =>
            {
                await start.Task;
                for (var i = 1; i <= 100; i++)
                    FootprintFile.Write(root, chunk with { Summary = chunk.Summary with { DistanceMeters = i } });
            });
            start.SetResult(); await Task.WhenAll(reader, writer);
            Assert.AreEqual(100, FootprintFile.Read(path).Summary.DistanceMeters);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [TestMethod]
    public void SchemaSixteenUpgradeAndIdempotentCheckpointsPreserveExistingSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), "lfz-foot-db-" + Guid.NewGuid()); Directory.CreateDirectory(root);
        var path = Path.Combine(root, "test.db");
        try
        {
            using (var initial = new LazyForzaStore(path)) initial.SetAppSetting("user-data", "preserved");
            using (var database = new WinSqliteDatabase(path)) database.Execute("DROP TABLE Footprints; UPDATE SchemaVersion SET Version=16;");
            using var store = new LazyForzaStore(path); Assert.AreEqual(LazyForzaStore.CurrentSchemaVersion, store.SchemaVersion);
            Assert.AreEqual("preserved", store.GetAppSetting("user-data"));
            var chunk = Chunk(); store.SaveFootprintSummary(chunk.Summary); store.SaveFootprintSummary(chunk.Summary with { DistanceMeters = 20 });
            var summaries = store.ListFootprints(chunk.Summary.StartedAt, chunk.Summary.EndedAt.AddSeconds(1), 123);
            Assert.HasCount(1, summaries); Assert.AreEqual(20, summaries[0].DistanceMeters);
            Assert.HasCount(0, store.ListFootprints(chunk.Summary.StartedAt, chunk.Summary.EndedAt.AddSeconds(1), 456));
        }
        finally { Directory.Delete(root, true); }
    }
}
