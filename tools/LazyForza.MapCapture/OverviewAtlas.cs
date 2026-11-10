using System.Text.Json;
using OpenCvSharp;
using OpenCvSharp.Features2D;

namespace LazyForza.MapCapture;

public sealed class OverviewRecord
{
    public int FormatVersion { get; init; } = 1;
    public string MapId { get; init; } = "";
    public string ImageFile { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public double CaptureScale { get; init; } = 1;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Confirmed { get; set; }
    public List<PixelRect> SeenRegions { get; set; } = [];
    public List<PixelRect> RequiredRegions { get; set; } = [];
    public PixelRect? LastView { get; set; }
    public int RecordedViews { get; set; }
    public bool RectangularCoverage { get; set; }
}

public sealed class OverviewAtlas : IDisposable
{
    public OverviewRecord Record { get; }
    public Mat Image { get; private set; }
    private Mat? previous;
    private int previousX, previousY;
    public bool HasExpandedCoverage => Record.LastView is { } view &&
        Record.SeenRegions.Sum(r => (long)r.Width * r.Height) > (long)view.Width * view.Height * 1.1;

    public OverviewAtlas(string mapId, double captureScale)
    {
        Record = new() { MapId = mapId, CaptureScale = captureScale };
        Image = new();
    }
    private OverviewAtlas(OverviewRecord record, Mat image) { Record = record; Image = image; }

    internal OverviewAtlas Snapshot() => new(
        JsonSerializer.Deserialize<OverviewRecord>(JsonSerializer.Serialize(Record, CaptureJson.Options), CaptureJson.Options)!, Image.Clone());

    public bool Add(Mat nativeCrop)
    {
        using var frame = new Mat(); Cv2.Resize(nativeCrop, frame, new Size(), Record.CaptureScale, Record.CaptureScale, InterpolationFlags.Area);
        // Fractional alpha at mask rims remains unavailable to image matching.
        using (var alpha = new Mat())
        {
            Cv2.ExtractChannel(frame, alpha, 3); Cv2.Threshold(alpha, alpha, 254, 255, ThresholdTypes.Binary); Cv2.InsertChannel(alpha, frame, 3);
        }
        int x, y;
        if (Image.Empty()) { x = y = 0; }
        else if (previous is not null)
        {
            var delta = Vision.Register(previous, frame); x = previousX + (int)Math.Round(delta.X); y = previousY + (int)Math.Round(delta.Y);
            if (Math.Abs(delta.X) < 3 && Math.Abs(delta.Y) < 3) return false;
        }
        else
        {
            var location = OverviewMatcher.Match(Image, frame);
            if (Math.Abs(location.Scale - 1) > .01) throw new InvalidDataException("登记倍率与已保存总览不同，请调回登记时的倍率。");
            x = (int)Math.Round(location.X); y = (int)Math.Round(location.Y);
        }
        Place(frame, x, y);
        return true;
    }

    // Coordinates are measured from overlapping frames by OverviewRecorder. The
    // returned shift keeps its tracking references aligned when the canvas grows.
    internal Point Place(Mat frame, int x, int y)
    {
        if (frame.Empty() || frame.Type() != MatType.CV_8UC4) throw new InvalidDataException("总览画面格式无效。");
        var left = Math.Min(0, x); var top = Math.Min(0, y);
        var width = Math.Max(Image.Width, x + frame.Width) - left; var height = Math.Max(Image.Height, y + frame.Height) - top;
        if ((long)width * height > 32_000_000) throw new InvalidDataException("总览已达到图像大小上限，已保留登记范围。");
        var combined = new Mat(height, width, MatType.CV_8UC4, Scalar.All(0));
        if (!Image.Empty()) using (var oldArea = new Mat(combined, new Rect(-left, -top, Image.Width, Image.Height))) Image.CopyTo(oldArea);
        using (var area = new Mat(combined, new Rect(x - left, y - top, frame.Width, frame.Height)))
        using (var mask = new Mat()) { Cv2.ExtractChannel(frame, mask, 3); frame.CopyTo(area, mask); }
        Image.Dispose(); Image = combined;
        var excluded = MapRegions.Subtract(Record.SeenRegions, Record.RequiredRegions).Select(r => r.Offset(-left, -top)).ToArray();
        Record.SeenRegions = MapRegions.Union(Record.SeenRegions.Select(r => r.Offset(-left, -top))
            .Append(new(x - left, y - top, frame.Width, frame.Height)));
        Record.RequiredRegions = Record.RectangularCoverage ? [new(0, 0, width, height)] : MapRegions.Subtract(Record.SeenRegions, excluded);
        Record.Confirmed = false;
        Record.LastView = new(x - left, y - top, frame.Width, frame.Height);
        Record.Width = width; Record.Height = height;
        Record.RecordedViews++;
        previous?.Dispose(); previous = frame.Clone(); previousX = x - left; previousY = y - top;
        return new(-left, -top);
    }

