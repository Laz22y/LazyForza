using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LazyForza.MapVerify;

public sealed record CompressionProfile(string Id, string Name, string Codec, int Quality, int Downsample)
{
    public static readonly CompressionProfile Roads = new("roads", "道路简图 · 原分辨率", "png", 100, 1);
    public static readonly CompressionProfile[] Defaults =
    [
        new("webp-85", "WebP 85 · 原分辨率", "webp", 85, 1),
        new("webp-92", "WebP 92 · 原分辨率", "webp", 92, 1),
        new("jpeg-90", "JPEG 90 · 原分辨率", "jpeg", 90, 1),
        new("webp-half-85", "WebP 85 · 半分辨率", "webp", 85, 2)
    ];
}
public sealed record QualitySample(string Id, string Name, int X, int Y, int Width, int Height, string OriginalFile);
public sealed record SampleMetric(string SampleId, double PsnrDb, double MeanAbsoluteError, double WhiteRoadError);
public sealed record CompressionResult(CompressionProfile Profile, string File, long Bytes, string Sha256, SampleMetric[] Samples);
public sealed record CompressionReport(int FormatVersion, string SourceMetadata, string SourceSha256, long OriginalBytes,
    int Width, int Height, double Seconds, QualitySample[] Samples, CompressionResult[] Results);

