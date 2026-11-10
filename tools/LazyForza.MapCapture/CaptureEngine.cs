using System.Diagnostics;
using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed partial class CaptureEngine : IDisposable
{
    private readonly IGameDesktop game;
    private readonly CaptureSession session;
    private readonly CaptureProfile profile;
    private readonly Mat guard, travelButton, setupFrame;
    private readonly PlayerMarker playerMarker;
    private readonly Action<string> progress;
    private readonly ICalibrationTelemetry? telemetry;
    private readonly PixelRect originalPlayer;
    private readonly PixelRect arrowSelection;
    private PixelRect activePlayer;
    private Mat? current;
    private Mat? pointerSource;
    private List<PixelRect> roadPointers = [];
    private double x, y;
    private int referenceIndex;
    private bool repair;
    private readonly MapCursor cursor = new();
    private CursorLocation? currentCursor;
    private readonly PanTiming timing;

    public CaptureEngine(IGameDesktop game, CaptureSession session, Mat setupFrame, PixelRect arrow,
        Mat guard, Mat travelButton, Action<string> progress, ICalibrationTelemetry? telemetry = null, Mat? markerTemplate = null)
    {
        this.game = game; this.session = session; profile = session.Manifest.Profile; this.progress = progress;
        timing = new(profile.InitialHoldMs);
        this.telemetry = telemetry;
        arrowSelection = arrow;
        originalPlayer = session.Manifest.InitialPlayerExclusion ?? Vision.PlayerExclusion(arrow, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y);
        if (!session.Manifest.SurveyComplete) originalPlayer.Validate(profile.Crop.Width, profile.Crop.Height);
        activePlayer = session.Manifest.CurrentPlayerExclusion ?? originalPlayer;
        using var selected = markerTemplate is null ? new Mat(setupFrame, arrow.Cv) : markerTemplate.Clone(); playerMarker = new PlayerMarker(selected);
        this.guard = guard.Clone(); this.travelButton = travelButton.Clone(); this.setupFrame = setupFrame.Clone();
    }

    public async Task RunAsync(CancellationToken token)
    {
        try
        {
            profile.Validate();
            if (session.Manifest.SurveyPlan is null) throw new InvalidOperationException("请先登记总览、确认范围并定位高清画面。");
            session.Manifest.InitialPlayerExclusion = originalPlayer;
            session.Manifest.CurrentPlayerExclusion = activePlayer;
            if (game.Size() != (profile.Width, profile.Height)) throw new InvalidDataException("游戏分辨率已改变，请重新读取地图。");
            current = await StableAsync(token, park: true);
            currentCursor = LocateCursor(current);
            using (var before = new Mat(setupFrame, profile.Crop.Cv))
            using (var now = new Mat(current, profile.Crop.Cv))
            {
                var translation = Vision.Register(before, now);
                if (Math.Abs(translation.X) > 3 || Math.Abs(translation.Y) > 3)
                    throw new InvalidDataException("地图已移动，请重新读取地图并标记车辆箭头。");
            }
            using (var first = CleanCurrent()) session.Add(first, 0, 0, false);
            session.Manifest.CurrentPlayerReferenceTileIndex = 0;
            if (session.Manifest.CalibrationRequired)
            {
                progress("检查坐标接收，正在返回驾驶画面");
                await game.HoldAsync(profile.CloseMap, 100, token);
                await game.DelayAsync(600, token);
                using var returned = await CapturePositionAndOpenMapAsync(token, 0, new(
                    arrowSelection.X + arrowSelection.Width / 2d - profile.Crop.X,
                    arrowSelection.Y + arrowSelection.Height / 2d - profile.Crop.Y));
                Relocalize(returned.Image, 0, 0, token);
            }
            await SurveyRequiredAsync(token);
            session.Manifest.SurveyComplete = true; repair = true; session.Save();
            if (session.Manifest.CalibrationRequired)
            {
                progress("选择分散的标定地点");
                session.Manifest.CalibrationTargets = CalibrationPlanner.Plan(session, token); session.Save();
            }
            await RepairPlayerAsync(token);
            session.Manifest.RepairComplete = true; session.Save();
            if (session.Manifest.CalibrationRequired) await CompleteCalibrationAsync(token);
            await CompleteCoverageAsync(token);
            progress("扫描完成，正在整合地图");
            await Task.Run(() => Mosaic.Build(session, progress, token), token);
        }
        catch (Exception error)
        {
            if (session.Manifest.Status != "complete") session.Manifest.Status = error is SurveyPendingException ? "needs-coverage" : error is OperationCanceledException or CaptureStoppedException ? "stopped" : "failed";
            session.Manifest.Error = error.Message; session.Save(); throw;
        }
    }

    public async Task ContinueCalibrationAsync(CancellationToken token)
    {
        try
        {
            var m = session.Manifest;
            if (!m.CalibrationRequired || !m.SurveyComplete || m.InitialPlayerExclusion is null || m.RawCleaned)
                throw new InvalidOperationException("请选择已完成扫描、仍保留原图的标定任务。");
            MapRegistration.EnsureNativeConnections(session, progress, token);
            activePlayer = m.CurrentPlayerExclusion ?? originalPlayer;
            profile.Validate(); using var frame = await StableAsync(token, park: true);
            using var restored = await RestoreCaptureZoomAsync(frame, m.Tiles[^1].Index, null, token);
            Relocalize(restored, 0, 0, token);
            if (m.CalibrationTargets.Count == 0) m.CalibrationTargets = CalibrationPlanner.Plan(session, token);
            if (!m.RepairComplete)
            {
                await RepairPlayerAsync(token); m.RepairComplete = true; session.Save();
            }
            await CompleteCalibrationAsync(token);
            await CompleteCoverageAsync(token);
            await Task.Run(() => Mosaic.Build(session, progress, token), token);
        }
        catch (Exception error)
        {
            if (session.Manifest.Status != "complete") session.Manifest.Status = error is OperationCanceledException or CaptureStoppedException ? "stopped" : "failed";
            session.Manifest.Error = error.Message; session.Save(); throw;
        }
    }

    private async Task CompleteCalibrationAsync(CancellationToken token)
    {
        var m = session.Manifest;
        m.Status = "calibrating"; m.CalibrationComplete = false; m.WorldCalibration = null; session.Save();
        // A completed but rejected fit needs new measurements; old evidence files are retained.
        if (m.CalibrationTargets.All(t => m.CalibrationPoints.Any(p => p.TargetId == t.Id))) m.CalibrationPoints.Clear();
        while (m.CalibrationTargets.Any(t => m.CalibrationPoints.All(p => p.TargetId != t.Id)))
        {
            token.ThrowIfCancellationRequested();
            var target = m.CalibrationTargets.Where(t => m.CalibrationPoints.All(p => p.TargetId != t.Id))
                .MinBy(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y))!;
            progress($"坐标标定 {m.CalibrationPoints.Count + 1}/{m.CalibrationTargets.Count} · {(target.Validation ? "独立检查点" : "标定点")}");
            await TravelAsync(target, token);
        }
        OptimizePositions(token);
        CoordinateCalibration.Fit(m, 0, 0); // Final coefficients use the final canvas origin in Mosaic.Build.
        session.Save();
    }

    private string Direction(bool horizontal, int sign) => horizontal
        ? sign > 0 ? profile.PanRight : profile.PanLeft
        : sign > 0 ? profile.PanDown : profile.PanUp;

    private async Task<MapMotion> MoveAsync(string key, int sign, bool horizontal, CancellationToken token, double wanted = double.PositiveInfinity)
    {
        var fraction = surveying ? SurveySweep.Stride : 1 - profile.Overlap;
        var anchorFraction = surveying ? .8 : .65;
        var limit = (horizontal ? profile.Crop.Width : profile.Crop.Height) * fraction;
        var reference = session.Manifest.Tiles[referenceIndex];
        var size = horizontal ? profile.Crop.Width : profile.Crop.Height;
        var offset = horizontal ? x - reference.X : y - reference.Y;
        var crossSize = horizontal ? profile.Crop.Height : profile.Crop.Width;
        var crossOffset = horizontal ? y - reference.Y : x - reference.X;
        // Keep the next retained view overlapping its saved anchor even when an
        // intermediate navigation frame was intentionally not written to disk.
        var available = size * anchorFraction - offset * sign;
        var crossAvailable = crossSize * anchorFraction - Math.Abs(crossOffset);
        if (available < Math.Min(limit, wanted) * .8 || crossAvailable < crossSize * .35)
        {
            RetainCurrent(forceReference: true);
            reference = session.Manifest.Tiles[referenceIndex];
            available = size * anchorFraction - (horizontal ? x - reference.X : y - reference.Y) * sign;
            crossAvailable = crossSize * anchorFraction - Math.Abs(horizontal ? y - reference.Y : x - reference.X);
            limit = Math.Min(limit, available);
        }
        else limit = Math.Min(limit, available);
        var ms = timing.Duration(key, Math.Min(limit, wanted), limit, horizontal ? currentCursor!.X : currentCursor!.Y, sign,
            Math.Min(crossSize * fraction, crossAvailable), broad: surveying);
        using var beforePan = await MapFrameAsync(token);
        var started = Stopwatch.GetTimestamp();
        await game.HoldAsync(key, ms, token);
        var held = Math.Max(ms, (int)Math.Ceiling(Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        using var next = await StableAsync(token);
        return TrackView(next, beforePan, key, ms, horizontal, sign, held);
    }

    private MapMotion TrackView(Mat next, Mat beforePan, string key, int ms, bool horizontal, int sign, int? held = null)
    {
        var nextCursor = LocateCursor(next);
        using var oldTile = CleanCurrent(); using var raw = CursorMasked(next, nextCursor);
        Translation delta;
        try { delta = Vision.Register(oldTile, raw); }
        catch (InvalidDataException error)
        {
            session.RecordDiagnostic("map-registration", new { Key = key, HoldMilliseconds = ms, OriginX = x, OriginY = y, error.Message }, next, current, beforePan);
            throw;
        }
        // Windows input waits may overrun the requested duration. Learning from
        // the requested value alone inflates the speed and shrinks every later step.
        var motion = new MapMotion(delta.X, delta.Y, currentCursor!.Distance(nextCursor), held ?? ms,
            nextCursor.X - currentCursor.X, nextCursor.Y - currentCursor.Y);
        var diagnostic = new { Key = key, HoldMilliseconds = ms, ActualHoldMilliseconds = held ?? ms, OriginX = x, OriginY = y, Delta = delta, CursorBefore = currentCursor, CursorAfter = nextCursor };
        session.RecordMovement(diagnostic);
        // The image, not the requested key, determines the two-dimensional pose.
        // Keep a real overlap in both axes; do not accept a different zoom/rotation.
        var maximum = surveying ? .82 : .7;
        if (Math.Abs(delta.X) > profile.Crop.Width * maximum || Math.Abs(delta.Y) > profile.Crop.Height * maximum)
        {
            session.RecordDiagnostic("insufficient-overlap", diagnostic, next, current, beforePan);
            throw new InvalidDataException("相邻地图的重叠区域不足，已保留采集数据。");
        }
        var reference = session.Manifest.Tiles[referenceIndex];
        var anchorMaximum = surveying ? .8 : .68;
        if (Math.Abs(x + delta.X - reference.X) > profile.Crop.Width * anchorMaximum || Math.Abs(y + delta.Y - reference.Y) > profile.Crop.Height * anchorMaximum)
            RetainCurrent(forceReference: true);
        current!.Dispose(); current = next.Clone();
        currentCursor = nextCursor;
        x += delta.X; y += delta.Y;
        if (ms > 0) timing.Observe(key, motion, horizontal, sign, horizontal ? nextCursor.X : nextCursor.Y);
        else timing.CursorRepositioned();
        RetainCurrent();
        return motion;
    }

    private void ConnectNeighbors(Mat tile, TileRecord record)
    {
        var measured = new List<RegistrationEdge>();
        foreach (var other in session.Manifest.Tiles.Where(t => t.Index != record.Index && t.Index != record.Index - 1 &&
                     Math.Abs(t.X - x) < profile.Crop.Width * .72 && Math.Abs(t.Y - y) < profile.Crop.Height * .72)
                     .OrderBy(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y))
                     .DistinctBy(t => ((int)Math.Round(t.X / 32), (int)Math.Round(t.Y / 32))).Take(2))
        {
            using var image = session.Load(other, false);
            Translation delta;
            try { delta = Vision.Register(image, tile); } catch (InvalidDataException) { continue; }
            if (session.Manifest.Edges.Any(e => e.From == other.Index && e.To == record.Index)) continue;
            measured.Add(new(other.Index, record.Index, delta.X, delta.Y, delta.Inliers));
        }
        if (measured.Count == 0) return;
        var previous = session.Manifest.Tiles[referenceIndex];
        try { MapRegistration.Apply(session.Manifest, session.Manifest.Edges.Concat(measured)); }
        catch (InvalidDataException error)
        {
            session.RecordDiagnostic("map-graph", new { Tile = record.Index, Connections = measured, error.Message }, current);
            throw;
        }
        var corrected = session.Manifest.Tiles[referenceIndex];
        x += corrected.X - previous.X; y += corrected.Y - previous.Y;
        activePlayer = session.Manifest.CurrentPlayerExclusion ?? activePlayer;
        session.RecordMovement(new { Kind = "loop-alignment", Tile = record.Index, Connections = measured,
            CorrectionX = corrected.X - previous.X, CorrectionY = corrected.Y - previous.Y, OriginX = x, OriginY = y });
    }

    private CursorLocation LocateCursor(Mat frame)
    {
        try { return cursor.Locate(frame); }
        catch (InvalidDataException error)
        { session.RecordDiagnostic("map-cursor", new { error.Message, cursor.LastScore, cursor.LastAlternativeScore }, frame, current); throw; }
    }

    private Mat CursorMasked(Mat frame, CursorLocation location) => Vision.CropAndMask(frame, profile.Crop,
        [location.Exclusion(profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y)], 0, 0);

    private IReadOnlyList<PixelRect> CurrentRoadPointers()
    {
        if (!ReferenceEquals(pointerSource, current))
        { roadPointers = RoadPointer.Find(current!, profile.Width); pointerSource = current; }
        return roadPointers;
    }

    private Mat CleanCurrent()
    {
        var masks = new List<PixelRect> { activePlayer,
            currentCursor!.Exclusion(profile.Width).Offset((int)Math.Round(x) - profile.Crop.X, (int)Math.Round(y) - profile.Crop.Y) };
        masks.AddRange(CurrentRoadPointers().Select(r => r.Offset((int)Math.Round(x) - profile.Crop.X, (int)Math.Round(y) - profile.Crop.Y)));
        return Vision.CropAndMask(current!, profile.Crop, masks, x, y);
    }

    private void RequireMap(Mat frame)
    {
        if (frame.Size() != new Size(profile.Width, profile.Height) || !Vision.MatchesAt(frame, profile.MapGuard, guard))
        {
            session.RecordDiagnostic("map-state", new { Width = frame.Width, Height = frame.Height, OriginX = x, OriginY = y }, frame, current);
            throw new CaptureStoppedException("当前画面不是已校准的地图，已停止输入。");
        }
    }

    private async Task<Mat> MapFrameAsync(CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            var frame = game.Capture(token);
            if (frame.Size() == new Size(profile.Width, profile.Height) && Vision.MatchesAt(frame, profile.MapGuard, guard)) return frame;
            if (attempt >= 3)
            { try { RequireMap(frame); } finally { frame.Dispose(); } }
            frame.Dispose(); await game.DelayAsync(160, token);
        }
    }

    private async Task<Mat> StableAsync(CancellationToken token, bool park = false)
    {
        // Sweeps remain in keyboard navigation. Mouse placement is explicit for
        // map entry, travel selection, and photographing a cursor-occluded region.
        if (park) { await game.ParkCursorAsync(token); await game.DelayAsync(800, token); }
        else await game.DelayAsync(180, token);
        Mat? previous = null; using var stability = new MapFrameStability();
        try
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                game.Check(token); var frame = await MapFrameAsync(token);
                using var crop = Vision.CropAndMask(frame, profile.Crop, [activePlayer], x, y);
                var quiet = stability.Add(crop);
                if (quiet && previous is not null)
                {
                    using var old = Vision.CropAndMask(previous, profile.Crop, [activePlayer], x, y);
                    // Confirm the quiet window also stopped at a pixel-aligned pose.
                    try
                    {
                        var delta = Vision.RegisterNear(old, crop, 0, 0);
                        if (Math.Abs(delta.X) >= .5 || Math.Abs(delta.Y) >= .5) quiet = false;
                    }
                    catch (InvalidDataException) { quiet = false; }
                    if (!quiet) stability.Reset();
                }
                previous?.Dispose(); previous = frame;
                if (quiet) { var result = previous; previous = null; return result; }
                await game.DelayAsync(80, token);
            }
            throw new InvalidDataException("地图画面一直在变化，未保存这一帧。");
        }
        finally { previous?.Dispose(); }
    }

    private async Task GoToAsync(double targetX, double targetY, CancellationToken token, PixelRect? required = null)
    {
        session.Manifest.PendingViewTarget = null;
        try { await NavigateDirectAsync(targetX, targetY, token, required); return; }
        catch (NavigationUnavailableException) { }
        var approaches = session.Manifest.Tiles
            .OrderBy(t => Math.Abs(t.X - targetX) + Math.Abs(t.Y - targetY))
            .DistinctBy(t => ((int)(t.X / (profile.Crop.Width * .3)), (int)(t.Y / (profile.Crop.Height * .3))))
            .Take(2).ToArray();
        foreach (var approach in approaches)
        {
            try
            {
                await ReturnAlongKnownViewsAsync(approach.Index, token);
                await NavigateDirectAsync(targetX, targetY, token, required); return;
            }
            catch (NavigationUnavailableException) { }
        }
        session.Manifest.PendingViewTarget = required ?? new((int)Math.Round(targetX + profile.Crop.Width / 2d), (int)Math.Round(targetY + profile.Crop.Height / 2d), 1, 1);
        session.Save(); throw new SurveyPendingException();
    }
    private bool ContainsWorld(PixelRect area) => area.X >= Math.Round(x) && area.Y >= Math.Round(y) &&
        area.Right <= Math.Round(x) + profile.Crop.Width && area.Bottom <= Math.Round(y) + profile.Crop.Height;

    private void OptimizePositions(CancellationToken token)
    {
        var oldReference = session.Manifest.Tiles[referenceIndex];
        Mosaic.ReconnectIsolatedFrames(session, token);
        MapRegistration.Apply(session.Manifest, session.Manifest.Edges);
        var reference = session.Manifest.Tiles[referenceIndex];
        x += reference.X - oldReference.X; y += reference.Y - oldReference.Y;
        activePlayer = session.Manifest.CurrentPlayerExclusion ?? activePlayer;
    }

    internal Task ClearCursorFromAsync(PixelRect area, CancellationToken token) => ClearCursorFromAsync([area], token, true);

    private async Task ClearCursorFromAsync(IReadOnlyList<PixelRect> areas, CancellationToken token, bool allowNavigation)
    {
        var tried = new List<Point>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (areas.Any(area => !ContainsWorld(area)))
            {
                if (!allowNavigation) throw new NavigationUnavailableException();
                var area = MapRegions.Bounds(areas);
                await GoToAsync(area.X - profile.Crop.Width / 2d, area.Y - profile.Crop.Height / 2d, token, area);
            }
            var offsetX = profile.Crop.X - (int)Math.Round(x); var offsetY = profile.Crop.Y - (int)Math.Round(y);
            var onScreen = areas.Select(area => area.Offset(offsetX, offsetY)).ToArray();
            if (!onScreen.Any(SelectionObscures)) return;
            var point = PointerPositionAwayFrom(onScreen, activePlayer.Offset(offsetX, offsetY), tried);
            tried.Add(point);
            using var before = await MapFrameAsync(token);
            // Keyboard navigation moves the game reticle without moving the OS
            // pointer. Sending that same absolute mouse position has no effect.
            // Cross a rendered frame at a distinct point before the final placement.
            var nudge = Math.Max(16, profile.Height / 100);
            game.MoveCursor(point.X, point.Y - nudge, token);
            await game.DelayAsync(120, token);
            game.MoveCursor(point.X, point.Y, token);
            await game.DelayAsync(250, token);
            using var next = await StableAsync(token);
            // Mouse movement may affect the view too. Register and retain its real
            // pose; never pretend the camera stayed still or infer speed from a warp.
            TrackView(next, before, "cursor-placement", 0, false, 0);
            RetainCurrent(finish: true);
        }
        var targets = areas.Select(area => area.Offset(profile.Crop.X - (int)Math.Round(x), profile.Crop.Y - (int)Math.Round(y))).ToArray();
        if (areas.Any(area => !ContainsWorld(area)) || targets.Any(SelectionObscures))
        {
            if (!allowNavigation) throw new NavigationUnavailableException();
            session.RecordDiagnostic("cursor-placement", new { Targets = areas, Requested = tried, Cursor = currentCursor, OriginX = x, OriginY = y }, current);
            throw new InvalidDataException("光圈仍遮挡补拍区域，已保留采集数据。");
        }
    }

    private bool SelectionObscures(PixelRect screenArea)
    {
        if (currentCursor!.Exclusion(profile.Width).Intersects(screenArea)) return true;
        return CurrentRoadPointers().Any(r => r.Intersects(screenArea));
    }

    private Point PointerPositionAwayFrom(IReadOnlyList<PixelRect> avoid, PixelRect player, IReadOnlyList<Point> tried)
    {
        // Place on a visible road when possible, so its snapped selection point
        // moves with the reticle instead of staying at the previous nearest road.
        using var clean = CleanCurrent();
        var margin = (int)Math.Ceiling(currentCursor!.Radius + profile.Width / 64d);
        Point? best = null; var distance = double.PositiveInfinity;
        for (var y = margin; y < clean.Height - margin; y += 8)
        for (var x = margin; x < clean.Width - margin; x += 8)
        {
            var pixel = clean.At<Vec4b>(y, x);
            if (pixel.Item3 == 0 || pixel.Item0 < 230 || pixel.Item1 < 230 || pixel.Item2 < 230) continue;
            var point = new Point(x + profile.Crop.X, y + profile.Crop.Y);
            var exclusion = new PixelRect(point.X - margin, point.Y - margin, margin * 2 + 1, margin * 2 + 1);
            if (avoid.Any(exclusion.Intersects) || exclusion.Intersects(player) ||
                tried.Any(p => Math.Abs(p.X - point.X) + Math.Abs(p.Y - point.Y) < margin * 2)) continue;
            var score = Math.Pow(point.X - profile.Width / 2d, 2) + Math.Pow(point.Y - profile.Height / 2d, 2);
            if (score < distance) { distance = score; best = point; }
        }
        return best ?? MapCursor.PositionAwayFrom(profile, avoid, player, currentCursor.Radius, tried);
    }

    private async Task CompleteCoverageAsync(CancellationToken token)
    {
        long previousMissing = long.MaxValue; var stalled = 0;
        for (var pass = 0; pass < 32; pass++)
        {
            OptimizePositions(token);
            session.Save();
            progress("检查地图覆盖范围");
            var coverage = MapCoverage.Inspect(session, token);
            session.Manifest.MissingPixels = coverage.MissingPixels; session.Save();
            if (coverage.MissingPixels == 0) { session.Manifest.PendingViewTarget = null; session.Save(); return; }
            stalled = coverage.MissingPixels >= previousMissing ? stalled + 1 : 0;
            if (stalled >= 3) throw new InvalidDataException($"仍有 {coverage.MissingPixels:N0} 个像素无法补拍，已保留采集数据。");
            previousMissing = coverage.MissingPixels;
            foreach (var gap in coverage.Gaps.Take(8))
            {
                if (session.Manifest.SurveyPlan is { } plan && !plan.Missing(session, false).Any(r => r.Intersects(gap))) continue;
                var cx = gap.X + gap.Width / 2; var cy = gap.Y + gap.Height / 2;
                var target = new PixelRect(cx, cy, 1, 1);
                var survey = session.Manifest.Tiles.Where(t => !t.Repair).ToArray();
                var tx = Math.Clamp(cx - profile.Crop.Width / 2d, survey.Min(t => t.X), survey.Max(t => t.X));
                var ty = Math.Clamp(cy - profile.Crop.Height / 2d, survey.Min(t => t.Y), survey.Max(t => t.Y));
                progress($"补拍未覆盖区域 · 剩余 {coverage.MissingPixels:N0} 像素");
                await GoToAsync(tx, ty, token, target);
                await ClearCursorFromAsync(target, token);
                RetainCurrent(finish: true);
            }
        }
        throw new InvalidDataException("地图补拍未完成，已保留采集数据。");
    }

    private async Task RepairPlayerAsync(CancellationToken token)
    {
        progress("定位快速移动地点");
        CalibrationTarget destination;
        if (session.Manifest.CalibrationRequired)
            destination = session.Manifest.CalibrationTargets.OrderByDescending(t => Math.Abs(t.X - originalPlayer.X) + Math.Abs(t.Y - originalPlayer.Y)).First();
        else
        {
            var tile = session.Manifest.Tiles.OrderByDescending(t =>
                Math.Abs(t.X + profile.Crop.Width / 2d - originalPlayer.X - originalPlayer.Width / 2d) +
                Math.Abs(t.Y + profile.Crop.Height / 2d - originalPlayer.Y - originalPlayer.Height / 2d)).First();
            await GoToAsync(tile.X, tile.Y, token);
            var road = FindRoadPoint(); destination = new(-1, tile.Index, x + road.X - profile.Crop.X, y + road.Y - profile.Crop.Y, false);
        }
        await TravelAsync(destination, token);
        if (activePlayer.Intersects(originalPlayer)) throw new CaptureStoppedException("车辆仍在原遮挡区域附近，未进行补拍。");
        progress("返回原车辆位置补拍"); await GoToAsync(0, 0, token, originalPlayer);
        var viewport = new PixelRect((int)Math.Round(x), (int)Math.Round(y), profile.Crop.Width, profile.Crop.Height);
        if (!viewport.Contains(originalPlayer.X, originalPlayer.Y) || !viewport.Contains(originalPlayer.Right - 1, originalPlayer.Bottom - 1))
            throw new InvalidDataException("补拍未覆盖整个车辆遮挡范围。");
        RetainCurrent(finish: true);
    }

    private async Task TravelAsync(CalibrationTarget target, CancellationToken token)
    {
        var destination = session.Manifest.Tiles[target.TileIndex];
        var margin = Math.Max(20, profile.Width / 64);
        await GoToAsync(destination.X, destination.Y, token,
            new((int)Math.Round(target.X) - margin, (int)Math.Round(target.Y) - margin, margin * 2, margin * 2));
        var point = new Point((int)Math.Round(target.X - x) + profile.Crop.X, (int)Math.Round(target.Y - y) + profile.Crop.Y);
        if (!profile.Crop.Contains(point.X, point.Y)) throw new InvalidDataException("快速移动目标未进入当前画面。");
        using (var before = await MapFrameAsync(token)) { }
        game.MoveCursor(point.X, point.Y, token); await game.DelayAsync(250, token);
        await game.HoldAsync(profile.FastTravel, 100, token);
        await TravelConfirmation.ConfirmAsync(game, profile, guard, travelButton,
            (message, frame) => session.RecordDiagnostic("travel-confirmation", new { target.Id, Message = message }, frame, current), token);
        await game.ParkCursorAsync(token);
        await game.DelayAsync(2500, token);
        using var captured = await CapturePositionAndOpenMapAsync(token, target.TileIndex, new(target.X, target.Y));
        var position = captured.Position; var relocated = captured.Image;
        var location = Relocalize(relocated, target.X - profile.Crop.Width / 2d, target.Y - profile.Crop.Height / 2d, token);
        if (position is not null)
        {
            if (Math.Abs(x + location.X - profile.Crop.X - target.X) > profile.Crop.Width * .3 ||
                Math.Abs(y + location.Y - profile.Crop.Y - target.Y) > profile.Crop.Height * .3)
                throw new InvalidDataException("快速移动落点偏离标定目标，未采用该坐标。");
            var evidenceRect = new Rect(Math.Max(0, location.Bounds.X - 30), Math.Max(0, location.Bounds.Y - 30), 1, 1);
            evidenceRect.Width = Math.Min(relocated.Width - evidenceRect.X, location.Bounds.Width + 60);
            evidenceRect.Height = Math.Min(relocated.Height - evidenceRect.Y, location.Bounds.Height + 60);
            using var evidence = new Mat(relocated, evidenceRect);
            var saved = session.SaveCalibrationEvidence(target.Id, evidence);
            session.Manifest.CalibrationPoints.RemoveAll(p => p.TargetId == target.Id);
            session.Manifest.CalibrationPoints.Add(new(target.Id, referenceIndex, location.X - profile.Crop.X, location.Y - profile.Crop.Y,
                target.Validation, position, location.Score, saved.FileName, saved.Sha256));
            session.Save();
        }
    }

    private async Task<DrivingMapFrame> CapturePositionAndOpenMapAsync(CancellationToken token, int preferredTile, Point2d worldFocus)
    {
        if (session.Manifest.CalibrationRequired && telemetry is null)
            throw new InvalidOperationException("坐标标定未连接遥测接收器。");
        using var opened = await DrivingMap.OpenAsync(game, profile, guard, travelButton,
            session.Manifest.CalibrationRequired ? telemetry : null, session.RecordMovement,
            (message, frame) => session.RecordDiagnostic("map-open", new { PreferredTile = preferredTile, Message = message }, frame, current), token);
        using var stable = await StableAsync(token, park: true);
        var restored = await RestoreCaptureZoomAsync(stable, preferredTile, worldFocus, token);
        return new(restored, opened.Position);
    }

    private PlayerLocation Relocalize(Mat relocated, double expectedX, double expectedY, CancellationToken token)
    {
        currentCursor = LocateCursor(relocated);
        timing.CursorRepositioned();
        PlayerLocation location;
        try { location = playerMarker.Locate(relocated, profile.Crop, token); }
        catch (InvalidDataException error)
        {
            session.RecordDiagnostic("player-location", new { error.Message, Selection = arrowSelection }, relocated, setupFrame);
            throw;
        }
        if (!profile.Crop.Contains((int)location.X, (int)location.Y)) throw new InvalidDataException("车辆箭头位于采集区域之外。");
        var localMask = Vision.PlayerExclusion(location.Bounds, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y);
        using var clean = Vision.CropAndMask(relocated, profile.Crop,
            [localMask, currentCursor.Exclusion(profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y)], 0, 0);
        foreach (var tile in session.Manifest.Tiles.OrderBy(t => Math.Abs(t.X - expectedX) + Math.Abs(t.Y - expectedY)).ToArray())
        {
            token.ThrowIfCancellationRequested(); using var reference = session.Load(tile, false);
            Translation delta;
            try { delta = Vision.Register(reference, clean); } catch (InvalidDataException) { continue; }
            x = tile.X + delta.X; y = tile.Y + delta.Y;
            activePlayer = localMask.Offset((int)Math.Round(x), (int)Math.Round(y));
            session.Manifest.CurrentPlayerExclusion = activePlayer;
            current?.Dispose(); current = relocated.Clone(); repair = session.Manifest.SurveyComplete;
            using var captured = CleanCurrent(); var record = session.Add(captured, x, y, repair,
                new(tile.Index, session.Manifest.Tiles.Count, delta.X, delta.Y, delta.Inliers));
            referenceIndex = record.Index;
            session.Manifest.CurrentPlayerReferenceTileIndex = record.Index;
            ConnectNeighbors(captured, record); session.Save(); return location;
        }
        throw new CaptureStoppedException("重新打开的地图无法对齐；请检查缩放级别，原始截图已保留。");
    }

    private Point FindRoadPoint()
    {
        var crop = profile.Crop; var candidates = new List<(Point Point, double Distance)>();
        using var clean = CleanCurrent();
        var initialX = arrowSelection.X + arrowSelection.Width / 2d - crop.X;
        var initialY = arrowSelection.Y + arrowSelection.Height / 2d - crop.Y;
        for (var sy = crop.Y + 150; sy < crop.Bottom - 150; sy += 4)
        for (var sx = crop.X + 150; sx < crop.Right - 150; sx += 4)
        {
            var pixel = clean.At<Vec4b>(sy - crop.Y, sx - crop.X);
            if (pixel.Item3 == 0 || pixel.Item0 < 230 || pixel.Item1 < 230 || pixel.Item2 < 230) continue;
            var wx = x + sx - crop.X; var wy = y + sy - crop.Y;
            if (originalPlayer.Offset((int)Math.Round(wx - initialX), (int)Math.Round(wy - initialY)).Intersects(originalPlayer)) continue;
            candidates.Add((new(sx, sy), Math.Pow(sx - profile.Width / 2d, 2) + Math.Pow(sy - profile.Height / 2d, 2)));
        }
        if (candidates.Count == 0) throw new CaptureStoppedException("当前区域未找到远离原位置的道路，请调整快速移动地点。");
        return candidates.MinBy(c => c.Distance).Point;
    }

    public void Dispose() { current?.Dispose(); guard.Dispose(); travelButton.Dispose(); playerMarker.Dispose(); cursor.Dispose(); setupFrame.Dispose(); }
}
