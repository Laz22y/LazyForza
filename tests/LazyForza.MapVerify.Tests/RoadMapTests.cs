using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.MapVerify;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class RoadMapTests
{
    private string root = "";
    [TestInitialize] public void Initialize()
    { root = Path.Combine(Path.GetTempPath(), "LazyForza.MapVerify.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
    [TestCleanup] public void Cleanup()
    {
        var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "LazyForza.MapVerify.Tests")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(root).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        Directory.Delete(root, true);
    }
    private static void Rectangle(byte[] pixels, int width, int x, int y, int w, int h, byte kind)
    {
        byte[] color = kind switch { 1 => [247, 247, 247, 255], 2 => [255, 125, 80, 255], 3 => [52, 224, 183, 255], _ => [255, 255, 255, 255] };
        for (var row = y; row < y + h; row++) for (var column = x; column < x + w; column++)
            color.CopyTo(pixels, (row * width + column) * 4);
    }
    private static RoadMask Extract(byte[] pixels, int width, int height)
    {
        var mask = new RoadMask(width, height);
        for (var y = 0; y < height; y++) mask.AddRow(pixels.AsSpan(y * width * 4, width * 4));
        mask.Finish(); return mask;
    }
    [TestMethod]
    public void PaletteSeparatesRoadInkFromSnowAndTransparentPixels()
    {
        Assert.AreEqual((byte)1, RoadMask.Classify([247, 247, 247, 255]));
        Assert.AreEqual((byte)2, RoadMask.Classify([255, 125, 80, 255]));
        Assert.AreEqual((byte)3, RoadMask.Classify([52, 224, 183, 255]));
        Assert.AreEqual((byte)0, RoadMask.Classify([255, 255, 255, 255]));
        Assert.AreEqual((byte)0, RoadMask.Classify([247, 251, 247, 255]));
        Assert.AreEqual((byte)0, RoadMask.Classify([247, 247, 247, 0]));
    }
    [TestMethod]
    public void WholeImageComponentsRetainSeparateRoadsAndRejectBrightTexture()
    {
        const int width = 1025, height = 700;
        var pixels = new byte[width * height * 4];
        Rectangle(pixels, width, 500, 0, 12, height, 1); // Crosses the 512-row tile boundary.
        Rectangle(pixels, width, 600, 200, 250, 12, 1); // A separate road, not just the largest component.
        Rectangle(pixels, width, 100, 100, 20, 20, 1); // Same ink color in a small roof/snow fragment.
        Rectangle(pixels, width, 100, 300, 200, 120, 0); // Pure-white snow.
        var mask = Extract(pixels, width, height); var row = new byte[width];
        mask.ReadKinds(511, row); Assert.AreEqual((byte)1, row[505]);
        mask.ReadKinds(512, row); Assert.AreEqual((byte)1, row[505]);
        mask.ReadKinds(205, row); Assert.AreEqual((byte)1, row[700]);
        mask.ReadKinds(110, row); Assert.AreEqual((byte)0, row[110]);
        mask.ReadKinds(350, row); Assert.AreEqual((byte)0, row[200]);
    }
    [TestMethod]
    public void TunnelOutlinesSupportShortDashesWithoutConnectingTheirGaps()
    {
        const int width = 400, height = 400;
        var pixels = new byte[width * height * 4];
        Rectangle(pixels, width, 40, 20, 2, 300, 1); // Thin tunnel outline.
        Rectangle(pixels, width, 60, 20, 2, 300, 1);
        Rectangle(pixels, width, 48, 50, 5, 8, 1); // Short white tunnel dash.
        Rectangle(pixels, width, 48, 80, 5, 8, 1);
        Rectangle(pixels, width, 300, 50, 5, 8, 1); // Unrelated white texture.
        Rectangle(pixels, width, 28, 50, 5, 8, 1); // Nearby roof fragment with a road on only one side.
        Rectangle(pixels, width, 150, 50, 5, 10, 2); // Orange and teal dashes have independent color evidence.
        Rectangle(pixels, width, 150, 80, 5, 10, 3);
        var mask = Extract(pixels, width, height); var row = new byte[width];
        mask.ReadKinds(53, row); Assert.AreEqual((byte)1, row[40]); Assert.AreEqual((byte)1, row[50]);
        Assert.AreEqual((byte)0, row[302]); Assert.AreEqual((byte)2, row[152]);
        Assert.AreEqual((byte)0, row[30]);
        mask.ReadKinds(65, row); Assert.AreEqual((byte)0, row[50]); Assert.AreEqual((byte)0, row[152]);
        mask.ReadKinds(83, row); Assert.AreEqual((byte)3, row[152]);
    }
    [TestMethod]
    public void BranchesThatMeetLateAreFilteredAsOneRoadComponent()
    {
        const int width = 400, height = 400;
        var pixels = new byte[width * height * 4];
        Rectangle(pixels, width, 100, 50, 12, 100, 1);
        Rectangle(pixels, width, 180, 50, 12, 100, 1);
        Rectangle(pixels, width, 100, 149, 92, 60, 1);
        var mask = Extract(pixels, width, height); var row = new byte[width];
        mask.ReadKinds(70, row); Assert.AreEqual((byte)1, row[105]); Assert.AreEqual((byte)1, row[185]);
        Assert.AreEqual((byte)0, row[140]);
    }
    [TestMethod]
    public void ShortTunnelOutlineFragmentsUseNearbyRoadEvidenceWithoutInventingPixels()
    {
        const int width = 400, height = 400;
        var pixels = new byte[width * height * 4];
        foreach (var x in new[] { 40, 60 })
        {
            Rectangle(pixels, width, x, 20, 2, 180, 1);
            Rectangle(pixels, width, x, 206, 2, 40, 1);
            Rectangle(pixels, width, x, 252, 2, 40, 1);
        }
        Rectangle(pixels, width, 48, 214, 5, 8, 1); Rectangle(pixels, width, 48, 266, 5, 8, 1);
        Rectangle(pixels, width, 200, 214, 2, 40, 1); // Same narrow shape, no road evidence nearby.
        var mask = Extract(pixels, width, height); var row = new byte[width];
        mask.ReadKinds(218, row); Assert.AreEqual((byte)1, row[40]); Assert.AreEqual((byte)1, row[50]);
        Assert.AreEqual((byte)0, row[200]);
        mask.ReadKinds(269, row); Assert.AreEqual((byte)1, row[40]); Assert.AreEqual((byte)1, row[50]);
        mask.ReadKinds(202, row); Assert.AreEqual((byte)0, row[40]); Assert.AreEqual((byte)0, row[60]);
    }
    private (string Metadata, string Image, string Hash) Fixture()
    {
        const int width = 1025, height = 1027;
        var pixels = new byte[width * height * 4];
        Rectangle(pixels, width, 506, 0, 12, height, 1); Rectangle(pixels, width, 0, 505, width, 12, 2);
        Rectangle(pixels, width, 100, 100, 8, 12, 3);
        var image = Path.Combine(root, "map.png"); File.WriteAllBytes(image, TileCodec.Encode(pixels, width, height, "png", 100));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(image))); var transform = new MapAffine(1.44, 0, 512, 0, -1.44, 513);
        var metadata = Path.Combine(root, "map.json");
        File.WriteAllText(metadata, JsonSerializer.Serialize(new
        {
            formatVersion = 4, mapId = "fixture", name = "Fixture", source = "Synthetic map", image = "map.png", sha256 = hash, width, height,
            worldCalibration = new { formatVersion = 1, worldAxes = "X,Z (Y retained as elevation)", worldUnit = "metres",
                pixelConvention = "origin: top-left; x: right; y: down; native pixels", worldToPixel = transform, pixelToWorld = transform.Inverse(), residuals = Array.Empty<object>() },
            calibrationPoints = Array.Empty<object>()
        }, MapPackage.JsonOptions));
        return (metadata, image, hash);
    }
    [TestMethod]
    public void RoadExportAndTilesKeepNativeGeometryTransparencyAndSourceFiles()
    {
        var source = Fixture(); var beforeMetadata = File.ReadAllBytes(source.Metadata);
        var path = RoadMapBuilder.Build(source.Metadata, Path.Combine(root, "out"), null, default);
        var report = JsonSerializer.Deserialize<RoadMapReport>(File.ReadAllBytes(path), MapPackage.JsonOptions)!; var directory = Path.GetDirectoryName(path)!;
        using var package = new MapPackage(Path.Combine(directory, report.PackageFile));
        var map = MapMetadata.Load(source.Metadata); var exported = MapMetadata.Load(Path.Combine(directory, "roads.map.json"));
        Assert.AreEqual(map.WorldToPixel, package.Map.WorldToPixel); Assert.AreEqual(map.WorldToPixel, exported.WorldToPixel);
        Assert.AreEqual(map.PixelToWorld, exported.PixelToWorld); Assert.AreEqual(map.Width, exported.Width); Assert.AreEqual(map.Height, exported.Height);
        Assert.AreEqual(report.ImageSha256, exported.ImageSha256); Assert.AreEqual(source.Hash, report.SourceSha256);
        var pixels = TileCodec.DecodeRgba(File.ReadAllBytes(Path.Combine(directory, report.ImageFile)), map.Width, map.Height);
        Assert.AreEqual((byte)0, pixels[3]); Assert.AreEqual((byte)255, pixels[(700 * map.Width + 510) * 4 + 3]);
        Assert.AreEqual((byte)96, pixels[(700 * map.Width + 505) * 4 + 3]);
        var crop = new QualitySample("crossing", "Crossing", 503, 503, 64, 65, "unused.png");
        var compared = QualityComparison.Pixels(package, crop);
        for (var y = 0; y < crop.Height; y++)
            Assert.IsTrue(pixels.AsSpan(((y + crop.Y) * map.Width + crop.X) * 4, crop.Width * 4)
                .SequenceEqual(compared.AsSpan(y * crop.Width * 4, crop.Width * 4)), "Unaligned comparison must not stretch a partial tile.");
        foreach (var key in package.TilesIn(new(0, 0, map.Width, map.Height), 1))
        {
            var size = package.TileImageSize(key); var tile = TileCodec.DecodeRgba(package.ReadTile(key), size.Width, size.Height);
            for (var y = 0; y < size.Height; y++) for (var x = 0; x < size.Width; x++)
            {
                var sx = Math.Clamp(key.X * 512 + x - 1, 0, map.Width - 1); var sy = Math.Clamp(key.Y * 512 + y - 1, 0, map.Height - 1);
                Assert.IsTrue(pixels.AsSpan((sy * map.Width + sx) * 4, 4).SequenceEqual(tile.AsSpan((y * size.Width + x) * 4, 4)), $"Tile mismatch: {key}, {x},{y}");
            }
        }
        CollectionAssert.AreEqual(beforeMetadata, File.ReadAllBytes(source.Metadata));
        Assert.AreEqual(source.Hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source.Image))));
        File.Delete(source.Image); File.Delete(source.Metadata);
        using var independent = new MapPackage(Path.Combine(directory, report.PackageFile));
        Assert.AreEqual(map.WorldToPixel.Transform(12, 34), independent.Map.WorldToPixel.Transform(12, 34));
    }
    [TestMethod]
    public void CancellationAfterExtractionStartsOnlyRemovesItsOwnStagingDirectory()
    {
        var source = Fixture(); var output = Path.Combine(root, "out"); Directory.CreateDirectory(output);
        var retained = Path.Combine(output, "existing.lfzmap"); File.WriteAllText(retained, "keep");
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsExactly<OperationCanceledException>(() => RoadMapBuilder.Build(source.Metadata, output,
            new InlineProgress(text => { if (text.StartsWith("提取道路", StringComparison.Ordinal)) cancel.Cancel(); }), cancel.Token));
        Assert.AreEqual("keep", File.ReadAllText(retained)); Assert.AreEqual(0, Directory.GetDirectories(output).Length);
        Assert.AreEqual(source.Hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source.Image))));
    }
    private sealed class InlineProgress(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
}
