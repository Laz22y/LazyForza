using System.Text.Json;
using System.Text.Json.Serialization;
using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed record PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => checked(X + Width);
    public int Bottom => checked(Y + Height);
    [JsonIgnore] public Rect Cv => new(X, Y, Width, Height);
    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;
    public bool Intersects(PixelRect b) => X < b.Right && Right > b.X && Y < b.Bottom && Bottom > b.Y;
    public PixelRect Offset(int x, int y) => this with { X = X + x, Y = Y + y };
    public void Validate(int width, int height)
    {
        if (X < 0 || Y < 0 || Width < 1 || Height < 1 || Right > width || Bottom > height)
            throw new InvalidDataException("选择区域超出画面。");
    }
}

public sealed record CaptureProfile
{
    public int FormatVersion { get; init; } = 1;
    public string MapId { get; init; } = "fh6-japan";
    public string MapName { get; init; } = "日本";
    public string Season { get; init; } = "春季";
    public int Width { get; init; } = 3840;
    public int Height { get; init; } = 2160;
    public PixelRect Crop { get; init; } = new(76, 240, 3688, 1640);
    public PixelRect MapGuard { get; init; } = new(120, 1965, 2300, 95);
    public string PanLeft { get; init; } = "A";
    public string PanRight { get; init; } = "D";
    public string PanUp { get; init; } = "W";
    public string PanDown { get; init; } = "S";
    public string OpenMap { get; init; } = "M";
    public string FastTravel { get; init; } = "X";
    public string CloseMap { get; init; } = "Escape";
    public string HandBrake { get; init; } = "Space";
    public bool CalibrateCoordinates { get; init; } = true;
    public int TelemetryPort { get; init; } = 5301;
    public int TelemetryTimeoutSeconds { get; init; } = 45;
    public double MaximumCalibrationErrorPixels { get; init; } = 8;
    public double Overlap { get; init; } = 0.4;
    public int InitialHoldMs { get; init; } = 220;
    public int MaximumFrames { get; init; } = 2500;
    public long MaximumPixels { get; init; } = 800_000_000;

    public CaptureProfile WithSafeCaptureArea(PixelRect? arrow = null)
    {
        // Edge indicators are screen UI, not world markers. Keep their entire screen
        // band outside the tiles, including when their shape differs from the player.
        var inset = (int)Math.Ceiling(Math.Max(Width * 96d / 1920,
            arrow is null ? 0 : Math.Max(arrow.Width, arrow.Height) * 1.5));
        var left = Math.Max(Crop.X, inset); var top = Math.Max(Crop.Y, inset);
        var right = Math.Min(Crop.Right, Width - inset); var bottom = Math.Min(Crop.Bottom, Height - inset);
        var result = this with { Crop = new(left, top, right - left, bottom - top) };
        result.Validate(); return result;
    }

    public void Validate()
    {
        if (FormatVersion != 1 || string.IsNullOrWhiteSpace(MapId) || MapId.Length > 80 ||
            MapId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new InvalidDataException("地图 ID 只能包含英文字母、数字、短横线和下划线。");
        if (Width < 1280 || Height < 720 || Width > 16384 || Height > 16384)
            throw new InvalidDataException("不支持的画面尺寸。");
        Crop.Validate(Width, Height); MapGuard.Validate(Width, Height);
        if (Crop.Width < 640 || Crop.Height < 360 || Crop.Intersects(MapGuard))
            throw new InvalidDataException("地图区域过小或与操作提示区域重叠。");
        if (Crop.Contains(Width - 20, Height - 20)) throw new InvalidDataException("地图区域包含鼠标停放位置。");
        if (Overlap < .3 || Overlap > .7 || InitialHoldMs < 60 || InitialHoldMs > 600 ||
            MaximumFrames < 4 || MaximumFrames > 10000 || MaximumPixels < 1 || MaximumPixels > 2_000_000_000)
            throw new InvalidDataException("采集参数超出支持范围。");
        foreach (var key in new[] { PanLeft, PanRight, PanUp, PanDown, OpenMap, FastTravel })
            if (key.Length != 1 || key[0] < 'A' || key[0] > 'Z') throw new InvalidDataException("按键应为 A–Z。");
        if (new[] { PanLeft, PanRight, PanUp, PanDown, OpenMap, FastTravel }.Distinct().Count() != 6)
            throw new InvalidDataException("操作按键不能重复。");
        if (CloseMap != "Escape" || (HandBrake != "Space" && (HandBrake.Length != 1 || HandBrake[0] < 'A' || HandBrake[0] > 'Z')) || HandBrake == OpenMap)
            throw new InvalidDataException("关闭地图使用 Escape，手刹使用 Space 或独立字母键。");
        if (TelemetryPort is < 1 or > 65535 || TelemetryTimeoutSeconds is < 5 or > 120 ||
            !double.IsFinite(MaximumCalibrationErrorPixels) || MaximumCalibrationErrorPixels is < 1 or > 20)
            throw new InvalidDataException("遥测端口、等待时长或标定误差上限无效。");
    }
}

public sealed class CaptureManifest
{
    public int FormatVersion { get; set; } = 1;
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public CaptureProfile Profile { get; set; } = new();
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public string Status { get; set; } = "capturing";
    public string? Error { get; set; }
    public bool SurveyComplete { get; set; }
    public bool RepairComplete { get; set; }
    public PixelRect? InitialPlayerExclusion { get; set; }
    // Missing fields in v1 image-only sessions stay false; new sessions explicitly opt in.
    public bool CalibrationRequired { get; set; }
    public bool CalibrationComplete { get; set; }
    public List<CalibrationTarget> CalibrationTargets { get; set; } = [];
    public List<CalibrationPoint> CalibrationPoints { get; set; } = [];
    public WorldCalibration? WorldCalibration { get; set; }
    public string? MetadataSha256 { get; set; }
    public List<TileRecord> Tiles { get; set; } = [];
    public List<RegistrationEdge> Edges { get; set; } = [];
    public string? MapSha256 { get; set; }
    public int OutputWidth { get; set; }
    public int OutputHeight { get; set; }
    public int OriginX { get; set; }
    public int OriginY { get; set; }
    public long MissingPixels { get; set; }
    public bool RawCleaned { get; set; }
    public List<PixelRect>? CoverageBands { get; set; }
    public SurveyPlan? SurveyPlan { get; set; }
    public CompositePlan? Composite { get; set; }
    public string? PlayerTemplateSha256 { get; set; }
    public string? GuardTemplateSha256 { get; set; }
    public string? TravelTemplateSha256 { get; set; }
    public PixelRect? CurrentPlayerExclusion { get; set; }
    public int? CurrentPlayerReferenceTileIndex { get; set; }
    public int NativeRegistrationVersion { get; set; }
    public PixelRect? PendingViewTarget { get; set; }
    public Dictionary<string, string> DiagnosticFiles { get; set; } = [];
    public List<string> WorkingFiles { get; set; } = [];
}

public sealed record TileRecord(int Index, string FileName, string Sha256, double X, double Y, bool Repair,
    List<PixelRect>? ValidRegions = null, List<PixelRect>? RoadPointerExclusions = null);
public sealed record RegistrationEdge(int From, int To, double Dx, double Dy, int Inliers);
public sealed record Translation(double X, double Y, int Inliers, double Error);
public sealed record PlayerLocation(PixelRect Bounds, double X, double Y, double Score);
public sealed class CaptureStoppedException(string message) : Exception(message);

public static class CaptureJson
{
    public static JsonSerializerOptions Options { get; } = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}
