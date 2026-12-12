using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Seasonal;
using LazyForza.Storage;
using LazyForza.Update;

namespace LazyForza.IntegrationTests;

public sealed partial class LapAnalysisBehaviorTests
{
    [TestMethod]
    [TestCategory("CatalogAudit")]
    public async Task SameCoordinatesAndVersionsStayIndependentAcrossAllThreeWorlds()
    {
        var directory = Directory.CreateTempSubdirectory("lfz-worlds-");
        try
        {
            var dirs = new DataDirectoryService(directory.FullName);
            var japan = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks[0];
            var first = SingleTrackWorld(japan, TrackWorld.Dlc1);
            var second = SingleTrackWorld(japan, TrackWorld.Dlc2);
            using (var initial = new LazyForzaStore(dirs.DatabasePath))
            {
                using var client = new OfficialTrackCatalogUpdateManager(initial, dirs, new(new WorldMirrors(first, second)));
                Assert.IsNull(await client.CheckAsync(default, TrackWorld.Dlc1));
                initial.SetWorldsForNextStartup(new(TrackWorld.Dlc1, true, true));
            }

            using (var store = new LazyForzaStore(dirs.DatabasePath))
            {
                using var manager = new OfficialTrackCatalogUpdateManager(store, dirs, new(new WorldMirrors(first, second)));
                manager.ApplyAtStartup(out var error);
                Assert.IsNull(error);
                var one = await manager.CheckAsync(default, TrackWorld.Dlc1);
                var two = await manager.CheckAsync(default, TrackWorld.Dlc2);
                Assert.IsNotNull(one);
                Assert.IsNotNull(two);
                manager.Ignore(one with { Version = "2098.01.01.1" });
                Assert.IsFalse(manager.IsIgnored(two with { Version = "2098.01.01.1" }));
                await manager.StageAsync(one, default);
                await manager.StageAsync(two, default);
                Assert.HasCount(2, manager.Staged);
                Assert.IsNull(await manager.CheckAsync(default, TrackWorld.Dlc1));
                Assert.IsEmpty(store.DrivingTracks());
            }

            foreach (var entry in new[] { first.Tracks[0], second.Tracks[0], japan })
            {
                using var store = new LazyForzaStore(dirs.DatabasePath);
                using var manager = new OfficialTrackCatalogUpdateManager(store, dirs);
                manager.ApplyAtStartup(out var error);
                Assert.IsNull(error);
                Assert.HasCount(3, manager.Installed);
                Assert.AreEqual(entry.Track.WorldId, store.DrivingWorldId);
                Assert.AreEqual(1, store.CountTracks(TrackCatalogKind.PlaygroundOfficial, TrackWorld.Dlc1));
                Assert.AreEqual(1, store.CountTracks(TrackCatalogKind.PlaygroundOfficial, TrackWorld.Dlc2));
                if (entry != japan)
                {
                    Assert.AreEqual(entry.Track.WorldId, PlaygroundOfficialTrackCatalog.GetEnglishNames(store, entry.Track.WorldId)[japan.Track.Name]);
                    Assert.AreEqual(entry.Track.WorldId, PlaygroundOfficialTrackCatalog.GetEnglishNamesById(store, entry.Track.WorldId)[entry.Track.Id]);
                }
                var module = new LapAnalysisModule(store, TelemetrySourceKind.Live);
                long sequence = 0;
                var arrival = DateTimeOffset.UnixEpoch;
                foreach (var point in japan.Track.Points)
                {
                    SendLiveTrackFrame(module, point, ref sequence, ref arrival);
                    if (module.CurrentTrack is not null) break;
                }
                Assert.AreEqual(entry.Track.Id, module.CurrentTrack?.Id);
                Assert.ThrowsExactly<InvalidOperationException>(() =>
                    module.SelectTrack(entry == japan ? first.Tracks[0].Track.Id : japan.Track.Id));
                store.SetWorldsForNextStartup(new(entry == first.Tracks[0] ? TrackWorld.Dlc2 : TrackWorld.Japan, true, true));
            }

            using var final = new LazyForzaStore(dirs.DatabasePath);
            var foreign = second.Tracks[0];
            var collision = foreign with { Track = foreign.Track with { WorldId = first.WorldId } };
            Assert.ThrowsExactly<InvalidDataException>(() => final.ValidatePlaygroundUpdate(first with
                { Version = "2099.02.01.1", Tracks = [first.Tracks[0], collision] }));
            Assert.ThrowsExactly<InvalidDataException>(() => final.ValidatePlaygroundUpdate(first with
                { Version = "2099.02.01.1", Tracks = [first.Tracks[0], foreign] }));
            Assert.ThrowsExactly<InvalidDataException>(() => final.ValidatePlaygroundUpdate(first with
                { Version = "2099.02.01.1", Tracks = [SingleTrackWorld(japan, first.WorldId).Tracks[0]] }));
            Assert.AreEqual(TrackWorld.Dlc2, final.LoadTrack(foreign.Track.Id)?.Track.WorldId);
        }
        finally { directory.Delete(true); }
    }

