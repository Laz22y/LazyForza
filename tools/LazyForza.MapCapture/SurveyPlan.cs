namespace LazyForza.MapCapture;

public sealed record GuideLocation(double Scale, double X, double Y)
{
    public PixelRect ToCapture(PixelRect r)
    {
        var x = checked((int)Math.Floor((r.X - X) / Scale)); var y = checked((int)Math.Floor((r.Y - Y) / Scale));
        return new(x, y, checked((int)Math.Ceiling((r.Right - X) / Scale) - x), checked((int)Math.Ceiling((r.Bottom - Y) / Scale) - y));
    }
    public PixelRect ToGuide(PixelRect r)
    {
        var left = (int)Math.Floor(X + r.X * Scale); var top = (int)Math.Floor(Y + r.Y * Scale);
        return new(left, top, Math.Max(1, (int)Math.Ceiling(X + r.Right * Scale) - left),
            Math.Max(1, (int)Math.Ceiling(Y + r.Bottom * Scale) - top));
    }
    public void Validate()
    {
        if (!double.IsFinite(Scale) || Scale < .01 || Scale > 8 || !double.IsFinite(X) || !double.IsFinite(Y))
            throw new InvalidDataException("总览与当前地图的位置关系无效，请重新定位。");
    }
}

public sealed class SurveyTarget
{
    public PixelRect Region { get; init; } = new(0, 0, 1, 1);
    public int Attempts { get; set; }
    public List<int> ApproachTiles { get; set; } = [];
    public List<PixelRect> ApproachViews { get; set; } = [];
}

public sealed class SurveyPlan
{
    private CaptureSession? cachedSession;
    private readonly List<(double X, double Y)> cachedPositions = [];
    private List<PixelRect> cachedMissing = [];
    private PixelRect? cachedPlayer;
    private List<PixelRect>? cachedRequired;
    public GuideLocation Location { get; init; } = new(1, 0, 0);
    public List<PixelRect> RequiredRegions { get; set; } = [];
    public List<PixelRect> UserExcludedRegions { get; set; } = [];
    public bool RectangularOutput { get; init; }
    public List<SurveyTarget> Targets { get; init; } = [];
    public string? OverviewSha256 { get; set; }
    public int MovesWithoutCoverage { get; set; }
    public int UnproductiveAttempts { get; set; }
    public long ProgressArea { get; set; }
    public SurveySweep? Sweep { get; set; }
    public const int MaximumAttempts = 3;
    public const int MaximumMovesWithoutCoverage = 24;

    public static SurveyPlan Create(IEnumerable<PixelRect> guideRegions, GuideLocation location, CaptureProfile profile, bool rectangularOutput = false)
    {
        location.Validate();
        var regions = MapRegions.Union(guideRegions.Select(location.ToCapture));
        var bounds = MapRegions.Bounds(regions);
        if (rectangularOutput) regions = [bounds];
        if ((long)bounds.Width * bounds.Height > profile.MaximumPixels) throw new InvalidDataException("采集范围过大，请缩小范围或降低游戏地图倍率。");
        var width = Math.Max(64, profile.Crop.Width / 3); var height = Math.Max(64, profile.Crop.Height / 3);
        var targets = new List<SurveyTarget>();
        for (var y = bounds.Y; y < bounds.Bottom; y += height)
        for (var x = bounds.X; x < bounds.Right; x += width)
        {
            var cell = new PixelRect(x, y, Math.Min(width, bounds.Right - x), Math.Min(height, bounds.Bottom - y));
            if (regions.Any(r => r.Intersects(cell))) targets.Add(new() { Region = cell });
            if (targets.Count > 10000) throw new InvalidDataException("采集范围过大，请降低游戏地图倍率。");
        }
        return new() { Location = location, RequiredRegions = regions, Targets = targets, RectangularOutput = rectangularOutput };
    }

    public void Validate(CaptureProfile profile)
    {
        Location.Validate();
        Sweep?.Validate();
        var bounds = MapRegions.Bounds(RequiredRegions);
        if (RectangularOutput && (RequiredRegions.Count != 1 || UserExcludedRegions.Count != 0))
            throw new InvalidDataException("矩形地图范围不能排除内部区域。");
        if (RequiredRegions.Count > 100000 || Targets.Count is < 1 or > 10000 ||
            (long)bounds.Width * bounds.Height > profile.MaximumPixels ||
            RequiredRegions.Any(r => r.Width < 1 || r.Height < 1) ||
            MovesWithoutCoverage < 0 || UnproductiveAttempts < 0 || ProgressArea < 0 ||
            Targets.Any(t => t.Attempts < 0 || t.Attempts > MaximumAttempts || t.Region.Width < 1 || t.Region.Height < 1))
            throw new InvalidDataException("采集范围记录无效。");
    }

