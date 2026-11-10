using System.IO;
using LazyForza.Maps;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class MapRegionLayerTests
{
    [TestMethod]
    public void FootprintVisitsIncludeOffRoadWorldCoordinatesButNotGapsOrStationaryTime()
    {
        var map = IdentityMap(); var layer = MapRegionLayer.Project(map, Fixture());
        LazyForza.Domain.FootprintPoint Point(uint time, float x, float speed = 10) => new(time, new(x, 120, 100), speed);
        var visits = MapFootprintVisits.Measure(map, layer, [Point(0, 60), Point(1000, 61), Point(2000, 62), Point(3000, 240),
            Point(4000, 241), Point(20000, 242), Point(21000, 242, 0), Point(26000, 242, 0)]);
        Assert.AreEqual(2, visits["a"]); Assert.AreEqual(2, visits["b"]);
    }
    [TestMethod]
    public void RouteSelectionIncludesCrossingSegmentsWithBothEndpointsOutside()
    {
        var region = MapRegionLayer.Project(IdentityMap(), Fixture()).Regions[0];
        var crossing = new MapRoute(Guid.NewGuid(), "crossing", "越野", LazyForza.Domain.TrackLayoutKind.PointToPoint, 300,
            [new(0, 100), new(300, 100)], new(0, 100, 300, 0));
        Assert.IsTrue(MapRouteSelection.Intersects(crossing, region));
        Assert.IsFalse(MapRouteSelection.Intersects(crossing with { Points = [new(0, 230), new(300, 230)], Bounds = new(0, 230, 300, 0) }, region));
    }
    internal static MapMetadata IdentityMap(string id = "test") => new(id, "test", "fixture", "map.png", new('0', 64), 320, 320,
        new(1, 0, 0, 0, 1, 0), new(1, 0, 0, 0, 1, 0), []);
    internal static MapRegionCatalog Fixture(string mapId = "test") => new(mapId, "fixture", [
        new("a", "北区", "North", new(100, 95), [new(40,40),new(160,40),new(160,150),new(120,150),new(120,200),new(40,200)]),
        new("b", "东区", "East", new(230,120), [new(160,40),new(280,40),new(280,220),new(160,220)])]);

    [TestMethod]
    public void RegionPickingRespectsConcavityEdgesAndEmptySpace()
    {
        var layer = MapRegionLayer.Project(IdentityMap(), Fixture());
        Assert.AreEqual("a", layer.FindAt(new(60,100))?.Id);
        Assert.AreEqual("b", layer.FindAt(new(240,100))?.Id);
        Assert.IsNull(layer.FindAt(new(140,180)), "A concave notch is outside even though it is within the bounding box.");
        Assert.IsNull(layer.FindAt(new(10,100))); Assert.IsNull(layer.FindAt(new(double.NaN,100)));
        Assert.AreEqual("a", layer.FindAt(new(160,100))?.Id, "Shared-edge selection is stable.");
        Assert.AreEqual(new MapRect(40,40,120,160), layer.Bounds("a"));
        Assert.IsNull(layer.Bounds("unknown"));
    }
    [TestMethod]
    public void WorldRegionsProjectToEachMapWithoutDependingOnItsImage()
    {
        var affine = new MapAffine(2,.25,100,.1,-3,500);
        var map = IdentityMap() with { WorldToPixel = affine, PixelToWorld = affine.Inverse() };
        var catalog = Fixture(); var layer = MapRegionLayer.Project(map, catalog);
        Assert.AreEqual(affine.Transform(40,40), layer.Regions[0].Boundary[0]);
        Assert.AreEqual(affine.Transform(100,95), layer.Regions[0].Label);
        Assert.IsTrue(layer.Matches(map with { Image = "roads.png", ImageSha256 = new('1',64) }));
        Assert.IsFalse(layer.Matches(map with { Id = "dlc" }));
        Assert.IsFalse(layer.Matches(map with { WorldToPixel = affine with { C = 0 } }));
        Assert.ThrowsExactly<ArgumentException>(() => MapRegionLayer.Project(IdentityMap("dlc"), catalog));
    }
    [TestMethod]
    public void CatalogCopiesCallerGeometryAndRejectsInvalidPolygons()
    {
        var source = new[] { new MapPoint(0,0), new(50,0), new(50,50), new(0,50) };
        var region = new MapRegionDefinition("square","Square","Square",new(25,25),source);
        var catalog = new MapRegionCatalog("test","source",[region]); source[0] = new(900,900);
        Assert.AreEqual(new MapPoint(0,0), catalog.Regions[0].Boundary[0]);
        Assert.ThrowsExactly<InvalidDataException>(() => new MapRegionCatalog("test","",[region,region]));
        Assert.ThrowsExactly<InvalidDataException>(() => new MapRegionCatalog("test","",[region with { Boundary = [new(0,0),new(1,1),new(2,2)] }]));
        Assert.ThrowsExactly<InvalidDataException>(() => new MapRegionCatalog("test","",[region with { Label = new(double.NaN,0) }]));
    }
    [TestMethod]
    public void JapanOutlinesHaveTenSelectableNamedRegionsWithoutCrossingEdges()
    {
        var catalog = MapRegionCatalog.LoadJapan();
        var layer = MapRegionLayer.Project(IdentityMap("fh6-japan"), catalog);
        Assert.AreEqual(10, layer.Regions.Count);
        Assert.IsTrue(catalog.Source.Contains("近似", StringComparison.Ordinal));
        foreach (var region in layer.Regions)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(region.EnglishName));
            Assert.AreEqual(region.Id, layer.FindAt(region.Label)?.Id, $"Label must select {region.Id}.");
            var p = region.Boundary;
            for (var i = 0; i < p.Count; i++)
                for (var j = i + 1; j < p.Count; j++)
                    Assert.IsFalse(Crosses(p[i], p[(i+1)%p.Count], p[j], p[(j+1)%p.Count]), $"Crossed boundary in {region.Id}: {i}, {j}.");
        }
        // Adjacent outlines may share vertices and entire sides, but must not cross each other.
        for (var a = 0; a < layer.Regions.Count; a++)
            for (var b = a + 1; b < layer.Regions.Count; b++)
            {
                var p = layer.Regions[a].Boundary; var q = layer.Regions[b].Boundary;
                for (var i = 0; i < p.Count; i++)
                    for (var j = 0; j < q.Count; j++)
                        Assert.IsFalse(Crosses(p[i],p[(i+1)%p.Count],q[j],q[(j+1)%q.Count]), $"{layer.Regions[a].Id} / {layer.Regions[b].Id}: {i}, {j}.");
            }
    }
    private static bool Crosses(MapPoint a, MapPoint b, MapPoint c, MapPoint d)
    {
        static double Side(MapPoint p, MapPoint q, MapPoint r) => (q.X-p.X)*(r.Y-p.Y)-(q.Y-p.Y)*(r.X-p.X);
        return Side(a,b,c)*Side(a,b,d) < -1e-5 && Side(c,d,a)*Side(c,d,b) < -1e-5;
    }
}
