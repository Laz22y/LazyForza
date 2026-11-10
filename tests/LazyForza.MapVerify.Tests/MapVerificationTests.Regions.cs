using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.MapVerify;

namespace LazyForza.MapVerify.Tests;

public sealed partial class MapVerificationTests
{
    [TestMethod]
    public void RegionSelectionDoesNotMoveCameraOrChangeSelectedTrack()
    {
        OnRegionSta(() =>
        {
            var map = MapRegionLayerTests.IdentityMap(); var view = new MapView();
            view.Measure(new(400,300)); view.Arrange(new(0,0,400,300));
            view.SetRegionLayer(MapRegionLayer.Project(map, MapRegionLayerTests.Fixture()));
            var track = MapRouteLayerTests.Track(new(50,0,50,0,1,0),new(100,0,50,10,1,0));
            view.SetRouteLayer(MapRouteLayer.Project(map,[track])); view.SelectRoute(track.Id);
            view.Viewport.SetCenter(new(200,250)); view.Viewport.SetZoom(.8);
            string? notified = null; var events = 0; view.RegionSelected += id => { notified = id; events++; };
            view.SelectRegionAt(new(90,100));
            Assert.AreEqual("a", notified); Assert.AreEqual(1,events); Assert.AreEqual(track.Id,view.SelectedRouteId);
            Assert.AreEqual(new MapPoint(200,250),view.Viewport.Center); Assert.AreEqual(.8,view.Viewport.Zoom);
            Assert.IsTrue(view.FollowPosition, "Selection alone must not disable vehicle following.");
            view.SelectRegion("b"); Assert.AreEqual(1,events, "Programmatic synchronization must not feed back into the host.");
            view.FitRegions(); Assert.IsFalse(view.FollowPosition);
            Assert.AreEqual(new MapPoint(220,130),view.Viewport.Center);
            view.SelectRegionAt(new(5,5)); Assert.IsNull(notified); Assert.IsNull(view.SelectedRegionId);
            view.SetRegionLayer(null); view.SelectRegionAt(new(90,100)); Assert.AreEqual(2,events);
        });
    }
    [TestMethod]
    public void RegionsKeepNeighboursRoutesAndVehicleVisibleOnEveryBaseLayer()
    {
        const int width = 320, height = 320;
        string Build(bool transparent)
        {
            var folder = Path.Combine(root,transparent ? "regions-roads" : "regions-terrain"); Directory.CreateDirectory(folder);
            var pixels = new byte[width*height*4];
            if (!transparent) for (var i=0;i<pixels.Length;i+=4) { pixels[i]=25; pixels[i+1]=19; pixels[i+2]=13; pixels[i+3]=255; }
            var data = TileCodec.Encode(pixels,width,height,"png",100); File.WriteAllBytes(Path.Combine(folder,"map.png"),data);
            var metadata = Path.Combine(folder,"map.json"); File.WriteAllBytes(metadata, Metadata(width,height,Convert.ToHexString(SHA256.HashData(data)),new(1,0,0,0,1,0)));
            var report = MapPackBuilder.Build(metadata,Path.Combine(folder,"pack"),null,default,[new("map","map","png",100,1)]);
            return Path.Combine(Path.GetDirectoryName(report)!,"map.lfzmap");
        }
        var terrainPath=Build(false); var roadsPath=Build(true);
        OnRegionSta(() =>
        {
            using var terrain = new MapTileCache(new MapPackage(terrainPath)); using var roads = new MapTileCache(new MapPackage(roadsPath));
            var layer=MapRegionLayer.Project(terrain.Package.Map,MapRegionLayerTests.Fixture("fixture"));
            var track=MapRouteLayerTests.Track(new(60,0,60,0,1,0),new(140,0,60,10,1,0));
            var routeLayer=MapRouteLayer.Project(terrain.Package.Map,[track]);
            var view=new MapView { FollowPosition=false }; view.Attach(terrain); view.SetRegionLayer(layer); view.SelectRegion("a");
            view.SetRouteLayer(routeLayer); view.SelectRoute(track.Id); view.Viewport.SetCenter(new(160,160)); view.Viewport.SetZoom(1);
            view.Measure(new(width,height)); view.Arrange(new(0,0,width,height)); view.UpdateLayout();
            byte[] Render()
            {
                view.InvalidateVisual(); view.UpdateLayout(); var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32); bitmap.Render(view);
                var required=view.TileCache!.Package.TilesIn(view.Viewport.Visible(width,height),1).ToArray();
                Assert.IsTrue(SpinWait.SpinUntil(()=>required.All(k=>view.TileCache.Get(k) is not null),TimeSpan.FromSeconds(3)));
                view.InvalidateVisual(); view.UpdateLayout(); bitmap=new(width,height,96,96,PixelFormats.Pbgra32); bitmap.Render(view);
                var data=new byte[width*height*4]; bitmap.CopyPixels(data,width*4,0); return data;
            }
            static bool Bright(byte[] pixels,int x,int y) => pixels[(y*width+x)*4+1]>80;
            var image=Render();
            Assert.IsTrue(Bright(image,40,120),"Selected boundary visible.");
            Assert.IsTrue(Enumerable.Range(70,30).Any(y=>Bright(image,280,y)),"Unselected neighbour remains visible.");
            Assert.IsTrue(Bright(image,90,60),"Route remains above the region fill.");
            Assert.IsTrue(image[(120*width+80)*4+1]>19,"Only the selected polygon receives a light fill.");
            Assert.AreEqual((byte)19,image[(175*width+220)*4+1]);
            view.Attach(roads); Assert.AreSame(layer,view.RegionLayer); Assert.AreEqual("a",view.SelectedRegionId);
            Assert.AreSame(routeLayer,view.RouteLayer); Assert.AreEqual(track.Id,view.SelectedRouteId); Assert.IsTrue(Bright(Render(),40,120));
            view.SetPosition(new(90,60)); image=Render(); var marker=(60*width+90)*4;
            Assert.IsTrue(image[marker]<10 && image[marker+1]>240 && image[marker+2]>240,"Vehicle stays above every layer.");
            view.SetRegionLayer(null); image=Render(); Assert.AreEqual((byte)19,image[(120*width+40)*4+1]);
            Assert.AreSame(routeLayer,view.RouteLayer); view.Attach(null);
        });
    }
    private static void OnRegionSta(Action action)
    {
        Exception? failure=null; var thread=new Thread(()=>{try {action();} catch(Exception e) {failure=e;}}) {IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)));
        if(failure is not null) throw new AssertFailedException("Region layer validation failed.",failure);
    }
}
