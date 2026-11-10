using System.IO.Compression;
using System.Text.Json;

namespace LazyForza.Maps;

public sealed record MapLevel(int Downsample, int Width, int Height);
public readonly record struct MapTileKey(int Downsample, int X, int Y)
{
    public string EntryName => $"tiles/{Downsample}/{Y}/{X}.tile";
}
public sealed record MapPackageManifest(int FormatVersion, string Profile, string Codec, int Quality, int TileSize, int Gutter,
    int NativeWidth, int NativeHeight, string SourceSha256, MapLevel[] Levels);

public sealed class MapPackage : IDisposable
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object sync = new();
    private readonly ZipArchive archive;
    private bool disposed;
    public MapPackageManifest Manifest { get; }
    public MapMetadata Map { get; }
    public string Path { get; }
    public MapPackage(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        archive = ZipFile.OpenRead(Path);
        try
        {
            Manifest = JsonSerializer.Deserialize<MapPackageManifest>(ReadEntry("manifest.json", 64 * 1024), JsonOptions)
                ?? throw new InvalidDataException("地图包清单为空。");
            Map = MapMetadata.Parse(ReadEntry("map.json", 8 * 1024 * 1024));
            if (Manifest.FormatVersion != 1 || Manifest.TileSize != 512 || Manifest.Gutter != 1 ||
                Manifest.NativeWidth != Map.Width || Manifest.NativeHeight != Map.Height ||
                !string.Equals(Manifest.SourceSha256, Map.ImageSha256, StringComparison.OrdinalIgnoreCase) ||
                Manifest.Levels.Length is < 1 or > 18 || Manifest.Levels[0].Downsample is not (1 or 2))
                throw new InvalidDataException("地图包与坐标文件不匹配。");
            for (var i = 0; i < Manifest.Levels.Length; i++)
            {
                var level = Manifest.Levels[i];
                if (level.Downsample != Manifest.Levels[0].Downsample * (1 << i) ||
                    level.Width != DivideUp(Map.Width, level.Downsample) || level.Height != DivideUp(Map.Height, level.Downsample))
                    throw new InvalidDataException("地图缩放层级无效。");
            }
            if (Math.Max(Manifest.Levels[^1].Width, Manifest.Levels[^1].Height) > Manifest.TileSize)
                throw new InvalidDataException("地图包缺少总览层。");
            if (archive.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != archive.Entries.Count)
                throw new InvalidDataException("地图包包含重复条目。");
            foreach (var level in Manifest.Levels)
                foreach (var tile in TilesIn(new(0, 0, Map.Width, Map.Height), level.Downsample))
                    if (archive.GetEntry(tile.EntryName) is null) throw new InvalidDataException("地图包缺少图片分块。");
        }
        catch { archive.Dispose(); throw; }
    }
    public static int DivideUp(int value, int divisor) => (value + divisor - 1) / divisor;
    public MapLevel Level(int downsample) => Manifest.Levels.First(l => l.Downsample == downsample);
    public MapLevel ChooseLevel(double nativePixelsToDevicePixels) =>
        Manifest.Levels.LastOrDefault(l => l.Downsample * nativePixelsToDevicePixels <= 1.25) ?? Manifest.Levels[0];
    public IEnumerable<MapTileKey> TilesIn(MapRect native, int downsample)
    {
        var level = Level(downsample); var span = (double)Manifest.TileSize * downsample;
        var left = Math.Max(0, (int)Math.Floor(native.X / span)); var top = Math.Max(0, (int)Math.Floor(native.Y / span));
        var right = Math.Min(DivideUp(level.Width, Manifest.TileSize), (int)Math.Ceiling(native.Right / span));
        var bottom = Math.Min(DivideUp(level.Height, Manifest.TileSize), (int)Math.Ceiling(native.Bottom / span));
        for (var y = top; y < bottom; y++) for (var x = left; x < right; x++) yield return new(downsample, x, y);
    }
    public MapRect TileBounds(MapTileKey key)
    {
        var size = Manifest.TileSize * key.Downsample;
        var x = key.X * size; var y = key.Y * size;
        return new(x, y, Math.Min(size, Map.Width - x), Math.Min(size, Map.Height - y));
    }
    public (int Width, int Height) TileImageSize(MapTileKey key)
    {
        var level = Level(key.Downsample);
        return (Math.Min(Manifest.TileSize, level.Width - key.X * Manifest.TileSize) + 2,
            Math.Min(Manifest.TileSize, level.Height - key.Y * Manifest.TileSize) + 2);
    }
    public byte[] ReadTile(MapTileKey key)
    {
        var size = TileImageSize(key);
        if (size.Width <= 2 || size.Height <= 2 || key.X < 0 || key.Y < 0) throw new InvalidDataException("地图分块坐标无效。");
        lock (sync) { ObjectDisposedException.ThrowIf(disposed, this); return ReadEntry(key.EntryName, 4 * 1024 * 1024); }
    }
    private byte[] ReadEntry(string name, int limit)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException($"地图包缺少 {name}。");
        if (entry.Length < 1 || entry.Length > limit) throw new InvalidDataException("地图包条目大小无效。");
        using var input = entry.Open(); var data = new byte[(int)entry.Length]; input.ReadExactly(data);
        if (input.ReadByte() != -1) throw new InvalidDataException("地图包条目长度不一致。");
        return data;
    }
    public void Dispose() { lock (sync) { if (disposed) return; disposed = true; archive.Dispose(); } }
}
