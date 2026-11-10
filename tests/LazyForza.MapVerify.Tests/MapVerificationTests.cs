using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.Domain;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.MapVerify;
using LazyForza.Telemetry;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed partial class MapVerificationTests
{
    private string root = "";
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapVerify.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "LazyForza.MapVerify.Tests")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(root).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
    private static readonly MapAffine Transform = new(1.4400026062663216, -.000044427269427760206, 15098.702390610997,
        -.000019797084209198215, -1.440001010982561, 13534.37354602923);
    private static byte[] Metadata(int width, int height, string sha, MapAffine? transform = null)
    {
        var affine = transform ?? Transform;
        var point = affine.Inverse().Transform(width / 2d, height / 2d);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            formatVersion = 4, mapId = "fixture", name = "Fixture", source = "Synthetic test data", image = "map.png", sha256 = sha, width, height,
            worldCalibration = new
            {
                formatVersion = 1, worldAxes = "X,Z (Y retained as elevation)", worldUnit = "metres",
                pixelConvention = "origin: top-left; x: right; y: down; native pixels",
                worldToPixel = affine, pixelToWorld = affine.Inverse(),
                residuals = new[] { new { targetId = 0, pixelX = width / 2d, pixelY = height / 2d } }
            },
            calibrationPoints = new[] { new { targetId = 0, validation = true, position = new { x = point.X, y = 123.4, z = point.Y } } }
        }, MapPackage.JsonOptions);
    }
    private static MapMetadata Map() => MapMetadata.Parse(Metadata(26029, 27987, new('0', 64)));
    private static TelemetryFrame Frame(long sequence, DateTimeOffset now, float x = 4022.658f, float y = 548.96936f, float z = 5548.889f, int active = 1)
    {
        var packet = Packet(sequence, x, y, z, active);
        Assert.IsTrue(new Fh6PacketParser().TryParse(packet, sequence, now, TelemetrySourceKind.Live, out var frame, out var error), error);
        return frame!;
    }
    private static byte[] Packet(long sequence, float x, float y, float z, int active)
    {
        var packet = Fh6PacketBuilder.BuildDemoPacket(sequence);
        Fh6PacketBuilder.WriteFloat(packet, 244, x); Fh6PacketBuilder.WriteFloat(packet, 248, y); Fh6PacketBuilder.WriteFloat(packet, 252, z);
        Fh6PacketBuilder.WriteInt32(packet, 0, active); return packet;
    }

    [TestMethod]
    public void CapturedTransformPlacesAnIndependentlyMeasuredRoadPoint()
    {
        var projected = Map().WorldToPixel.Transform(4022.657958984375, 5548.88916015625);
        // Measured marker centroid from the delivered capture; expected residual 0.35746 native pixels.
        Assert.IsTrue(Math.Sqrt(Math.Pow(projected.X - 20891.38817529486, 2) + Math.Pow(projected.Y - 5544.09071033172, 2)) < .36);
        var inverse = Map().PixelToWorld.Transform(projected.X, projected.Y);
        Assert.AreEqual(4022.657958984375, inverse.X, 1e-8);
        Assert.AreEqual(5548.88916015625, inverse.Y, 1e-8);
    }
    [TestMethod]
    public void CoordinatesUseWorldXZAndIgnoreElevation()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow;
        Assert.IsTrue(tracker.Accept(Frame(1, now), now)); var original = tracker.Latest!;
        Assert.IsTrue(tracker.Accept(Frame(2, now, y: -400), now));
        Assert.AreEqual(original.Pixel, tracker.Latest!.Pixel);
        Assert.AreEqual(-400d, tracker.Latest.Elevation);
    }
    [TestMethod]
    public void MenuPacketsAndMissingUdpKeepTheLastDrivingLocation()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow;
        tracker.Accept(Frame(1, now), now); var before = tracker.Displayed;
        Assert.IsFalse(tracker.Accept(Frame(2, now.AddMilliseconds(50), 0, 0, 0, 0), now.AddMilliseconds(50)));
        Assert.AreEqual(before, tracker.Displayed); Assert.IsTrue(tracker.IsStale(now.AddSeconds(2)));
        Assert.IsFalse(tracker.Accept(Frame(3, now.AddSeconds(-3)), now));
        Assert.AreEqual(before, tracker.Displayed);
    }
    [TestMethod]
    public void FrozenViewResumesAtTheLatestPositionWithoutSmoothing()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow;
        tracker.Accept(Frame(1, now), now); tracker.Freeze(true); var old = tracker.Displayed;
        tracker.Accept(Frame(2, now, x: -5000), now);
        Assert.AreEqual(old, tracker.Displayed);
        tracker.Freeze(false); Assert.AreEqual(tracker.Latest, tracker.Displayed); Assert.AreEqual(-5000d, tracker.Displayed!.WorldX);
    }
    [TestMethod]
    public void OldSequenceNonFiniteAndNonLiveFramesNeverMoveTheMarker()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow; var good = Frame(5, now);
        tracker.Accept(good, now);
        Assert.IsFalse(tracker.Accept(Frame(4, now, x: -5000), now));
        Assert.IsFalse(tracker.Accept(good with { Sequence = 6, Source = TelemetrySourceKind.Simulator }, now));
        Assert.IsFalse(tracker.Accept(good with { Sequence = 7, Raw = good.Raw with { Position = new(float.NaN, 0, 0) } }, now));
        Assert.AreEqual(5L, tracker.Displayed!.Sequence);
        tracker.RestartStream(); Assert.IsTrue(tracker.Accept(Frame(0, now, x: -5000), now));
    }
    [TestMethod]
    public void OutsideMapCoordinatesAreReportedWithoutClamping()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow;
        tracker.Accept(Frame(1, now, x: 100000), now);
        Assert.IsFalse(tracker.Latest!.InsideMap); Assert.IsTrue(tracker.Latest.Pixel.X > Map().Width);
    }
    [TestMethod]
    public void RepeatedGameTimestampDoesNotPretendToBeAFreshPosition()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow; var first = Frame(1, now);
        tracker.Accept(first, now);
        var repeat = first with { Sequence = 2, ArrivalTime = now.AddSeconds(3) };
        Assert.IsFalse(tracker.Accept(repeat, repeat.ArrivalTime)); Assert.IsTrue(tracker.IsStale(repeat.ArrivalTime));
        var backward = Frame(3, now.AddMilliseconds(100)) with { Raw = first.Raw with { TimestampMS = first.Raw.TimestampMS - 1 } };
        Assert.IsFalse(tracker.Accept(backward, backward.ArrivalTime));
    }
    [TestMethod]
    public void UnsignedTimestampWrapKeepsUpdatingThePosition()
    {
        var tracker = new MapPositionTracker(Map()); var now = DateTimeOffset.UtcNow; var first = Frame(1, now);
        tracker.Accept(first with { Raw = first.Raw with { TimestampMS = uint.MaxValue - 5 } }, now);
        var wrapped = Frame(2, now.AddMilliseconds(10), x: 123) with { Raw = first.Raw with { TimestampMS = 4, Position = new(123, 0, 456) } };
        Assert.IsTrue(tracker.Accept(wrapped, wrapped.ArrivalTime)); Assert.AreEqual(123d, tracker.Latest!.WorldX);
    }
    [TestMethod]
    public void ZoomKeepsTheCursorPointFixedAndPanIsInNativePixels()
    {
        var view = new MapViewport(); view.Fit(26029, 27987, 1200, 800);
        var cursor = new MapPoint(234, 567); var anchor = view.ToNative(cursor, 1200, 800);
        view.ZoomAt(7, cursor, 1200, 800);
        var after = view.ToScreen(anchor, 1200, 800);
        Assert.AreEqual(cursor.X, after.X, 1e-8); Assert.AreEqual(cursor.Y, after.Y, 1e-8);
        view.Pan(140, -80); after = view.ToScreen(anchor, 1200, 800);
        Assert.AreEqual(cursor.X + 140, after.X, 1e-8); Assert.AreEqual(cursor.Y - 80, after.Y, 1e-8);
    }
    [TestMethod]
    public void UnsupportedAxesAndWrongInverseAreRejected()
    {
        var text = System.Text.Encoding.UTF8.GetString(Metadata(800, 600, new('0', 64)));
        Assert.ThrowsExactly<InvalidDataException>(() => MapMetadata.Parse(System.Text.Encoding.UTF8.GetBytes(text.Replace("X,Z (Y retained as elevation)", "X,Y"))));
        Assert.ThrowsExactly<InvalidDataException>(() => new MapAffine(0, 0, 0, 0, 0, 0).Inverse());
    }
    [TestMethod]
    public void PngReaderMatchesIndependentEncoderAndRejectsCorruption()
    {
        var pixels = Pattern(137, 79); var path = Path.Combine(root, "pattern.png");
        File.WriteAllBytes(path, TileCodec.Encode(pixels, 137, 79, "png", 100));
        using (var reader = new PngRows(path))
        {
            for (var y = 0; y < 79; y++) CollectionAssert.AreEqual(pixels.AsSpan(y * 137 * 4, 137 * 4).ToArray(), reader.ReadRow());
            reader.Finish();
        }
        var bad = File.ReadAllBytes(path); bad[bad.Length / 2] ^= 1; File.WriteAllBytes(path, bad);
        Assert.ThrowsExactly<InvalidDataException>(() =>
        {
            using var reader = new PngRows(path); for (var y = 0; y < reader.Height; y++) reader.ReadRow(); reader.Finish();
        });
    }
    [TestMethod]
    public void PackagesKeepOriginalGeometryAndExactGuttersAtOddSizedEdges()
    {
        const int width = 1025, height = 1027;
        var pixels = Pattern(width, height); var imagePath = Path.Combine(root, "map.png");
        File.WriteAllBytes(imagePath, TileCodec.Encode(pixels, width, height, "png", 100));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(imagePath)));
        var metadataPath = Path.Combine(root, "map.json"); File.WriteAllBytes(metadataPath, Metadata(width, height, hash));
        var reportPath = MapPackBuilder.Build(metadataPath, Path.Combine(root, "packs"), null, default,
            [new("lossless", "Exact", "png", 100, 1), new("half", "Half", "webp", 85, 2)]);
        var report = JsonSerializer.Deserialize<CompressionReport>(File.ReadAllBytes(reportPath), MapPackage.JsonOptions)!;
        using var full = new MapPackage(Path.Combine(Path.GetDirectoryName(reportPath)!, report.Results[0].File));
        using var half = new MapPackage(Path.Combine(Path.GetDirectoryName(reportPath)!, report.Results[1].File));
        Assert.AreEqual(full.Map.WorldToPixel, half.Map.WorldToPixel);
        Assert.AreEqual(new MapRect(1024, 1024, 1, 3), half.TileBounds(new(2, 1, 1)));
        foreach (var key in full.TilesIn(new(0, 0, width, height), 1))
        {
            var size = full.TileImageSize(key); var tile = TileCodec.DecodeRgba(full.ReadTile(key), size.Width, size.Height);
            // All body pixels and all four gutters are checked against the original image.
            for (var y = 0; y < size.Height; y++)
                for (var x = 0; x < size.Width; x++)
                {
                    var sx = Math.Clamp(key.X * 512 + x - 1, 0, width - 1); var sy = Math.Clamp(key.Y * 512 + y - 1, 0, height - 1);
                    for (var c = 0; c < 4; c++) Assert.AreEqual(pixels[(sy * width + sx) * 4 + c], tile[(y * size.Width + x) * 4 + c]);
                }
        }
        Assert.AreEqual(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(imagePath))));
        Assert.AreEqual(0, Directory.GetDirectories(Path.Combine(root, "packs"), ".building-*").Length);
        File.Delete(imagePath); File.Delete(metadataPath);
        using var independent = new MapPackage(Path.Combine(Path.GetDirectoryName(reportPath)!, report.Results[1].File));
        Assert.AreEqual(Transform, independent.Map.WorldToPixel);
    }
    [TestMethod]
    public void FractionalViewportDoesNotDrawHairlinesAcrossRoadsAtTileBoundaries()
    {
        const int width = 1025, height = 1027;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4; var road = Math.Abs(x - 512) <= 2 || Math.Abs(y - 512) <= 2;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = road ? (byte)255 : (byte)0;
            pixels[i + 3] = x == width - 1 && y == height - 1 ? (byte)0 : (byte)255;
        }
        var imagePath = Path.Combine(root, "map.png"); File.WriteAllBytes(imagePath, TileCodec.Encode(pixels, width, height, "png", 100));
        var metadataPath = Path.Combine(root, "map.json");
        File.WriteAllBytes(metadataPath, Metadata(width, height, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(imagePath)))));
        var result = MapPackBuilder.Build(metadataPath, Path.Combine(root, "render"), null, default, [new("exact", "Exact", "png", 100, 1)]);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var cache = new MapTileCache(new MapPackage(Path.Combine(Path.GetDirectoryName(result)!, "exact.lfzmap")));
                var view = new MapView(); view.Attach(cache); view.Viewport.SetCenter(new(512.375, 512.625)); view.Viewport.SetZoom(1);
                view.Measure(new(200, 200)); view.Arrange(new(0, 0, 200, 200)); view.UpdateLayout();
                var first = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); first.Render(view);
                var required = cache.Package.TilesIn(view.Viewport.Visible(200, 200), 1).ToArray();
                Assert.IsTrue(SpinWait.SpinUntil(() => required.All(k => cache.Get(k) is not null), TimeSpan.FromSeconds(3)));
                view.InvalidateVisual(); view.UpdateLayout();
                var rendered = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); rendered.Render(view);
                var actual = new byte[200 * 200 * 4]; rendered.CopyPixels(actual, 800, 0);
                for (var y = 30; y < 60; y++)
                    for (var x = 99; x <= 100; x++)
                        Assert.IsTrue(actual[(y * 200 + x) * 4] >= 250, $"Road seam at {x},{y}: {actual[(y * 200 + x) * 4]}");
                view.Attach(null);
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure is not null) throw new AssertFailedException("Map rendering failed.", failure);
    }
    [TestMethod]
    public void TransparentRoadTilesReplaceTheCoarseFallbackWithoutAHalo()
    {
        const int width = 1025, height = 1027;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) for (var x = 511; x <= 513; x++)
        { var i = (y * width + x) * 4; pixels[i] = pixels[i + 1] = pixels[i + 2] = 247; pixels[i + 3] = 255; }
        var image = Path.Combine(root, "map.png"); File.WriteAllBytes(image, TileCodec.Encode(pixels, width, height, "png", 100));
        var metadata = Path.Combine(root, "map.json"); File.WriteAllBytes(metadata, Metadata(width, height, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(image)))));
        var report = MapPackBuilder.Build(metadata, Path.Combine(root, "transparent"), null, default, [new("exact", "Exact", "png", 100, 1)]);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var cache = new MapTileCache(new MapPackage(Path.Combine(Path.GetDirectoryName(report)!, "exact.lfzmap")));
                var view = new MapView(); view.Attach(cache); view.Viewport.SetCenter(new(512, 512)); view.Viewport.SetZoom(1);
                view.Measure(new(200, 200)); view.Arrange(new(0, 0, 200, 200)); view.UpdateLayout();
                var bitmap = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                var required = cache.Package.Manifest.Levels.Where(l => l.Downsample == 1 || l == cache.Package.Manifest.Levels[^1])
                    .SelectMany(l => cache.Package.TilesIn(view.Viewport.Visible(200, 200), l.Downsample)).ToArray();
                Assert.IsTrue(SpinWait.SpinUntil(() => required.All(k => cache.Get(k) is not null), TimeSpan.FromSeconds(3)));
                view.InvalidateVisual(); view.UpdateLayout(); bitmap = new(200, 200, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                var actual = new byte[200 * 200 * 4]; bitmap.CopyPixels(actual, 800, 0);
                for (var y = 20; y < 70; y++) for (var x = 105; x <= 107; x++)
                {
                    var i = (y * 200 + x) * 4;
                    Assert.AreEqual((byte)25, actual[i], "Coarse road leaked through transparent detail.");
                    Assert.AreEqual((byte)19, actual[i + 1]); Assert.AreEqual((byte)13, actual[i + 2]);
                }
                Assert.IsTrue(actual[(50 * 200 + 100) * 4] > 240); view.Attach(null);
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure is not null) throw new AssertFailedException("Transparent map rendering failed.", failure);
    }
    [TestMethod]
    public void JpegFallbackPreservesTransparentPixels()
    {
        var pixels = Pattern(73, 57);
        var encoded = TileCodec.Encode(pixels, 73, 57, "jpeg", 90);
        Assert.AreEqual((byte)137, encoded[0]); // Transparent tiles remain PNG.
        var decoded = TileCodec.DecodeRgba(encoded, 73, 57);
        for (var i = 3; i < pixels.Length; i += 4) Assert.AreEqual(pixels[i], decoded[i]);
    }
    [TestMethod]
    public void CancellationAndWrongSourceHashDoNotLeaveAnExport()
    {
        var pixels = Pattern(33, 31); File.WriteAllBytes(Path.Combine(root, "map.png"), TileCodec.Encode(pixels, 33, 31, "png", 100));
        var json = Path.Combine(root, "map.json"); File.WriteAllBytes(json, Metadata(33, 31, new('0', 64)));
        var output = Path.Combine(root, "cancelled");
        Assert.ThrowsExactly<InvalidDataException>(() => MapPackBuilder.Build(json, output, null, default));
        Assert.IsFalse(Directory.Exists(output));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => MapPackBuilder.Build(json, output, null, cancel.Token));
    }
    [TestMethod]
    public async Task OfficialParserAndHubDeliverWorldCoordinatesOverLocalUdp()
    {
        using var receiverReservation = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)receiverReservation.Client.LocalEndPoint!).Port; receiverReservation.Close();
        var options = new TelemetryOptions("127.0.0.1", port, SubscriberCapacity: 2);
        await using var hub = new TelemetryHub(new UdpTelemetrySource(options), options);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var subscription = await hub.SubscribeAsync("map-verification-loopback", cancel.Token);
        using var sender = new UdpClient(); var packet = Packet(10, -1234.5f, 567.25f, 4321.75f, 1);
        while (!subscription.Frames.TryPeek(out _))
        { await sender.SendAsync(packet, new IPEndPoint(IPAddress.Loopback, port), cancel.Token); await Task.Delay(20, cancel.Token); }
        var frame = await subscription.Frames.ReadAsync(cancel.Token);
        var tracker = new MapPositionTracker(Map()); tracker.Accept(frame, DateTimeOffset.UtcNow);
        Assert.AreEqual(Map().WorldToPixel.Transform(-1234.5, 4321.75), tracker.Latest!.Pixel);
        Assert.AreEqual(567.25d, tracker.Latest.Elevation);
    }
    private static byte[] Pattern(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            var transparent = x >= width - 17 && y >= height - 19;
            pixels[i] = transparent ? (byte)0 : (byte)(x % 256);
            pixels[i + 1] = transparent ? (byte)0 : (byte)(y % 256);
            pixels[i + 2] = transparent ? (byte)0 : (byte)((x + y) % 256);
            pixels[i + 3] = transparent ? (byte)0 : (byte)255;
        }
        return pixels;
    }
}
