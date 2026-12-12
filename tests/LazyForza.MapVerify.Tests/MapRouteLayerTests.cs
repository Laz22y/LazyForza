using System.IO;
using LazyForza.Domain;
using LazyForza.Maps;
using LazyForza.Storage;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class MapRouteLayerTests
{
    private static MapMetadata Map() => new("fh6-japan", "Japan", "Fixture", "map.png", new('0', 64), 26029, 27987,
        new(1.4400026062663216, -.000044427269427760206, 15098.702390610997, -.000019797084209198215, -1.440001010982561, 13534.37354602923),
        new MapAffine(1.4400026062663216, -.000044427269427760206, 15098.702390610997, -.000019797084209198215, -1.440001010982561, 13534.37354602923).Inverse(), []);
    internal static TrackTemplate Track(params TrackPoint[] points) => new(Guid.NewGuid(), "路线", 1, "fh6_udp_live", null, points,
        1000, 0, 0, 0, 0, 0, 0, 10, 1, 1, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)
        { CatalogKind = TrackCatalogKind.PlaygroundOfficial, Category = "公路", LayoutKind = TrackLayoutKind.PointToPoint };

    [TestMethod]
    public void EachWorldProjectsOnlyItsOwnRoutesAtIdenticalCoordinates()
    {
        var route = Track(new(2, 3, 4, 0, 1, 0), new(30, 3, 4, 28, 1, 0));
        var all = new[] { route, route with { Id = Guid.NewGuid(), WorldId = TrackWorld.Dlc1 },
            route with { Id = Guid.NewGuid(), WorldId = TrackWorld.Dlc2 } };
        foreach (var track in all)
            Assert.AreEqual(track.Id, MapRouteLayer.Project(Map() with { Id = track.WorldId }, all).Routes.Single().Id);
    }

    [TestMethod]
    public void RecordedTracksUseXZWithoutSnappingClampingOrReordering()
    {
        var transform = new MapAffine(2, .1, 200, .2, -3, 400); var map = Map() with { WorldToPixel = transform, PixelToWorld = transform.Inverse() };
        var track = Track(new(2, 9000, 3, 0, 1, 0), new(-50, -7000, 30, 5, 1, 0), new(-1000, 0, 500, 10, 1, 0));
        var route = MapRouteLayer.Project(map, [track]).Routes.Single();
        Assert.AreEqual(new MapPoint(204.3, 391.4), route.Points[0]);
        Assert.AreEqual(new MapPoint(103, 300), route.Points[1]);
        Assert.AreEqual(new MapPoint(-1750, -1300), route.Points[2]);
        Assert.AreEqual(track.Points.Count, route.Points.Count);
        Assert.IsFalse(map.Contains(route.Points[2]));
        var elevated = track with { Points = track.Points.Select(p => p with { Y = -12345 }).ToArray() };
        CollectionAssert.AreEqual(route.Points.ToArray(), MapRouteLayer.Project(map, [elevated]).Routes[0].Points.ToArray());
    }
    [TestMethod]
    public void RoutesRemainSeparateAndKeepTheirOriginalEndpoints()
    {
        var first = Track(new(0, 0, 0, 0, 1, 0), new(10, 0, 20, 5, 1, 0));
        var second = Track(new(500, 0, 500, 0, 1, 0), new(600, 0, 700, 5, 1, 0)) with { LayoutKind = TrackLayoutKind.Circuit };
        var layer = MapRouteLayer.Project(Map(), [first, second]);
        Assert.AreEqual(2, layer.Routes.Count); Assert.AreEqual(4, layer.PointCount);
        Assert.AreEqual(2, layer.Routes[1].Points.Count, "An artificial finish-to-start edge must not be appended.");
        Assert.AreEqual(Map().WorldToPixel.Transform(600, 700), layer.Routes[1].Points[^1]);
        Assert.AreEqual(layer.Routes[0].Bounds, layer.Bounds(first.Id));
        Assert.IsNull(layer.Bounds(Guid.NewGuid()));
    }
    [TestMethod]
    public void LayersMatchDifferentImagesButNotDifferentWorldCalibrations()
    {
        var map = Map(); var layer = MapRouteLayer.Project(map, [Track(new(0, 0, 0, 0, 1, 0), new(10, 0, 20, 5, 1, 0))]);
        Assert.IsTrue(layer.Matches(map with { Image = "roads.png", ImageSha256 = new('1', 64) }));
        Assert.IsFalse(layer.Matches(map with { Id = "dlc" }));
        Assert.IsFalse(layer.Matches(map with { Width = map.Width + 1 }));
        Assert.IsFalse(layer.Matches(map with { WorldToPixel = map.WorldToPixel with { C = map.WorldToPixel.C + 1 } }));
    }
    [TestMethod]
    public void InvalidGeometryAndDuplicateTrackIdsAreRejected()
    {
        var track = Track(new(0, 0, 0, 0, 1, 0), new(10, 0, 20, 5, 1, 0));
        Assert.ThrowsExactly<InvalidDataException>(() => MapRouteLayer.Project(Map(), [track, track]));
        Assert.ThrowsExactly<InvalidDataException>(() => MapRouteLayer.Project(Map(), [track with { Points = [new(double.NaN, 0, 0, 0, 1, 0), track.Points[1]] }]));
    }
    [TestMethod]
    [TestCategory("CatalogAudit")]
    public void EmbeddedPgCatalogProjectsAllRecordedRoutesWithoutGeometryChanges()
    {
        var catalog = PlaygroundOfficialTrackCatalog.LoadEmbedded(); var map = Map();
        var layer = MapRouteLayer.Project(map, catalog.Tracks.Select(e => e.Track));
        Assert.AreEqual("2026.12.03.1", catalog.Version); Assert.AreEqual(89, layer.Routes.Count); Assert.AreEqual(124044, layer.PointCount);
        Assert.AreEqual(6, layer.Routes.Select(r => r.Category).Distinct().Count());
        var outside = 0;
        for (var i = 0; i < catalog.Tracks.Count; i++)
        {
            var track = catalog.Tracks[i].Track; var route = layer.Routes[i];
            Assert.AreEqual(TrackCatalogKind.PlaygroundOfficial, track.CatalogKind); Assert.AreEqual("fh6_udp_live", track.Source);
            Assert.AreEqual(track.Id, route.Id); Assert.AreEqual(track.Name, route.Name); Assert.AreEqual(track.Points.Count, route.Points.Count);
            for (var j = 0; j < track.Points.Count; j++)
            {
                var world = map.PixelToWorld.Transform(route.Points[j].X, route.Points[j].Y);
                Assert.AreEqual(track.Points[j].X, world.X, 1e-8); Assert.AreEqual(track.Points[j].Z, world.Y, 1e-8);
                if (!map.Contains(route.Points[j])) outside++;
            }
        }
        Assert.AreEqual(0, outside, "Current Japan catalog should fit the captured Japan map extent.");
    }
}
