using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LazyForza.MapVerify;

public sealed record RoadMapReport(int FormatVersion, string SourceMetadata, string SourceSha256, int Width, int Height,
    string Algorithm, string PackageFile, long PackageBytes, string PackageSha256, string ImageFile, long ImageBytes,
    string ImageSha256, double Seconds, RoadMaskStatistics Statistics, QualitySample[] Samples);

public static class RoadMapBuilder
{
    public static string Build(string metadataPath, string outputRoot, IProgress<string>? progress, CancellationToken token)
    {
        var timer = Stopwatch.StartNew(); metadataPath = Path.GetFullPath(metadataPath); outputRoot = Path.GetFullPath(outputRoot);
        var metadataBytes = File.ReadAllBytes(metadataPath); var map = MapMetadata.Parse(metadataBytes);
        var source = Path.Combine(Path.GetDirectoryName(metadataPath)!, map.Image);
        token.ThrowIfCancellationRequested(); progress?.Report("校验原图与坐标文件");
        if (!Hash(source).Equals(map.ImageSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("原图与坐标文件的校验值不一致。");
        var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var work = Path.Combine(outputRoot, ".building-roads-" + stamp); var destination = Path.Combine(outputRoot, "roads-" + stamp);
        Directory.CreateDirectory(work);
        try
        {
            var mask = new RoadMask(map.Width, map.Height);
            var samples = Samples(map); var original = samples.Select(s => new byte[s.Width * s.Height * 4]).ToArray();
            using (var png = new PngRows(source))
            {
                if (png.Width != map.Width || png.Height != map.Height) throw new InvalidDataException("原图尺寸与坐标文件不符。");
                for (var y = 0; y < map.Height; y++)
                {
                    token.ThrowIfCancellationRequested(); var row = png.ReadRow(); mask.AddRow(row);
                    for (var i = 0; i < samples.Length; i++)
                    {
                        var s = samples[i]; if (y >= s.Y && y < s.Y + s.Height)
                            Buffer.BlockCopy(row, s.X * 4, original[i], (y - s.Y) * s.Width * 4, s.Width * 4);
                    }
                    if (y % 512 == 0) progress?.Report($"提取道路  {100d * y / map.Height:F0}%");
                }
                png.Finish();
            }
            progress?.Report("筛选连续道路、隧道与虚线"); var statistics = mask.Finish(token);
            if (statistics.WhitePixels + statistics.OrangePixels + statistics.TealPixels < 128)
                throw new InvalidDataException("未找到足够的道路线条。请选择保留原始道路配色的采集 PNG。");
            Directory.CreateDirectory(Path.Combine(work, "samples"));
            for (var i = 0; i < samples.Length; i++)
                File.WriteAllBytes(Path.Combine(work, samples[i].OriginalFile), TileCodec.Encode(original[i], samples[i].Width, samples[i].Height, "png", 100));
            var levels = new List<MapLevel>(); var factor = 1;
            do
            {
                levels.Add(new(factor, MapPackage.DivideUp(map.Width, factor), MapPackage.DivideUp(map.Height, factor)));
                if (Math.Max(levels[^1].Width, levels[^1].Height) <= 512) break;
                factor *= 2;
            } while (true);
            var previewLevel = levels.FirstOrDefault(l => Math.Max(l.Width, l.Height) <= 2048) ?? levels[^1];
            var preview = new byte[previewLevel.Width * previewLevel.Height * 4];
            var imagePath = Path.Combine(work, "roads.png");
            using (var writer = new MapPackBuilder.PackWriter(work, CompressionProfile.Roads,
                new(1, CompressionProfile.Roads.Name, "png", 100, 512, 1, map.Width, map.Height, map.ImageSha256, levels.ToArray()), metadataBytes))
            using (var png = new PngRowWriter(imagePath, map.Width, map.Height))
            {
                var pyramid = new PyramidRows(map.Width, map.Height, 1, (scale, x, y, height, pixels) =>
                {
                    token.ThrowIfCancellationRequested(); var width = pixels.Length / (height + 2) / 4;
                    writer.Write(new(scale, x, y), TileCodec.Encode(pixels, width, height + 2, "png", 100));
                    if (scale != previewLevel.Downsample) return;
                    for (var row = 0; row < height; row++)
                        Buffer.BlockCopy(pixels, ((row + 1) * width + 1) * 4, preview,
                            ((y * 512 + row) * previewLevel.Width + x * 512) * 4, (width - 2) * 4);
                });
                var above = new byte[map.Width]; var row = new byte[map.Width]; var below = new byte[map.Width]; var rgba = new byte[map.Width * 4];
                mask.ReadKinds(0, row);
                for (var y = 0; y < map.Height; y++)
                {
                    token.ThrowIfCancellationRequested(); mask.ReadKinds(y + 1, below); RoadMask.RenderRow(above, row, below, rgba);
                    png.WriteRow(rgba); pyramid.Add(rgba); (above, row, below) = (row, below, above);
                    if (y % 512 == 0) progress?.Report($"制作道路简图  {100d * y / map.Height:F0}%");
                }
                pyramid.Finish();
            }
            for (var i = 0; i < preview.Length; i += 4)
            {
                var a = preview[i + 3]; preview[i] = (byte)((preview[i] * a + 13 * (255 - a) + 127) / 255);
                preview[i + 1] = (byte)((preview[i + 1] * a + 19 * (255 - a) + 127) / 255);
                preview[i + 2] = (byte)((preview[i + 2] * a + 25 * (255 - a) + 127) / 255); preview[i + 3] = 255;
            }
            File.WriteAllBytes(Path.Combine(work, "道路简图预览.png"), TileCodec.Encode(preview, previewLevel.Width, previewLevel.Height, "png", 100));
            progress?.Report("校验道路图片、地图包与坐标");
            using (var png = new PngRows(imagePath))
            { for (var y = 0; y < png.Height; y++) { token.ThrowIfCancellationRequested(); png.ReadRow(); } png.Finish(); }
            var packagePath = Path.Combine(work, "roads.lfzmap");
            using (var package = new MapPackage(packagePath))
            {
                if (package.Map.WorldToPixel != map.WorldToPixel) throw new InvalidDataException("道路简图与原始坐标不一致。");
                foreach (var level in package.Manifest.Levels)
                    foreach (var key in package.TilesIn(new(0, 0, map.Width, map.Height), level.Downsample))
                    { token.ThrowIfCancellationRequested(); var size = package.TileImageSize(key); TileCodec.DecodeRgba(package.ReadTile(key), size.Width, size.Height); }
            }
            var imageHash = Hash(imagePath);
            var imageMetadata = JsonNode.Parse(metadataBytes)!.AsObject();
            imageMetadata["image"] = "roads.png"; imageMetadata["sha256"] = imageHash;
            imageMetadata["derivedLayer"] = new JsonObject { ["kind"] = "roads", ["algorithm"] = "fh6-road-ink-components-v1", ["sourceSha256"] = map.ImageSha256 };
            File.WriteAllText(Path.Combine(work, "roads.map.json"), imageMetadata.ToJsonString(MapPackage.JsonOptions));
            var report = new RoadMapReport(1, metadataPath, map.ImageSha256, map.Width, map.Height, "fh6-road-ink-components-v1",
                "roads.lfzmap", new FileInfo(packagePath).Length, Hash(packagePath), "roads.png", new FileInfo(imagePath).Length,
                imageHash, timer.Elapsed.TotalSeconds, statistics, samples);
            File.WriteAllText(Path.Combine(work, "roads.json"), JsonSerializer.Serialize(report, MapPackage.JsonOptions));
            Directory.Move(work, destination); progress?.Report("道路简图已就绪"); return Path.Combine(destination, "roads.json");
        }
        catch
        {
            if (Path.GetDirectoryName(Path.GetFullPath(work)) == outputRoot && Path.GetFileName(work) == ".building-roads-" + stamp)
                Directory.Delete(work, true);
            throw;
        }
    }
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    private static QualitySample[] Samples(MapMetadata map)
    {
        var samples = MapPackBuilder.CreateSamples(map).ToList();
        if (map.Id == "fh6-japan" && map.Width == 26029 && map.Height == 27987)
            foreach (var (name, x, y) in new[] { ("城区", 13400, 20500), ("雪山", 14800, 1400), ("立交", 18000, 20000), ("隧道", 23300, 10500) })
            { var id = $"road-sample-{samples.Count}"; samples.Add(new(id, name, x, y, 512, 512, $"samples/{id}.png")); }
        return samples.ToArray();
    }
}