public static class MapPackBuilder
{
    public static string Build(string metadataPath, string outputRoot, IProgress<string>? progress, CancellationToken token,
        IReadOnlyList<CompressionProfile>? profiles = null)
    {
        profiles ??= CompressionProfile.Defaults;
        if (profiles.Count == 0 || profiles.Any(p => p.Downsample is not (1 or 2) || p.Codec is not ("jpeg" or "webp" or "png") ||
            p.Quality is < 0 or > 100 || p.Id.Length is < 1 or > 50 || p.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) ||
            profiles.Select(p => p.Id).Distinct().Count() != profiles.Count) throw new ArgumentException("地图压缩方案无效。");
        var timer = Stopwatch.StartNew(); metadataPath = Path.GetFullPath(metadataPath); outputRoot = Path.GetFullPath(outputRoot);
        var metadataBytes = File.ReadAllBytes(metadataPath); var map = MapMetadata.Parse(metadataBytes);
        var imagePath = Path.Combine(Path.GetDirectoryName(metadataPath)!, map.Image);
        progress?.Report("校验原图与坐标文件");
        token.ThrowIfCancellationRequested();
        using (var input = File.OpenRead(imagePath))
            if (!Convert.ToHexString(SHA256.HashData(input)).Equals(map.ImageSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("原图与坐标文件的校验值不一致。");
        Directory.CreateDirectory(outputRoot);
        var stamp = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var work = Path.Combine(outputRoot, ".building-" + stamp); Directory.CreateDirectory(work);
        var destination = Path.Combine(outputRoot, "maps-" + stamp);
        var writers = new List<PackWriter>();
        try
        {
            var levels = new List<MapLevel>(); var factor = 1;
            do
            {
                levels.Add(new(factor, MapPackage.DivideUp(map.Width, factor), MapPackage.DivideUp(map.Height, factor)));
                if (Math.Max(levels[^1].Width, levels[^1].Height) <= 512) break;
                factor *= 2;
            } while (true);
            // Small synthetic fixtures also need a half-resolution root.
            if (profiles.Any(p => p.Downsample == 2) && levels.Count == 1)
                throw new ArgumentException("半分辨率方案需要大于 512 像素的地图。");
            foreach (var profile in profiles)
                writers.Add(new(work, profile, new(1, profile.Name, profile.Codec, profile.Quality, 512, 1,
                    map.Width, map.Height, map.ImageSha256, levels.Where(l => l.Downsample >= profile.Downsample).ToArray()), metadataBytes));
            var samples = CreateSamples(map);
            Directory.CreateDirectory(Path.Combine(work, "samples"));
            var lookup = samples.ToDictionary(s => (s.X / 512, s.Y / 512));
            void Emit(int scale, int x, int y, int h, byte[] pixels)
            {
                token.ThrowIfCancellationRequested();
                var w = pixels.Length / (h + 2) / 4;
                foreach (var writer in writers)
                    if (scale >= writer.Profile.Downsample)
                        writer.Write(new(scale, x, y), TileCodec.Encode(pixels, w, h + 2, writer.Profile.Codec, writer.Profile.Quality));
                if (scale == 1 && lookup.TryGetValue((x, y), out var sample))
                {
                    var body = new byte[(w - 2) * h * 4];
                    for (var row = 0; row < h; row++) Buffer.BlockCopy(pixels, ((row + 1) * w + 1) * 4, body, row * (w - 2) * 4, (w - 2) * 4);
                    File.WriteAllBytes(Path.Combine(work, sample.OriginalFile), TileCodec.Encode(body, w - 2, h, "png", 100));
                }
            }
            using (var png = new PngRows(imagePath))
            {
                if (png.Width != map.Width || png.Height != map.Height) throw new InvalidDataException("原图尺寸与坐标文件不符。");
                var pyramid = new PyramidRows(map.Width, map.Height, 1, Emit);
                for (var row = 0; row < png.Height; row++)
                {
                    token.ThrowIfCancellationRequested(); pyramid.Add(png.ReadRow());
                    if (row % 512 == 0) progress?.Report($"制作地图包  {100d * row / png.Height:F0}%");
                }
                png.Finish(); pyramid.Finish();
            }
            foreach (var writer in writers) writer.Dispose();
            progress?.Report("检查地图包与道路细节");
            var results = new List<CompressionResult>();
            foreach (var writer in writers)
            {
                token.ThrowIfCancellationRequested();
                using var package = new MapPackage(writer.Path);
                // Decode every tile once, including gutters and transparent edge tiles.
                foreach (var level in package.Manifest.Levels)
                    foreach (var key in package.TilesIn(new(0, 0, map.Width, map.Height), level.Downsample))
                    {
                        token.ThrowIfCancellationRequested();
                        var size = package.TileImageSize(key); TileCodec.DecodeRgba(package.ReadTile(key), size.Width, size.Height);
                    }
                var metrics = samples.Select(s =>
                {
                    var original = TileCodec.DecodeRgba(File.ReadAllBytes(Path.Combine(work, s.OriginalFile)), s.Width, s.Height);
                    var compressed = QualityComparison.Pixels(package, s);
                    return QualityComparison.Measure(s.Id, original, compressed);
                }).ToArray();
                using var input = File.OpenRead(writer.Path);
                results.Add(new(writer.Profile, Path.GetFileName(writer.Path), input.Length, Convert.ToHexString(SHA256.HashData(input)), metrics));
            }
            var report = new CompressionReport(1, metadataPath, map.ImageSha256, new FileInfo(imagePath).Length,
                map.Width, map.Height, timer.Elapsed.TotalSeconds, samples, results.ToArray());
            File.WriteAllText(Path.Combine(work, "comparison.json"), JsonSerializer.Serialize(report, MapPackage.JsonOptions));
            Directory.Move(work, destination);
            progress?.Report("地图包已准备好");
            return Path.Combine(destination, "comparison.json");
        }
        catch
        {
            foreach (var writer in writers) writer.Dispose();
            // Only this invocation's freshly-created working directory may be removed.
            if (Path.GetDirectoryName(Path.GetFullPath(work)) == outputRoot && Path.GetFileName(work) == ".building-" + stamp)
                Directory.Delete(work, true);
            throw;
        }
    }
    internal static QualitySample[] CreateSamples(MapMetadata map)
    {
        var points = map.CheckPoints.Select(p => ($"标定点 {p.Id + 1}", p.MeasuredPixel)).ToList();
        if (map.Id == "fh6-japan" && map.Width == 26029 && map.Height == 27987) points.Add(("体育场", new(4450, 16500)));
        if (points.Count == 0) points.Add(("地图中心", new(map.Width / 2d, map.Height / 2d)));
        return points.Select(p => (p.Item1, X: Math.Clamp((int)p.Item2.X / 512 * 512, 0, (map.Width - 1) / 512 * 512),
            Y: Math.Clamp((int)p.Item2.Y / 512 * 512, 0, (map.Height - 1) / 512 * 512)))
            .DistinctBy(p => (p.X, p.Y)).Select((p, i) => new QualitySample($"sample-{i}", p.Item1, p.X, p.Y,
                Math.Min(512, map.Width - p.X), Math.Min(512, map.Height - p.Y), $"samples/sample-{i}.png")).ToArray();
    }
    internal sealed class PackWriter : IDisposable
    {
        private readonly object sync = new(); private readonly ZipArchive zip; private bool closed;
        public string Path { get; }
        public CompressionProfile Profile { get; }
        public PackWriter(string directory, CompressionProfile profile, MapPackageManifest manifest, byte[] metadata)
        {
            Profile = profile; Path = System.IO.Path.Combine(directory, profile.Id + ".lfzmap");
            zip = ZipFile.Open(Path, ZipArchiveMode.Create);
            WriteEntry("manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, MapPackage.JsonOptions));
            WriteEntry("map.json", metadata);
        }
        private void WriteEntry(string name, byte[] bytes)
        { using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open(); stream.Write(bytes); }
        public void Write(MapTileKey key, byte[] encoded) { lock (sync) WriteEntry(key.EntryName, encoded); }
        public void Dispose() { lock (sync) { if (closed) return; closed = true; zip.Dispose(); } }
    }
}