    [TestMethod]
    public async Task MismatchedCacheCannotInstallAnotherWorldOrBlockItsOwnCache()
    {
        var directory = Directory.CreateTempSubdirectory("lfz-catalog-cache-");
        try
        {
            var dirs = new DataDirectoryService(directory.FullName);
            var japan = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks[0];
            var first = SingleTrackWorld(japan, TrackWorld.Dlc1);
            var second = SingleTrackWorld(japan, TrackWorld.Dlc2);
            using (var setup = new LazyForzaStore(dirs.DatabasePath))
                setup.SetWorldsForNextStartup(new(TrackWorld.Japan, true, true));
            using (var store = new LazyForzaStore(dirs.DatabasePath))
            {
                using var manager = new OfficialTrackCatalogUpdateManager(store, dirs, new(new WorldMirrors(first, second)));
                manager.ApplyAtStartup(out _);
                var offer = await manager.CheckAsync(default, TrackWorld.Dlc2);
                Assert.IsNotNull(offer);
                await manager.StageAsync(offer, default);
            }

            var cache = Path.Combine(dirs.Root, "Cache");
            File.Copy(Path.Combine(cache, "official-tracks.fh6-dlc2.zip"), Path.Combine(cache, "official-tracks.fh6-dlc1.zip"));
            using (var store = new LazyForzaStore(dirs.DatabasePath))
            {
                using var manager = new OfficialTrackCatalogUpdateManager(store, dirs);
                manager.ApplyAtStartup(out var error);
                Assert.IsInstanceOfType<InvalidDataException>(error);
                Assert.IsFalse(manager.Installed.ContainsKey(TrackWorld.Dlc1));
                Assert.AreEqual(second.Version, manager.Installed[TrackWorld.Dlc2].Version);
                Assert.IsEmpty(store.ListTracks(worldId: TrackWorld.Dlc1));
                Assert.AreEqual(second.Tracks[0].Track.Id, store.ListTracks(worldId: TrackWorld.Dlc2).Single().Id);
                store.SetWorldsForNextStartup(new());
            }

            using var disabled = new LazyForzaStore(dirs.DatabasePath);
            using var offline = new OfficialTrackCatalogUpdateManager(disabled, dirs);
            offline.ApplyAtStartup(out var disabledError);
            Assert.IsNull(disabledError);
            Assert.HasCount(1, offline.Installed);
            Assert.IsNotNull(disabled.LoadTrack(second.Tracks[0].Track.Id));
            Assert.IsFalse(disabled.DrivingTracks().Any(t => t.WorldId != TrackWorld.Japan));
        }
        finally { directory.Delete(true); }
    }

