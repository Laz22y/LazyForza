using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Domain;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.MapVerify;

namespace LazyForza.MapVerify.Tests;

public sealed partial class MapVerificationTests
{
    [TestMethod]
    public void RouteOverlayKeepsGeometryAcrossBaseLayersZoomAndSelection()
    {
        const int width = 320, height = 320;
        string BuildBackground(bool transparent)
        {
            var folder = Path.Combine(root, transparent ? "transparent" : "terrain"); Directory.CreateDirectory(folder);
            var pixels = new byte[width * height * 4];
            if (!transparent) for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 13; pixels[i + 1] = 19; pixels[i + 2] = 25; pixels[i + 3] = 255; }
            var image = Path.Combine(folder, "map.png"); File.WriteAllBytes(image, TileCodec.Encode(pixels, width, height, "png", 100));
            var metadata = Path.Combine(folder, "map.json"); File.WriteAllBytes(metadata, Metadata(width, height, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(image)))));
            var report = MapPackBuilder.Build(metadata, Path.Combine(folder, "pack"), null, default, [new("map", "Map", "png", 100, 1)]);
            return Path.Combine(Path.GetDirectoryName(report)!, "map.lfzmap");
        }
        var opaquePath = BuildBackground(false); var transparentPath = BuildBackground(true);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var terrain = new MapTileCache(new MapPackage(opaquePath)); using var roads = new MapTileCache(new MapPackage(transparentPath));
                TrackTemplate Route(params MapPoint[] pixels) => MapRouteLayerTests.Track(pixels.Select((p, i) =>
                { var w = terrain.Package.Map.PixelToWorld.Transform(p.X, p.Y); return new TrackPoint(w.X, 0, w.Y, i * 10, 1, 0); }).ToArray());
                var a = Route(new(32, 60), new(110, 60), new(110, 110));
                var b = Route(new(170, 60), new(240, 60)) with { Category = "街头" };
                var layer = MapRouteLayer.Project(terrain.Package.Map, [a, b]);
                var view = new MapView { FollowPosition = false }; view.Attach(terrain);
                view.Viewport.SetCenter(new(160, 160)); view.Viewport.SetZoom(1);
                view.Measure(new(width, height)); view.Arrange(new(0, 0, width, height)); view.UpdateLayout();
                byte[] Render()
                {
                    view.InvalidateVisual(); view.UpdateLayout(); var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                    var required = view.TileCache!.Package.TilesIn(view.Viewport.Visible(width, height), 1).ToArray();
                    Assert.IsTrue(SpinWait.SpinUntil(() => required.All(k => view.TileCache.Get(k) is not null), TimeSpan.FromSeconds(3)));
                    view.InvalidateVisual(); view.UpdateLayout(); bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                    var result = new byte[width * height * 4]; bitmap.CopyPixels(result, width * 4, 0); return result;
                }
                void Background(byte[] p, int x, int y)
                { var i = (y * width + x) * 4; Assert.AreEqual((byte)25, p[i]); Assert.AreEqual((byte)19, p[i + 1]); Assert.AreEqual((byte)13, p[i + 2]); }
                void Road(byte[] p, int x, int y)
                { var i = (y * width + x) * 4; Assert.IsTrue(p[i] > 240 && p[i + 1] > 175 && p[i + 2] < 110, "Projected route should be blue at this native position."); }
                view.SetRouteLayer(layer); var all = Render(); Road(all, 80, 60);
                Background(all, 71, 85); // A point-to-point route is not closed with a diagonal.
                Background(all, 140, 85); // Separate routes are not connected to each other.
                Assert.IsTrue(all[(60 * width + 200) * 4] > 240); // Second route visible.
                view.HighlightRoute(a.Id); var highlighted = Render();
                Assert.AreEqual(a.Id, view.HighlightedRouteId); Assert.IsNull(view.SelectedRouteId);
                Assert.IsTrue(highlighted[(60 * width + 80) * 4 + 2] > all[(60 * width + 80) * 4 + 2], "Hovered route has a bright inner stroke.");
                Assert.IsTrue(highlighted[(60 * width + 200) * 4] < all[(60 * width + 200) * 4], "Other routes remain visible with reduced emphasis.");
                view.HighlightRoute(null); CollectionAssert.AreEqual(all, Render(), "Hover must not change the route selection or geometry.");
                view.VisibleRouteIds = new HashSet<Guid> { b.Id }; view.HighlightRoute(a.Id); Assert.IsNull(view.HighlightedRouteId);
                view.VisibleRouteIds = null;
                view.SelectRoute(a.Id); var selected = Render(); Background(selected, 200, 60);
                view.Attach(roads); Assert.AreSame(layer, view.RouteLayer); Assert.AreEqual(a.Id, view.SelectedRouteId);
                Road(Render(), 80, 60);
                view.Viewport.SetView(new(100, 90), 2); var zoomed = Render();
                Road(zoomed, 120, 100); Background(zoomed, 120, 104); // Fixed display width after zoom/pan.
                view.SetPosition(new(80, 60)); var marker = Render(); var markerIndex = (100 * width + 120) * 4;
                Assert.IsTrue(marker[markerIndex] < 10 && marker[markerIndex + 1] > 240 && marker[markerIndex + 2] > 240, "Live position stays above route strokes.");
                view.SetPosition(null); view.SetRouteLayer(null); Background(Render(), 120, 100);
                view.SetRouteLayer(layer); view.SelectRoute(a.Id); view.FitRoutes();
                Assert.AreEqual(71d, view.Viewport.Center.X, 1e-8); Assert.AreEqual(85d, view.Viewport.Center.Y, 1e-8);
                view.Attach(null);
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)));
        if (failure is not null) throw new AssertFailedException("Track layer rendering failed.", failure);
    }
}