    public void Select(PixelRect region, bool include)
    {
        if (Record.RectangularCoverage) throw new InvalidOperationException("矩形地图范围内的缺口需要补齐。");
        var parts = Record.SeenRegions.Select(r => MapCoverage.Intersection(r, region, out var overlap) ? overlap : null)
            .Where(r => r is not null).Cast<PixelRect>();
        Record.RequiredRegions = include ? MapRegions.Union(Record.RequiredRegions.Concat(parts)) : MapRegions.Subtract(Record.RequiredRegions, [region]);
        Record.Confirmed = false;
    }

    public void Confirm()
    {
        if (Record.RequiredRegions.Count == 0) throw new InvalidDataException("请在总览中保留需要采集的区域。");
        if (!HasExpandedCoverage) throw new InvalidDataException("目前只登记到起始画面，请继续移动地图登记范围。");
        Record.Confirmed = true;
    }

    public void RequireRectangle()
    {
        if (Image.Empty()) throw new InvalidOperationException("请先登记地图范围。");
        Record.RectangularCoverage = true;
        Record.RequiredRegions = [new(0, 0, Image.Width, Image.Height)];
    }

    public string Save(string directory)
    {
        if (Image.Empty()) throw new InvalidDataException("尚未登记地图画面。");
        CaptureSession.RejectLinks(directory); Directory.CreateDirectory(directory);
        var metadata = Path.Combine(directory, Record.MapId + ".overview.json"); CaptureSession.RejectLinks(metadata);
        var oldName = Record.ImageFile; var oldHash = Record.Sha256;
        if (string.IsNullOrEmpty(oldName) && File.Exists(metadata))
        {
            var prior = JsonSerializer.Deserialize<OverviewRecord>(File.ReadAllText(metadata), CaptureJson.Options);
            if (prior?.MapId == Record.MapId) { oldName = prior.ImageFile; oldHash = prior.Sha256; }
        }
        var name = $"{Record.MapId}.overview-{Guid.NewGuid():N}.png";
        var path = Path.Combine(directory, name); CaptureSession.RejectLinks(path); Cv2.ImWrite(path, Image);
        Record.ImageFile = name; Record.Sha256 = CaptureSession.Hash(path);
        CaptureSession.WriteJson(metadata, Record);
        // Only replace this atlas's previously registered image, after the new pair is saved.
        if (IsOwnedImage(oldName, Record.MapId))
        {
            var old = Path.Combine(directory, oldName); CaptureSession.RejectLinks(old);
            if (File.Exists(old) && CaptureSession.Hash(old) == oldHash) File.Delete(old);
        }
        return metadata;
    }

    public static OverviewAtlas Open(string path)
    {
        CaptureSession.RejectLinks(path);
        var record = JsonSerializer.Deserialize<OverviewRecord>(File.ReadAllText(path), CaptureJson.Options) ?? throw new InvalidDataException("总览记录为空。");
        if (record.FormatVersion != 1 || !IsOwnedImage(record.ImageFile, record.MapId) ||
            !double.IsFinite(record.CaptureScale) || record.CaptureScale <= 0 || record.CaptureScale > 1 ||
            record.Width < 1 || record.Height < 1 || (long)record.Width * record.Height > 32_000_000)
            throw new InvalidDataException("总览记录无效。");
        foreach (var r in record.SeenRegions.Concat(record.RequiredRegions)) r.Validate(record.Width, record.Height);
        if (record.RectangularCoverage)
        {
            if (record.RequiredRegions.Count != 1 || record.RequiredRegions[0] != new PixelRect(0, 0, record.Width, record.Height))
                throw new InvalidDataException("总览的矩形范围记录无效。");
        }
        else if (MapRegions.Subtract(record.RequiredRegions, record.SeenRegions).Count != 0) throw new InvalidDataException("确认范围超出了已登记的总览。");
        var imagePath = Path.Combine(Path.GetDirectoryName(path)!, record.ImageFile); CaptureSession.RejectLinks(imagePath);
        if (CaptureSession.Hash(imagePath) != record.Sha256) throw new InvalidDataException("总览图片校验失败。");
        var image = Cv2.ImRead(imagePath, ImreadModes.Unchanged);
        if (image.Width != record.Width || image.Height != record.Height || image.Type() != MatType.CV_8UC4)
        { image.Dispose(); throw new InvalidDataException("总览图片尺寸无效。"); }
        return new(record, image);
    }