    [TestMethod]
    public void LegacyManifestIsJapanOnlyAndWorldClaimsMustMatch()
    {
        var checksum = new string('0', 64);
        static byte[] Json(object value) => JsonSerializer.SerializeToUtf8Bytes(value);
        var legacy = new { schemaVersion = 1, version = "2026.12.03.1", trackCount = 89, bytes = 1, sha256 = checksum };
        Assert.AreEqual(TrackWorld.Japan, OfficialTrackCatalogManifest.Read(Json(legacy)).WorldId);
        var manifest = new OfficialTrackCatalogManifest(2, "2099.01.01.1", 1, 1, checksum) { WorldId = TrackWorld.Dlc1 };
        Assert.ThrowsExactly<InvalidDataException>(() => OfficialTrackCatalogManifest.Read(Json(manifest with { SchemaVersion = 1 })));
        Assert.ThrowsExactly<InvalidDataException>(() => OfficialTrackCatalogManifest.Read(Json(manifest with { WorldId = "unknown" })));

        var entry = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks[0];
        var doc = SingleTrackWorld(entry, TrackWorld.Dlc2);
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, true))
            JsonSerializer.Serialize(gzip, doc with { WorldId = TrackWorld.Dlc1 });
        stream.Position = 0;
        Assert.ThrowsExactly<InvalidDataException>(() => PlaygroundOfficialTrackCatalog.ReadUpdate(stream));
    }

    private static PlaygroundTrackCatalogDocument SingleTrackWorld(PlaygroundTrackCatalogEntry example, string world)
    {
        var id = Guid.NewGuid();
        var entry = new PlaygroundTrackCatalogEntry(example.Track with { Id = id, WorldId = world },
            example.Sectors.Select(s => s with { TrackId = id }).ToArray()) { EnglishName = world };
        return new("2099.01.01.1", DateTimeOffset.UnixEpoch, "fixture", [entry]) { WorldId = world };
    }

    private sealed class WorldMirrors(PlaygroundTrackCatalogDocument first, PlaygroundTrackCatalogDocument second) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            var manifest = path.EndsWith("/manifest.json", StringComparison.Ordinal);
            var document = path.Contains("/dlc1/", StringComparison.Ordinal) || path.Contains("official-tracks-fh6-dlc1-", StringComparison.Ordinal)
                ? first : path.Contains("/dlc2/", StringComparison.Ordinal) || path.Contains("official-tracks-fh6-dlc2-", StringComparison.Ordinal)
                ? second : throw new InvalidOperationException(path);
            using var data = new MemoryStream();
            using (var gzip = new GZipStream(data, CompressionLevel.Fastest, leaveOpen: true)) JsonSerializer.Serialize(gzip, document);
            var bytes = data.ToArray();
            if (manifest)
            {
                var revision = new OfficialTrackCatalogManifest(2, document.Version, 1, bytes.Length,
                    Convert.ToHexString(SHA256.HashData(bytes))) { WorldId = document.WorldId };
                bytes = JsonSerializer.SerializeToUtf8Bytes(revision);
                if (request.RequestUri.Host == "api.gitcode.com")
                    bytes = JsonSerializer.SerializeToUtf8Bytes(new { content = Convert.ToBase64String(bytes) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    [TestMethod]
    public void SeasonalCompletionRequiresOneWorldAndUsesRouteIdsWhenPresent()
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[0];
        int index = Array.FindIndex(week.Events, e => e.Type == "Championship" && e.Routes.Length == 3);
        var original = week.Events[index];
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        week.Events[index] = original with { WorldId = TrackWorld.Dlc2, RouteIds = ids };
        var sequence = new SeasonalRaceSequence();
        SeasonalRaceMatch? Finish(int n, string world, int route, Guid routeId, string? name = null)
        {
            var at = week.Start.AddHours(1).AddMinutes(n);
            return sequence.Observe(catalog, new(Guid.NewGuid(), at.AddSeconds(-30), at,
                name ?? original.Routes[route], true, new(1, 800), world, routeId), at);
        }

        Assert.IsNull(Finish(0, TrackWorld.Dlc1, 0, ids[0]));
        Assert.IsNull(Finish(1, TrackWorld.Dlc2, 1, ids[1]));
        Assert.IsNull(Finish(2, TrackWorld.Dlc2, 2, ids[2]));
        Assert.IsNull(Finish(3, TrackWorld.Dlc2, 0, Guid.NewGuid()));
        sequence.Reset();
        Assert.IsNull(Finish(4, TrackWorld.Dlc2, 0, ids[0], "renamed"));
        Assert.IsNull(Finish(5, TrackWorld.Dlc2, 1, ids[1]));
        var match = Finish(6, TrackWorld.Dlc2, 2, ids[2]);
        Assert.IsNotNull(match);
        Assert.AreEqual(original.Routes[0], match.RouteName(0, false));
    }
}
