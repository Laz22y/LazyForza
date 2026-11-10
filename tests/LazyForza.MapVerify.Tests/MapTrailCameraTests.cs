using LazyForza.Maps;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class MapTrailCameraTests
{
    private static MapDisplayBoundary Boundary()
    {
        var affine = new MapAffine(1, 0, 0, 0, 1, 0);
        return MapDisplayBoundary.For(new("test", "Map", "fixture", "map.webp", new('0', 64), 26029, 27987, affine, affine, []));
    }

    [TestMethod]
    [DataRow(840d, 400d)]
    [DataRow(600d, 240d)]
    public void LocalPeriodsFitAllTrailsAtTheLargestPaddedScale(double width, double height)
    {
        var bounds = new MapRect(10000, 12000, 800, 500);
        var first = new MapPoint(10000, 12000);
        var flight = new MapTrailCamera(Boundary(), width, height, first, bounds, false);
        Assert.AreEqual(first, flight.Start.Center);
        Assert.AreEqual(Math.Min((width - 48) / 800, (height - 48) / 500), flight.End.Zoom, 1e-10);
        Assert.IsTrue(flight.Start.Zoom > flight.End.Zoom);
        var viewport = new MapViewport(); viewport.SetView(flight.End.Center, flight.End.Zoom);
        foreach (var point in new[] { first, new MapPoint(bounds.Right, bounds.Bottom) })
        {
            var screen = viewport.ToScreen(point, width, height);
            Assert.IsTrue(screen.X >= 24 - 1e-8 && screen.X <= width - 24 + 1e-8 && screen.Y >= 24 - 1e-8 && screen.Y <= height - 24 + 1e-8);
        }
    }

    [TestMethod]
    public void WholeMapPeriodsEndAtTheSameOverviewEvenWithOneSmallTrail()
    {
        var boundary = Boundary(); var viewport = new MapViewport(); viewport.Configure(boundary, 840, 400); viewport.Fit(26029, 27987, 840, 400);
        foreach (var bounds in new[] { new MapRect(10000, 12000, 5, 8), new(5000, 6000, 19000, 16000) })
        {
            var flight = new MapTrailCamera(boundary, 840, 400, new(bounds.X, bounds.Y), bounds, true);
            Assert.AreEqual(new MapCameraFrame(viewport.Center, viewport.Zoom), flight.End);
            Assert.AreEqual(flight.End, flight.Frame(1));
        }
    }

    [TestMethod]
    public void PullbackIsContinuousMonotonicAndKeepsItsStartingAreaVisible()
    {
        var first = new MapPoint(18000, 22000);
        var flight = new MapTrailCamera(Boundary(), 840, 400, first, new(10000, 12000, 10000, 11000), true);
        var previous = flight.Start;
        for (var step = 0; step <= 1000; step++)
        {
            var frame = flight.Frame(step / 1000d);
            Assert.IsTrue(frame.Zoom <= previous.Zoom + 1e-10);
            Assert.IsTrue(frame.Center.IsFinite && frame.Zoom > 0);
            Assert.IsTrue(Math.Abs(frame.Center.X - previous.Center.X) * frame.Zoom < 3);
            Assert.IsTrue(Math.Abs(frame.Center.Y - previous.Center.Y) * frame.Zoom < 3);
            var viewport = new MapViewport(); viewport.SetView(frame.Center, frame.Zoom);
            var screen = viewport.ToScreen(first, 840, 400);
            Assert.IsTrue(screen.X >= 0 && screen.X <= 840 && screen.Y >= 0 && screen.Y <= 400);
            previous = frame;
        }
        Assert.AreEqual(flight.Start, flight.Frame(-1)); Assert.AreEqual(flight.End, flight.Frame(2));
        Assert.IsTrue(flight.Start.Zoom - flight.Frame(.05).Zoom > flight.Start.Zoom * .1);
        Assert.IsTrue(flight.Frame(.999).Zoom - flight.End.Zoom < flight.End.Zoom * .0001);
    }

    [TestMethod]
    public void CameraCompletesInTheOpeningSecondsAndRemainsStillWhileTrailsContinue()
    {
        var flight = new MapTrailCamera(Boundary(), 840, 400, new(18000, 22000), new(10000, 12000, 10000, 11000), true);
        Assert.AreEqual(flight.Start, flight.At(TimeSpan.Zero));
        Assert.AreEqual(flight.Frame(.25), flight.At(TimeSpan.FromSeconds(.2)));
        Assert.AreEqual(flight.End, flight.At(TimeSpan.FromSeconds(.8)));
        Assert.AreEqual(flight.End, flight.At(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(flight.End, flight.At(TimeSpan.FromSeconds(9)));
    }

    [TestMethod]
    public void TinyTrailsRespectTheNativeZoomLimitAndStillHaveFiniteCameraFrames()
    {
        var flight = new MapTrailCamera(Boundary(), 840, 400, new(10000, 12000), new(10000, 12000, 0, 0), false);
        Assert.AreEqual(8d, flight.End.Zoom); Assert.AreEqual(8d, flight.Start.Zoom);
        Assert.IsTrue(flight.Frame(.5).Center.IsFinite); Assert.AreEqual(8d, flight.Frame(.5).Zoom, 1e-10);
    }
}
