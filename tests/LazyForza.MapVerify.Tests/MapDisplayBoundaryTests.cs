using LazyForza.Maps;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class MapDisplayBoundaryTests
{
    private static MapMetadata Japan()
    {
        var affine = new MapAffine(1.4400026062663216, -.000044427269427760206, 15098.702390610997,
            -.000019797084209198215, -1.440001010982561, 13534.37354602923);
        return new("fh6-japan", "Japan", "fixture", "map.webp", new('0', 64), 26029, 27987, affine, affine.Inverse(), []);
    }
    [TestMethod]
    public void DisplayExtentExcludesOnlyOuterSeaNotchWithoutChangingCoordinateMembership()
    {
        var map = Japan(); var boundary = MapDisplayBoundary.For(map);
        foreach (var point in new[] { new MapPoint(24796, 27065), new(26028, 27986), new(25500, 27500) })
        { Assert.IsTrue(map.Contains(point)); Assert.IsFalse(boundary.Contains(point)); }
        // Interior mountain, unmarked terrain, coastline and southern peninsula are retained.
        foreach (var point in new[] { new MapPoint(5000, 7000), new(14000, 4000), new(22000, 22000), new(14000, 27500) })
            Assert.IsTrue(boundary.Contains(point));
        var inverse = map.PixelToWorld.Transform(22000, 22000);
        Assert.AreEqual(new MapPoint(22000, 22000).X, map.WorldToPixel.Transform(inverse.X, inverse.Y).X, 1e-8);
        Assert.IsTrue(MapDisplayBoundary.For(map with { Width = 26030 }).Contains(new(25500, 27500)));
    }
    [TestMethod]
    public void OverviewCannotShrinkOrDriftIntoEmptySpaceAndResizesWithoutCroppingLand()
    {
        var map = Japan(); var boundary = MapDisplayBoundary.For(map); var view = new MapViewport();
        view.Configure(boundary, 1200, 800); view.Fit(map.Width, map.Height, 1200, 800);
        var center = view.Center; view.Pan(-1e8, 1e8); view.SetZoom(.00001);
        Assert.AreEqual(center, view.Center); Assert.AreEqual(view.MinimumZoom, view.Zoom);
        view.Configure(boundary, 700, 1100);
        Assert.AreEqual(view.MinimumZoom, view.Zoom);
        foreach (var p in boundary.Polygon)
        { var s = view.ToScreen(p, 700, 1100); Assert.IsTrue(s.X >= 0 && s.X <= 700 && s.Y >= 0 && s.Y <= 1100); }
    }
    [TestMethod]
    public void DetailPanFollowAndResizeConstrainEveryViewportCornerIncludingTheBevel()
    {
        var boundary = MapDisplayBoundary.For(Japan()); var view = new MapViewport(); view.Configure(boundary, 1200, 800); view.SetZoom(1);
        foreach (var center in new[] { new MapPoint(-1e8, -1e8), new(1e8, -1e8), new(1e8, 1e8), new(-1e8, 1e8) })
        {
            view.SetCenter(center); AssertCorners(1200, 800);
        }
        view.Pan(-1e8, -1e8); AssertCorners(1200, 800);
        view.Configure(boundary, 2400, 1100); AssertCorners(2400, 1100);
        void AssertCorners(double width, double height)
        {
            foreach (var screen in new[] { new MapPoint(0, 0), new(width, 0), new(width, height), new(0, height) })
                Assert.IsTrue(boundary.Contains(view.ToNative(screen, width, height)), $"Outside extent: {view.ToNative(screen, width, height)}");
        }
    }
    [TestMethod]
    public void ZoomAnchorAndAtomicTrackFocusRemainExactAwayFromBoundary()
    {
        var view = new MapViewport(); view.Configure(MapDisplayBoundary.For(Japan()), 1200, 800);
        view.SetView(new(14000, 12000), .2); var cursor = new MapPoint(456, 321); var anchor = view.ToNative(cursor, 1200, 800);
        view.ZoomAt(2, cursor, 1200, 800);
        var point = view.ToScreen(anchor, 1200, 800); Assert.AreEqual(cursor.X, point.X, 1e-8); Assert.AreEqual(cursor.Y, point.Y, 1e-8);
        Assert.AreEqual(.4, view.Zoom, 1e-8);
        view.SetView(new(11000, 18000), .3); Assert.AreEqual(new MapPoint(11000, 18000), view.Center);
    }
}