    public List<PixelRect> Missing(CaptureSession session, bool deferPlayer)
    {
        var player = deferPlayer && !session.Manifest.RepairComplete ? session.Manifest.InitialPlayerExclusion : null;
        var required = session.Manifest.Composite?.DetailRegions ?? RequiredRegions;
        if (!ReferenceEquals(cachedSession, session) || !ReferenceEquals(cachedRequired, required) || cachedPlayer != player || cachedPositions.Count > session.Manifest.Tiles.Count ||
            cachedPositions.Where((p, i) => p.X != session.Manifest.Tiles[i].X || p.Y != session.Manifest.Tiles[i].Y).Any())
        {
            cachedSession = session; cachedRequired = required; cachedPlayer = player; cachedPositions.Clear();
            cachedMissing = player is null ? required.ToList() : MapRegions.Subtract(required, [player]);
        }
        foreach (var tile in session.Manifest.Tiles.Skip(cachedPositions.Count).ToArray())
        {
            var valid = session.ValidRegions(tile);
            cachedMissing = MapRegions.Subtract(cachedMissing, valid.Select(r => r.Offset((int)Math.Round(tile.X), (int)Math.Round(tile.Y))));
            cachedPositions.Add((tile.X, tile.Y));
        }
        return cachedMissing.ToList();
    }

    public bool ExcludeUncaptured(CaptureSession session, PixelRect guideSelection)
    {
        if (RectangularOutput) throw new InvalidOperationException("矩形地图内的缺口需要补齐，不能排除。");
        if (session.Manifest.RawCleaned || session.Manifest.Status == "complete") throw new InvalidOperationException("已完成任务的范围不能改变。");
        var selection = Location.ToCapture(guideSelection);
        var removed = Missing(session, true).Select(r => MapCoverage.Intersection(r, selection, out var overlap) ? overlap : null)
            .Where(r => r is not null).Cast<PixelRect>().ToArray();
        if (removed.Length == 0) return false;
        var remaining = MapRegions.Subtract(RequiredRegions, removed);
        if (remaining.Count == 0) throw new InvalidOperationException("请至少保留一部分采集范围。");
        RequiredRegions = remaining; UserExcludedRegions = MapRegions.Union(UserExcludedRegions.Concat(removed));
        UnproductiveAttempts = MovesWithoutCoverage = 0;
        session.Manifest.Error = null; session.Save(); return true;
    }

    public void RestoreExclusions(CaptureSession session)
    {
        if (session.Manifest.RawCleaned || session.Manifest.Status == "complete") throw new InvalidOperationException("已完成任务的范围不能改变。");
        RequiredRegions = MapRegions.Union(RequiredRegions.Concat(UserExcludedRegions)); UserExcludedRegions.Clear();
        session.Manifest.SurveyComplete = false; UnproductiveAttempts = MovesWithoutCoverage = 0; session.Save();
    }

    internal bool HasBroadTargets(IReadOnlyList<PixelRect> missing) => Targets.Any(t => t.Attempts < MaximumAttempts &&
        missing.Sum(g => MapCoverage.Intersection(t.Region, g, out var part) ? (long)part.Width * part.Height : 0) >=
            (long)t.Region.Width * t.Region.Height * .5);

    private bool NearFailedApproach(SurveyTarget candidate) => Targets.Any(failed => failed.ApproachViews.Any(view =>
        Math.Abs(candidate.Region.X - failed.Region.X) < view.Width &&
        Math.Abs(candidate.Region.Y - failed.Region.Y) < view.Height));

