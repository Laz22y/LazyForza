using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed partial class CaptureEngine
{
    private bool surveying;
    private long MeaningfulCoverage => Math.Max(64, (long)profile.Crop.Width * profile.Crop.Height / 500);

    private void CheckSurveyProgress(bool moved)
    {
        if (!surveying || session.Manifest.SurveyPlan is not { } plan) return;
        var missing = plan.Missing(session, true);
        var area = MapRegions.Area(missing);
        var gained = plan.ProgressArea - area;
        if (plan.ProgressArea == 0 || gained >= MeaningfulCoverage || area == 0)
        { plan.ProgressArea = area; plan.MovesWithoutCoverage = 0; plan.UnproductiveAttempts = 0; }
        else if (moved) plan.MovesWithoutCoverage++;
        var total = MapRegions.Area(session.Manifest.Composite?.DetailRegions ?? plan.RequiredRegions);
        var count = plan.Sweep is { } sweep ? sweep.Views.Count(t => missing.Any(r => r.Intersects(t.Region))) : plan.Targets.Count(t => missing.Any(r => r.Intersects(t.Region)));
        progress($"高清覆盖 {100d * (total - area) / total:F1}% · 剩余 {count} 个区域");
        session.Save();
        if (plan.Sweep is not null) return;
        if (area != 0 && plan.UnproductiveAttempts >= 4) throw new SurveyPendingException();
        if (moved && area != 0 && plan.MovesWithoutCoverage >= SurveyPlan.MaximumMovesWithoutCoverage) throw new NavigationUnavailableException();
    }

    private async Task SurveyRequiredAsync(CancellationToken token)
    {
        var plan = session.Manifest.SurveyPlan ?? throw new InvalidOperationException("缺少已确认的采集范围。");
        SurveySweep.Ensure(session);
        var sweep = plan.Sweep!;
        surveying = true;
        try
        {
            CheckSurveyProgress(false);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var missing = plan.Missing(session, true);
                if (missing.Count == 0) return;
                var target = sweep.Next(missing);
                if (target is null) throw new SurveyPendingException();
                if (SurveySweep.MissingArea(target.Region, missing) == 0) { sweep.Finish(target, false); session.Save(); continue; }
                var areaBefore = SurveySweep.MissingArea(target.Region, missing);
                var aim = SurveySweep.Aim(target, missing);
                var view = target.View;
                if (sweep.Pass == 1)
                {
                    var centerX = aim.X + aim.Width / 2; var centerY = aim.Y + aim.Height / 2;
                    var point = missing.Select(g => MapCoverage.Intersection(target.Region, g, out var part) ? part : null)
                        .Where(g => g is not null).Select(g => new PixelRect(Math.Clamp(centerX, g!.X, g.Right - 1), Math.Clamp(centerY, g.Y, g.Bottom - 1), 1, 1))
                        .MinBy(p => Math.Pow(p.X - centerX, 2) + Math.Pow(p.Y - centerY, 2))!;
                    aim = point;
                    // Use a real nearby camera pose as the alternate entrance.
                    // The bounding rectangle of a curved strip need not be
                    // photographable in one view even though every pixel is.
                    double Distance(TileRecord t) => Math.Pow(Math.Max(0, Math.Max(t.X - aim.X, aim.Right - t.X - profile.Crop.Width)), 2) +
                        Math.Pow(Math.Max(0, Math.Max(t.Y - aim.Y, aim.Bottom - t.Y - profile.Crop.Height)), 2);
                    var known = session.Manifest.Tiles.OrderBy(t => sweep.BlocksApproach(t.X, t.Y, aim, profile.Crop.Width, profile.Crop.Height) ? 1 : 0)
                        .ThenBy(Distance).ThenBy(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y)).First();
                    view = new((int)Math.Round(known.X), (int)Math.Round(known.Y), profile.Crop.Width, profile.Crop.Height);
                }
                var route = new SweepNavigation(profile.Crop.Width, profile.Crop.Height, view, aim, sweep);
                var limited = false;
                session.Save();
                session.RecordMovement(new { Kind = "sweep-view", target.Row, target.Direction, target.Region, Aim = aim, View = view, sweep.Pass, target.Attempts, OriginX = x, OriginY = y });
                try
                {
                    while (!route.Arrived(x, y))
                    {
                        token.ThrowIfCancellationRequested();
                        if (sweep.ActiveInputs >= 32) throw new NavigationUnavailableException();
                        var step = route.Next(x, y); var beforeX = x; var beforeY = y;
                        sweep.ActiveInputs++; session.Save();
                        var motion = await MoveAsync(Direction(step.Horizontal, step.Sign), step.Sign, step.Horizontal, token, step.Pixels);
                        CheckSurveyProgress(true);
                        if (route.Arrived(x, y) || SurveySweep.MissingArea(target.Region, plan.Missing(session, true)) == 0) break;
                        route.Observe(step, motion, beforeX, beforeY, x, y);
                    }
                    RetainCurrent(finish: true);
                    var remaining = plan.Missing(session, true);
                    if (sweep.Pass == 1)
                    {
                        var viewport = new PixelRect((int)Math.Round(x), (int)Math.Round(y), profile.Crop.Width, profile.Crop.Height);
                        var gaps = remaining.Where(r => r.Intersects(target.Region))
                            .Select(r => MapCoverage.Intersection(r, viewport, out var part) ? part : null)
                            .Where(r => r is not null).Cast<PixelRect>().ToArray();
                        if (gaps.Length > 0)
                        {
                            await ClearCursorFromAsync(gaps, token, allowNavigation: false); RetainCurrent(finish: true);
                        }
                    }
                }
                catch (NavigationUnavailableException)
                {
                    limited = true;
                    RetainCurrent(finish: true);
                    session.RecordMovement(new { Kind = "sweep-limit", target.Row, target.View, route.End, OriginX = x, OriginY = y });
                }
                var areaAfter = SurveySweep.MissingArea(target.Region, plan.Missing(session, true));
                if (sweep.Pass == 1 && target.Attempts < 3 && areaAfter > 0 && areaBefore - areaAfter >= MeaningfulCoverage)
                    sweep.Cursor = sweep.Active!.Value;
                sweep.Finish(target, limited, route.End); session.Save();
                CheckSurveyProgress(false);
            }
        }
        finally { surveying = false; session.Save(); }
    }

    private async Task<int> NavigateDirectAsync(double targetX, double targetY, CancellationToken token, PixelRect? required = null, int budget = 40, bool preferView = false)
    {
        var observation = new NavigationProgress();
        var route = new MapNavigationRoute(profile.Crop.Width, profile.Crop.Height, targetX, targetY, required, timing.PositionTolerance, preferView, timing.SelectionSpeed);
        for (var attempt = 0; attempt < budget; attempt++)
        {
            if (route.Arrived(x, y)) return attempt;
            var step = route.Next(x, y);
            var motion = await MoveAsync(Direction(step.Horizontal, step.Sign), step.Sign, step.Horizontal, token, step.Pixels);
            CheckSurveyProgress(true);
            if (route.Arrived(x, y)) return attempt + 1;
            route.Observe(step, motion, x, y);
            if (route.Arrived(x, y)) return attempt + 1;
            if (!observation.Add(x, y, currentCursor!, motion))
            {
                if (!step.Sideways && route.HasSideStep) observation = new();
                else throw new NavigationUnavailableException();
            }
        }
        throw new NavigationUnavailableException();
    }

    private async Task ReturnAlongKnownViewsAsync(int destination, CancellationToken token)
    {
        var parents = new Dictionary<int, int> { [referenceIndex] = -1 };
        var queue = new Queue<int>(); queue.Enqueue(referenceIndex);
        while (queue.TryDequeue(out var index) && !parents.ContainsKey(destination))
        {
            foreach (var next in session.Manifest.Edges.Where(e => e.From == index || e.To == index).Select(e => e.From == index ? e.To : e.From))
                if (parents.TryAdd(next, index)) queue.Enqueue(next);
        }
        if (!parents.ContainsKey(destination)) throw new NavigationUnavailableException();
        var path = new List<int>();
        for (var i = destination; parents[i] != -1; i = parents[i]) path.Add(i);
        path.Reverse();
        if (path.Count > 48) throw new NavigationUnavailableException();
        var remaining = 48;
        foreach (var i in path)
        {
            var tile = session.Manifest.Tiles[i];
            // A waypoint only needs to enter the middle of the viewport.
            var point = new PixelRect((int)Math.Round(tile.X + profile.Crop.Width / 2d), (int)Math.Round(tile.Y + profile.Crop.Height / 2d), 1, 1);
            remaining -= await NavigateDirectAsync(tile.X, tile.Y, token, point, Math.Min(40, remaining));
        }
    }

    public async Task ContinueSurveyAsync(CancellationToken token)
    {
        var m = session.Manifest;
        if (m.SurveyPlan is null || m.RawCleaned) throw new InvalidOperationException("该任务不支持继续高清采集。");
        if (m.Tiles.Count == 0) throw new InvalidOperationException("该任务尚未留下有效截图，请点击“开始高清采集”重新建立任务。");
        try
        {
            m.Composite?.VerifyBackground(session, token);
            MapRegistration.EnsureNativeConnections(session, progress, token);
            activePlayer = m.CurrentPlayerExclusion ?? originalPlayer;
            using var frame = await StableAsync(token, park: true);
            using var restored = await RestoreCaptureZoomAsync(frame, m.Tiles[^1].Index, null, token);
            RelocalizeSurvey(restored, token);
            m.Error = null; m.Status = "capturing"; session.Save();
            if (!m.SurveyComplete)
            {
                await SurveyRequiredAsync(token); m.SurveyComplete = true; repair = true; session.Save();
            }
            if (m.CalibrationRequired && m.CalibrationTargets.Count == 0)
            { m.CalibrationTargets = CalibrationPlanner.Plan(session, token); session.Save(); }
            if (!m.RepairComplete) { await RepairPlayerAsync(token); m.RepairComplete = true; session.Save(); }
            if (m.CalibrationRequired && !m.CalibrationComplete) await CompleteCalibrationAsync(token);
            await CompleteCoverageAsync(token);
            await Task.Run(() => Mosaic.Build(session, progress, token), token);
        }
        catch (Exception error)
        {
            if (m.Status != "complete") m.Status = error is SurveyPendingException ? "needs-coverage" : error is OperationCanceledException or CaptureStoppedException ? "stopped" : "failed";
            m.Error = error.Message; session.Save(); throw;
        }
    }

    private void RelocalizeSurvey(Mat frame, CancellationToken token)
    {
        currentCursor = LocateCursor(frame);
        timing.CursorRepositioned();
        var masks = new List<PixelRect> { currentCursor.Exclusion(profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y) };
        PlayerLocation? player = null;
        try { player = playerMarker.Locate(frame, profile.Crop, token); }
        catch (InvalidDataException) { /* The parked vehicle can be outside a manual repair view. */ }
        if (player is not null) masks.Add(Vision.PlayerExclusion(player.Bounds, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y));
        using var clean = Vision.CropAndMask(frame, profile.Crop, masks, 0, 0);
        foreach (var tile in ResumeReferences(session.Manifest.Tiles[^1].Index))
        {
            token.ThrowIfCancellationRequested(); using var reference = session.Load(tile);
            Translation delta;
            try { delta = Vision.Register(reference, clean); } catch (InvalidDataException) { continue; }
            x = tile.X + delta.X; y = tile.Y + delta.Y;
            if (player is not null)
                activePlayer = Vision.PlayerExclusion(player.Bounds, profile.Width).Offset((int)Math.Round(x) - profile.Crop.X, (int)Math.Round(y) - profile.Crop.Y);
            session.Manifest.CurrentPlayerExclusion = activePlayer;
            current?.Dispose(); current = frame.Clone(); repair = session.Manifest.SurveyComplete;
            referenceIndex = tile.Index;
            session.Manifest.PendingViewTarget = null;
            RetainCurrent(finish: true, forceReference: true); session.Save(); return;
        }
        throw new CaptureStoppedException("当前画面与已拍区域没有足够重叠。请让红色缺口和旁边已拍区域一起进入画面，再继续。");
    }
}

public sealed class NavigationProgress
{
    private readonly Dictionary<(int X, int Y, int CursorX, int CursorY), int> visits = [];
    private int unchanged;
    public bool Add(double x, double y, CursorLocation cursor, MapMotion motion)
    {
        unchanged = Math.Abs(motion.X) < 3 && Math.Abs(motion.Y) < 3 && motion.CursorDistance < 8 ? unchanged + 1 : 0;
        var key = ((int)Math.Round(x / 16), (int)Math.Round(y / 16), (int)Math.Round(cursor.X / 24), (int)Math.Round(cursor.Y / 24));
        visits[key] = visits.GetValueOrDefault(key) + 1;
        return unchanged < 3 && visits[key] < 4;
    }
}