    private static bool IsOwnedImage(string name, string mapId) =>
        System.Text.RegularExpressions.Regex.IsMatch(mapId, "^[A-Za-z0-9_-]{1,80}$") &&
        System.Text.RegularExpressions.Regex.IsMatch(name, "^" + System.Text.RegularExpressions.Regex.Escape(mapId) + "\\.overview-[0-9a-f]{32}\\.png$");
    public void Dispose() { Image.Dispose(); previous?.Dispose(); }
}

public static class OverviewMatcher
{
    // This image is only used for locating a view or selecting landmarks. It is
    // never a final map tile. Terrain features determine the location even when
    // the reticle is hidden, clipped, or cannot be distinguished from terrain.
    public static Mat PrepareDetail(Mat frame, CaptureProfile profile, PixelRect player)
    {
        profile.Validate(); player.Validate(frame.Width, frame.Height);
        if (frame.Size() != new Size(profile.Width, profile.Height))
            throw new InvalidDataException("当前地图画面尺寸与配置不一致，请重新读取画面。");
        var masks = new List<PixelRect>
        { Vision.PlayerExclusion(player, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y) };
        using var cursor = new MapCursor();
        try
        {
            var location = cursor.Locate(frame);
            masks.Add(location.Exclusion(profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y));
        }
        catch (InvalidDataException) { }
        var image = Vision.CropAndMask(frame, profile.Crop, masks, 0, 0);
        RoadPointer.Mask(image, RoadPointer.Find(frame, profile.Width).Select(r => r.Offset(-profile.Crop.X, -profile.Crop.Y)));
        return image;
    }

    public static GuideLocation Match(Mat overview, Mat detail)
    {
        var gf = Math.Min(1, 2400d / overview.Width); var df = Math.Min(1, 1400d / detail.Width);
        using var ga = Vision.Gray(overview); using var gb = Vision.Gray(detail);
        using var a = new Mat(); using var b = new Mat();
        Cv2.Resize(ga, a, new Size(), gf, gf); Cv2.Resize(gb, b, new Size(), df, df);
        using var ma = Vision.ValidMask(overview, a.Size()); using var mb = Vision.ValidMask(detail, b.Size());
        using var sift = SIFT.Create(8000); using var da = new Mat(); using var db = new Mat();
        sift.DetectAndCompute(a, ma, out var ka, da); sift.DetectAndCompute(b, mb, out var kb, db);
        if (da.Empty() || db.Empty()) throw new InvalidDataException("自动定位未找到足够路口，请使用地标定位。");
        using var matcher = new BFMatcher(NormTypes.L2);
        var matches = matcher.KnnMatch(db, da, 2).Where(m => m.Length == 2 && m[0].Distance < .65 * m[1].Distance)
            .Select(m => m[0]).ToArray();
        if (matches.Length < 24) throw new InvalidDataException("自动定位不确定，请使用地标定位。");
        var from = matches.Select(m => kb[m.QueryIdx].Pt).ToArray(); var to = matches.Select(m => ka[m.TrainIdx].Pt).ToArray();
        using var source = InputArray.Create(from); using var destination = InputArray.Create(to); using var inliers = new Mat();
        using var matrix = Cv2.EstimateAffinePartial2D(source, destination, inliers, RobustEstimationAlgorithms.RANSAC, 2, 3000, .995, 10);
        if (matrix is null || matrix.Empty() || Cv2.CountNonZero(inliers) < Math.Max(24, matches.Length * .55)) throw new InvalidDataException("自动定位有歧义，请使用地标定位。");
        var sx = matrix.At<double>(0, 0); var rotation = matrix.At<double>(1, 0);
        if (sx <= 0 || Math.Abs(rotation / sx) > .015) throw new InvalidDataException("地图方向或定位结果不一致，请使用地标定位。");
        var reliable = Enumerable.Range(0, from.Length).Where(i => inliers.At<byte>(i) != 0).ToArray();
        if (reliable.Max(i => from[i].X) - reliable.Min(i => from[i].X) < b.Width * .2 ||
            reliable.Max(i => from[i].Y) - reliable.Min(i => from[i].Y) < b.Height * .2)
            throw new InvalidDataException("匹配位置过于集中，请使用地标定位。");
        var result = new GuideLocation(sx * df / gf, matrix.At<double>(0, 2) / gf, matrix.At<double>(1, 2) / gf);
        result.Validate(); return result;
    }

    public static GuideLocation FromLandmarks(IReadOnlyList<Point2d> guide, IReadOnlyList<Point2d> detail)
    {
        if (guide.Count != 3 || detail.Count != 3) throw new InvalidDataException("请依次点出三组相同的路口。");
        var gx = guide.Average(p => p.X); var gy = guide.Average(p => p.Y);
        var dx = detail.Average(p => p.X); var dy = detail.Average(p => p.Y);
        var variance = detail.Sum(p => Math.Pow(p.X - dx, 2) + Math.Pow(p.Y - dy, 2));
        if (variance < 40000) throw new InvalidDataException("三个路口太近，请选择分散一些的位置。");
        var scale = guide.Zip(detail, (a, b) => (a.X - gx) * (b.X - dx) + (a.Y - gy) * (b.Y - dy)).Sum() / variance;
        var result = new GuideLocation(scale, gx - scale * dx, gy - scale * dy); result.Validate();
        var error = guide.Zip(detail, (a, b) => Math.Sqrt(Math.Pow(a.X - result.X - scale * b.X, 2) + Math.Pow(a.Y - result.Y - scale * b.Y, 2))).Max();
        if (error > 12) throw new InvalidDataException("这三组位置没有对上，请检查标号对应的路口。");
        return result;
    }
}