    public SurveyTarget? Next(IReadOnlyList<PixelRect> missing, double x, double y)
    {
        var available = Targets.Where(t => t.Attempts < MaximumAttempts)
            .Select(t => (Target: t, Area: missing.Sum(g => MapCoverage.Intersection(t.Region, g, out var part) ? (long)part.Width * part.Height : 0)))
            .Where(t => t.Area > 0).ToArray();
        if (available.Length == 0) return null;
        // Collect substantial gaps before spending time on thin boundary remnants.
        var largest = available.Max(t => t.Area);
        var broad = available.Where(t => t.Area >= Math.Min((long)t.Target.Region.Width * t.Target.Region.Height * .5, largest * .4)).ToArray();
        var candidates = broad.Length > 0 ? broad : available;
        return candidates.OrderBy(t => NearFailedApproach(t.Target) ? 1 : 0).ThenBy(t => t.Target.Attempts)
            .ThenBy(t => (Math.Abs(t.Target.Region.X + t.Target.Region.Width / 2d - x) + Math.Abs(t.Target.Region.Y + t.Target.Region.Height / 2d - y)) / Math.Sqrt(t.Area))
            .First().Target;
    }

    public static PixelRect Aim(SurveyTarget target, IEnumerable<PixelRect> missing)
    {
        var gap = missing.Select(r => MapCoverage.Intersection(r, target.Region, out var overlap) ? overlap : null)
            .Where(r => r is not null).MaxBy(r => (long)r!.Width * r.Height)!;
        return gap;
    }

    public PixelRect ViewFor(SurveyTarget target, PixelRect aim, CaptureProfile profile, double currentX, double currentY)
    {
        var width = profile.Crop.Width; var height = profile.Crop.Height;
        var centerX = (aim.X + aim.Right - width) / 2; var centerY = (aim.Y + aim.Bottom - height) / 2;
        var broad = (long)aim.Width * aim.Height >= (long)target.Region.Width * target.Region.Height * .35;
        var strideX = Math.Clamp((int)Math.Round(currentX + Math.Sign(centerX - currentX) * width * (1 - profile.Overlap)), aim.Right - width, aim.X);
        var strideY = Math.Clamp((int)Math.Round(currentY + Math.Sign(centerY - currentY) * height * (1 - profile.Overlap)), aim.Bottom - height, aim.Y);
        // Preserve the already-visible axis. Advance the other by one useful
        // overlapping viewport instead of repeatedly centering each small cell.
        if (aim.X >= currentX && aim.Right <= currentX + width) strideX = (int)Math.Round(currentX);
        if (aim.Y >= currentY && aim.Bottom <= currentY + height) strideY = (int)Math.Round(currentY);
        // Scope corners are not camera corners. Prefer a viewport which fits the
        // confirmed outline, allowing the target anywhere within that viewport.
        int[] Positions(bool horizontal)
        {
            var p = horizontal ? aim.X : aim.Y; var last = horizontal ? aim.Right : aim.Bottom; var length = horizontal ? width : height;
            var center = horizontal ? centerX : centerY;
            return RequiredRegions.SelectMany(r => horizontal ? new[] { r.X, r.Right - length } : new[] { r.Y, r.Bottom - length })
                .Append(center).Append(p).Append(last - length).Append(horizontal ? strideX : strideY)
                .Select(v => Math.Clamp(v, last - length, p)).Distinct()
                .OrderBy(v => Math.Abs(v - center)).Take(96).ToArray();
        }
        var best = new PixelRect(centerX, centerY, width, height); var bestScore = double.PositiveInfinity;
        foreach (var y in Positions(false))
        foreach (var x in Positions(true))
        {
            if (target.ApproachViews.Any(r => Math.Abs(r.X - x) < width * .1 && Math.Abs(r.Y - y) < height * .1)) continue;
            var view = new PixelRect(x, y, width, height);
            var covered = RequiredRegions.Sum(r => MapCoverage.Intersection(r, view, out var overlap) ? (long)overlap.Width * overlap.Height : 0);
            var outside = 1 - covered / ((double)width * height);
            var centering = Math.Abs(x - (broad ? strideX : centerX)) / (double)width + Math.Abs(y - (broad ? strideY : centerY)) / (double)height;
            var distance = Math.Abs(x - currentX) / width + Math.Abs(y - currentY) / height;
            var score = outside * 100 + centering + distance * .05;
            if (score < bestScore) { best = view; bestScore = score; }
        }
        return best;
    }
}

public sealed class SurveyPendingException() : Exception("仍有区域需要补拍。请查看总览中的红色缺口。");
internal sealed class NavigationUnavailableException() : Exception("当前路线无法到达目标区域。");
