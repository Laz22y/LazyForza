using System.Security.Cryptography;
using System.Text.Json;
using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed class CaptureSession
{
    private readonly Dictionary<int, (List<PixelRect> Pointers, List<PixelRect> Valid)> filtered = [];
    public string DirectoryPath { get; }
    public CaptureManifest Manifest { get; }
    private CaptureSession(string path, CaptureManifest manifest) { DirectoryPath = path; Manifest = manifest; }

    public static CaptureSession Create(string outputRoot, CaptureProfile profile, SurveyPlan? plan = null)
    {
        profile.Validate();
        var root = Path.GetFullPath(outputRoot); RejectLinks(root);
        plan?.Validate(profile);
        var manifest = new CaptureManifest { FormatVersion = plan is null ? 3 : 4, Profile = profile,
            CalibrationRequired = profile.CalibrateCoordinates, SurveyPlan = plan, NativeRegistrationVersion = 1 };
        var path = Path.Combine(root, $"{profile.MapId}-{DateTime.Now:yyyyMMdd-HHmmss}-{manifest.SessionId[..8]}");
        if (Directory.Exists(path)) throw new IOException("采集目录已存在。");
        Directory.CreateDirectory(Path.Combine(path, "frames"));
        File.WriteAllText(Path.Combine(path, ".map-capture-owner"), manifest.SessionId);
        var session = new CaptureSession(path, manifest); session.Save(); return session;
    }

    public static CaptureSession Open(string path)
    {
        path = Path.GetFullPath(path); RejectLinks(path);
        var manifest = JsonSerializer.Deserialize<CaptureManifest>(File.ReadAllText(Path.Combine(path, "session.json")), CaptureJson.Options)
            ?? throw new InvalidDataException("采集记录为空。");
        manifest.Profile.Validate();
        var session = new CaptureSession(path, manifest); session.ValidateOwnership(); return session;
    }

    public void Save()
    {
        ValidateOwnership();
        foreach (var (index, masks) in filtered)
            Manifest.Tiles[index] = Manifest.Tiles[index] with { RoadPointerExclusions = masks.Pointers, ValidRegions = masks.Valid };
        WriteJson(Path.Combine(DirectoryPath, "session.json"), Manifest);
        filtered.Clear();
    }

    public void RecordDiagnostic(string stage, object details, Mat? frame = null, Mat? reference = null,
        Mat? beforePan = null, Mat? afterPan = null)
    {
        ValidateOwnership();
        WriteJson(Path.Combine(DirectoryPath, "diagnostic.json"), new { At = DateTimeOffset.Now, Stage = stage, Details = details });
        if (frame is null) return;
        var path = Path.Combine(DirectoryPath, "diagnostic.png"); RejectLinks(path);
        Cv2.ImWrite(path, frame);
        Manifest.DiagnosticFiles[Path.GetFileName(path)] = Hash(path);
        if (reference is not null)
        {
            var previousPath = Path.Combine(DirectoryPath, "diagnostic-reference.png"); RejectLinks(previousPath);
            Cv2.ImWrite(previousPath, reference);
            Manifest.DiagnosticFiles[Path.GetFileName(previousPath)] = Hash(previousPath);
        }
        foreach (var (name, image) in new[] { ("diagnostic-before-pan.png", beforePan), ("diagnostic-after-pan.png", afterPan) })
        {
            if (image is null) continue;
            var imagePath = Path.Combine(DirectoryPath, name); RejectLinks(imagePath);
            Cv2.ImWrite(imagePath, image);
            Manifest.DiagnosticFiles[name] = Hash(imagePath);
        }
        Save();
    }

    public void RecordMovement(object details)
    {
        ValidateOwnership();
        var path = Path.Combine(DirectoryPath, "movement.jsonl"); RejectLinks(path);
        var options = new JsonSerializerOptions(CaptureJson.Options) { WriteIndented = false };
        File.AppendAllText(path, JsonSerializer.Serialize(new { At = DateTimeOffset.Now, Details = details }, options) + Environment.NewLine);
    }

    public static void WriteJson<T>(string path, T value)
    {
        RejectLinks(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(file, value, CaptureJson.Options); file.Flush(true); }
        // Windows readers may briefly omit delete sharing. Keep the old complete
        // record until the atomic replacement succeeds; do not truncate it.
        for (var attempt = 0; ; attempt++)
        {
            try { File.Move(temporary, path, true); break; }
            catch (Exception error) when (attempt < 10 &&
                error is IOException or UnauthorizedAccessException && (error.HResult & 0xffff) is 5 or 32 or 33)
            { Thread.Sleep(Math.Min(attempt + 1, 4) * 25); }
        }
    }

    public TileRecord Add(Mat image, double x, double y, bool repair, RegistrationEdge? connection = null)
    {
        ValidateOwnership();
        if (Manifest.Tiles.Count >= Manifest.Profile.MaximumFrames) throw new InvalidDataException("已达到截图数量上限，保留当前采集。");
        if (image.Width != Manifest.Profile.Crop.Width || image.Height != Manifest.Profile.Crop.Height || image.Type() != MatType.CV_8UC4)
            throw new InvalidDataException("截图尺寸或像素格式改变。");
        var index = Manifest.Tiles.Count; var name = $"tile-{index:D6}.png";
        if (connection is not null && (connection.To != index || connection.From < 0 || connection.From >= index))
            throw new InvalidDataException("新截图的配准连接无效。");
        var path = FramePath(index, name);
        using var clean = image.Clone();
        var pointers = RoadPointer.Find(clean, Manifest.Profile.Width); RoadPointer.Mask(clean, pointers);
        Cv2.ImEncode(".png", clean, out var encoded, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { file.Write(encoded); file.Flush(true); }
        var record = new TileRecord(index, name, Convert.ToHexString(SHA256.HashData(encoded)), x, y, repair, MapRegions.ValidPixels(clean), pointers);
        Manifest.Tiles.Add(record);
        if (connection is not null) Manifest.Edges.Add(connection);
        Save(); return record;
    }

    public Mat Load(TileRecord tile, bool verify = true)
    {
        var path = FramePath(tile.Index, tile.FileName);
        if (verify && !Hash(path).Equals(tile.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("原始截图校验失败。");
        var result = Cv2.ImRead(path, ImreadModes.Unchanged);
        if (result.Width != Manifest.Profile.Crop.Width || result.Height != Manifest.Profile.Crop.Height || result.Type() != MatType.CV_8UC4)
        { result.Dispose(); throw new InvalidDataException("原始截图无法完整读取。"); }
        var pointers = Manifest.Tiles[tile.Index].RoadPointerExclusions ?? (filtered.TryGetValue(tile.Index, out var cached) ? cached.Pointers : null);
        if (pointers is null)
        {
            pointers = RoadPointer.Find(result, Manifest.Profile.Width); RoadPointer.Mask(result, pointers);
            filtered[tile.Index] = (pointers, MapRegions.ValidPixels(result));
        }
        else RoadPointer.Mask(result, pointers);
        return result;
    }

    internal List<PixelRect> ValidRegions(TileRecord tile)
    {
        var saved = Manifest.Tiles[tile.Index];
        if (saved.RoadPointerExclusions is not null && saved.ValidRegions is not null) return saved.ValidRegions;
        if (filtered.TryGetValue(tile.Index, out var cached)) return cached.Valid;
        using var image = Load(saved);
        return filtered.TryGetValue(tile.Index, out cached) ? cached.Valid : MapRegions.ValidPixels(image);
    }

    public void CleanupRaw(CancellationToken token)
    {
        ValidateOwnership();
        if (Manifest.Status != "complete" || !Manifest.SurveyComplete || !Manifest.RepairComplete || Manifest.MissingPixels != 0 || Manifest.MapSha256 is null)
            throw new InvalidOperationException("地图尚未完整通过校验，不能清理原始截图。");
        if (Manifest.CalibrationRequired)
        {
            if (!Manifest.CalibrationComplete || Manifest.WorldCalibration is null || Manifest.MetadataSha256 is null)
                throw new InvalidOperationException("坐标标定尚未通过，保留原始截图。");
            var metadata = Path.Combine(DirectoryPath, "map.json"); RejectLinks(metadata);
            if (!Hash(metadata).Equals(Manifest.MetadataSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("地图坐标文件校验失败，保留原始截图。");
            CoordinateCalibration.Fit(Manifest, Manifest.OriginX, Manifest.OriginY);
            VerifyCalibrationEvidence();
        }
        if (Manifest.FormatVersion >= 3)
        {
            var metadata = Path.Combine(DirectoryPath, "map.json"); RejectLinks(metadata);
            if (Manifest.MetadataSha256 is null || Hash(metadata) != Manifest.MetadataSha256 ||
                Manifest.CoverageBands is null || !Manifest.CoverageBands.SequenceEqual(MapCoverage.Layout(Manifest).Bands))
                throw new InvalidDataException("地图有效范围或坐标文件校验失败，保留原始截图。");
        }
        var final = Path.Combine(DirectoryPath, "map.png"); RejectLinks(final);
        if (!Hash(final).Equals(Manifest.MapSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("最终地图校验失败，保留原始截图。");
        StreamingPng.Verify(final, Manifest.OutputWidth, Manifest.OutputHeight, token, MapCoverage.ImageBands(Manifest));
        // Validate the entire delete set before deleting any file. Never enumerate arbitrary PNGs.
        foreach (var tile in Manifest.Tiles)
        {
            token.ThrowIfCancellationRequested(); var path = FramePath(tile.Index, tile.FileName);
            if (File.Exists(path) && !Hash(path).Equals(tile.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("原始截图已被改动，停止清理。");
        }
        foreach (var name in Manifest.WorkingFiles)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^map-[0-9a-f]{32}\\.tmp\\.png$"))
                throw new InvalidDataException("无效的临时文件名。");
            RejectLinks(Path.Combine(DirectoryPath, name));
        }
        foreach (var (name, hash) in Manifest.DiagnosticFiles)
        {
            if (name is not ("diagnostic.png" or "diagnostic-reference.png" or "diagnostic-before-pan.png" or "diagnostic-after-pan.png"))
                throw new InvalidDataException("无效的诊断图片名。");
            var path = Path.Combine(DirectoryPath, name); RejectLinks(path);
            if (File.Exists(path) && Hash(path) != hash) throw new InvalidDataException("诊断图片已改变，停止清理。");
        }
        foreach (var tile in Manifest.Tiles)
        {
            token.ThrowIfCancellationRequested();
            var path = FramePath(tile.Index, tile.FileName); if (File.Exists(path)) File.Delete(path);
        }
        foreach (var name in Manifest.WorkingFiles)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(DirectoryPath, name); RejectLinks(path);
            if (File.Exists(path)) File.Delete(path);
        }
        foreach (var name in Manifest.DiagnosticFiles.Keys)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(DirectoryPath, name); RejectLinks(path);
            if (File.Exists(path)) File.Delete(path);
        }
        var frames = Path.Combine(DirectoryPath, "frames");
        if (Directory.Exists(frames) && !Directory.EnumerateFileSystemEntries(frames).Any()) Directory.Delete(frames, false);
        Manifest.RawCleaned = true; Save();
    }

    private string FramePath(int index, string name)
    {
        if (index < 0 || name != $"tile-{index:D6}.png") throw new InvalidDataException("无效的截图文件名。");
        var directory = Path.Combine(DirectoryPath, "frames"); var result = Path.GetFullPath(Path.Combine(directory, name));
        if (!result.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("截图路径越界。");
        RejectLinks(result); return result;
    }

    public (string FileName, string Sha256) SaveCalibrationEvidence(int id, Mat image)
    {
        ValidateOwnership();
        var directory = Path.Combine(DirectoryPath, "calibration"); RejectLinks(directory); Directory.CreateDirectory(directory);
        var name = $"point-{id:D2}-{Guid.NewGuid():N}.png";
        var path = Path.Combine(directory, name);
        Cv2.ImEncode(".png", image, out var bytes);
        using (var file = new FileStream(path, FileMode.CreateNew)) { file.Write(bytes); file.Flush(true); }
        return (name, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public void VerifyCalibrationEvidence()
    {
        foreach (var point in Manifest.CalibrationPoints)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(point.EvidenceFile, "^point-[0-9]{2}-[0-9a-f]{32}\\.png$"))
                throw new InvalidDataException("标定证据文件名无效。");
            var path = Path.Combine(DirectoryPath, "calibration", point.EvidenceFile); RejectLinks(path);
            if (!Hash(path).Equals(point.EvidenceSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("标定证据校验失败。");
        }
    }

    private void ValidateOwnership()
    {
        RejectLinks(DirectoryPath);
        var owner = Path.Combine(DirectoryPath, ".map-capture-owner"); RejectLinks(owner);
        if (Manifest.FormatVersion is not (1 or 2 or 3 or 4) || (Manifest.FormatVersion == 2 && !Manifest.CalibrationRequired) ||
            (Manifest.FormatVersion == 4 && Manifest.SurveyPlan is null) ||
            !File.Exists(owner) || File.ReadAllText(owner) != Manifest.SessionId)
            throw new InvalidDataException("目录不是本工具创建的采集任务。");
        Manifest.SurveyPlan?.Validate(Manifest.Profile);
        Manifest.Composite?.Validate(Manifest);
    }

    public static void RejectLinks(string path)
    {
        var current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("采集目录不能经过符号链接或目录联接。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            current = Path.GetDirectoryName(current);
        }
    }

    public static string Hash(string path)
    { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
}
