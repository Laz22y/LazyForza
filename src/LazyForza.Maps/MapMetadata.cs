using System.Text.Json;

namespace LazyForza.Maps;

public sealed record MapCheckPoint(int Id, bool Validation, double WorldX, double Elevation, double WorldZ, MapPoint MeasuredPixel);

public sealed record MapMetadata(string Id, string Name, string Source, string Image, string ImageSha256,
    int Width, int Height, MapAffine WorldToPixel, MapAffine PixelToWorld, IReadOnlyList<MapCheckPoint> CheckPoints)
{
    public bool Contains(MapPoint p) => p.IsFinite && p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;
    public static MapMetadata Load(string path) => Parse(File.ReadAllBytes(path));
    public static MapMetadata Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > 8 * 1024 * 1024) throw new InvalidDataException("地图坐标文件过大。");
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var width = root.GetProperty("width").GetInt32(); var height = root.GetProperty("height").GetInt32();
        if (width is < 1 or > 100000 || height is < 1 or > 100000 || (long)width * height > 4_000_000_000)
            throw new InvalidDataException("地图尺寸超出支持范围。");
        var calibration = root.GetProperty("worldCalibration");
        if (calibration.GetProperty("formatVersion").GetInt32() != 1 ||
            calibration.GetProperty("worldAxes").GetString() != "X,Z (Y retained as elevation)" ||
            calibration.GetProperty("worldUnit").GetString() != "metres" ||
            calibration.GetProperty("pixelConvention").GetString() != "origin: top-left; x: right; y: down; native pixels")
            throw new InvalidDataException("地图坐标格式不受支持。");
        static MapAffine ReadAffine(JsonElement e) => new(e.GetProperty("a").GetDouble(), e.GetProperty("b").GetDouble(),
            e.GetProperty("c").GetDouble(), e.GetProperty("d").GetDouble(), e.GetProperty("e").GetDouble(), e.GetProperty("f").GetDouble());
        var transform = ReadAffine(calibration.GetProperty("worldToPixel")); var inverse = transform.Inverse();
        var suppliedInverse = ReadAffine(calibration.GetProperty("pixelToWorld")); suppliedInverse.Inverse();
        foreach (var p in new[] { new MapPoint(0, 0), new MapPoint(width, height) })
        {
            var a = inverse.Transform(p.X, p.Y); var b = suppliedInverse.Transform(p.X, p.Y);
            if (Math.Abs(a.X - b.X) > .001 || Math.Abs(a.Y - b.Y) > .001) throw new InvalidDataException("地图正反坐标转换不一致。");
        }
        var image = root.GetProperty("image").GetString() ?? "";
        if (image != Path.GetFileName(image) || image.IndexOfAny(['/', '\\', ':']) >= 0 || string.IsNullOrWhiteSpace(image))
            throw new InvalidDataException("地图图片文件名无效。");
        var hash = root.GetProperty("sha256").GetString() ?? "";
        if (hash.Length != 64 || hash.Any(c => !Uri.IsHexDigit(c))) throw new InvalidDataException("地图图片校验值无效。");
        var residuals = calibration.GetProperty("residuals").EnumerateArray().ToDictionary(e => e.GetProperty("targetId").GetInt32(),
            e => new MapPoint(e.GetProperty("pixelX").GetDouble(), e.GetProperty("pixelY").GetDouble()));
        var points = root.GetProperty("calibrationPoints").EnumerateArray().Select(e =>
        {
            var p = e.GetProperty("position"); var id = e.GetProperty("targetId").GetInt32();
            return new MapCheckPoint(id, e.GetProperty("validation").GetBoolean(), p.GetProperty("x").GetDouble(),
                p.GetProperty("y").GetDouble(), p.GetProperty("z").GetDouble(), residuals[id]);
        }).ToArray();
        if (points.Any(p => !p.MeasuredPixel.IsFinite || !double.IsFinite(p.WorldX) || !double.IsFinite(p.WorldZ) || !double.IsFinite(p.Elevation)))
            throw new InvalidDataException("地图标定点包含无效坐标。");
        return new(root.GetProperty("mapId").GetString() ?? "", root.GetProperty("name").GetString() ?? "",
            root.GetProperty("source").GetString() ?? "", image, hash, width, height, transform, inverse, points);
    }
}
