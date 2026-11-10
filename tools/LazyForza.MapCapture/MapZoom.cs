using OpenCvSharp;

namespace LazyForza.MapCapture;

internal sealed class MapZoomControl
{
    public const double Tolerance = .002;
    private double? previousScale, gain;
    private int previousSteps, unchanged, reversals, observations, sent;

    public int Next(double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) throw new InvalidDataException("无法确认当前地图倍率。");
        if (Math.Abs(scale - 1) <= Tolerance) return 0;
        if (++observations > 32 || sent >= 96) throw new CaptureStoppedException("未能恢复采集倍率，已保留进度并停止缩放。");
        if (previousScale is { } last)
        {
            var change = Math.Log(scale / last);
            unchanged = Math.Abs(change) < .001 ? unchanged + 1 : 0;
            if (unchanged >= 3) throw new CaptureStoppedException("地图倍率未响应缩放，已保留进度并停止输入。");
            // FH6 wheel steps change the visible world span; pixel scale grows
            // faster near maximum zoom. Learn that inverse-scale step from the
            // observed frames instead of assuming a fixed zoom multiplier.
            var measuredGain = (1 / last - 1 / scale) / previousSteps;
            if (measuredGain is > .0005 and < 2) gain = measuredGain;
        }
        var direction = scale < 1 ? 1 : -1;
        if (previousSteps != 0 && Math.Sign(previousSteps) != direction && ++reversals >= 4)
            throw new CaptureStoppedException("当前缩放未能与采集倍率对齐，已保留进度。");
        var count = gain is { } step ? Math.Clamp((int)Math.Floor(Math.Abs(1 / scale - 1) / step), 1, 6) : 1;
        count = Math.Min(count, 96 - sent);
        previousScale = scale; previousSteps = direction * count; sent += count;
        return previousSteps;
    }
}

internal sealed record MapZoomMatch(GuideLocation Location, Point2d Focus, int TileIndex);

internal sealed class MapZoomReferences(IReadOnlyList<TileRecord> tiles, Func<TileRecord, Mat> load,
    Point2d? worldFocus) : IDisposable
{
    private Point2d? focus = worldFocus;
    private TileRecord? selected;
    public Mat? Image { get; private set; }
    public int? TileIndex => selected?.Index;

    public MapZoomMatch Measure(Mat view, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (selected is not null && Image is not null)
        {
            try { return Result(selected, MapZoom.Measure(Image, view), view.Size()); }
            catch (InvalidDataException) { }
        }
        // Native tiles share one pixel scale. Changing the reference must not
        // reset the zoom controller or its bounded input budget.
        var candidates = focus is { } point
            ? tiles.OrderBy(t => Math.Abs(t.X + view.Width / 2d - point.X) + Math.Abs(t.Y + view.Height / 2d - point.Y))
            : tiles.AsEnumerable();
        foreach (var tile in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (tile.Index == selected?.Index) continue;
            using var candidate = load(tile);
            GuideLocation location;
            try { location = MapZoom.Measure(candidate, view); }
            catch (InvalidDataException) { continue; }
            Image?.Dispose(); Image = candidate.Clone(); selected = tile;
            return Result(tile, location, view.Size());
        }
        throw new InvalidDataException("当前地图无法与已采集画面比较倍率，请让已拍区域进入画面后继续。");
    }

    private MapZoomMatch Result(TileRecord tile, GuideLocation location, Size size)
    {
        focus ??= new(tile.X + (size.Width / 2d - location.X) / location.Scale,
            tile.Y + (size.Height / 2d - location.Y) / location.Scale);
        return new(location, new(focus.Value.X - tile.X, focus.Value.Y - tile.Y), tile.Index);
    }

    public void Dispose() => Image?.Dispose();
}

internal static class MapZoom
{
    // This transform maps saved native crop pixels into the current crop. Scaled
    // copies are used for recognition only; no scaled pixels become capture tiles.
    public static GuideLocation Measure(Mat reference, Mat current)
    {
        try
        {
            var delta = Vision.Register(reference, current);
            return new(1, -delta.X, -delta.Y);
        }
        catch (InvalidDataException) { }
        foreach (var factor in new[] { 1d, .5, .25, 2 })
        {
            using var sample = reference.Resize(new Size(), factor, factor, factor < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
            try
            {
                var match = OverviewMatcher.Match(current, sample);
                return new(match.Scale * factor, match.X, match.Y);
            }
            catch (InvalidDataException) { }
        }
        throw new InvalidDataException("当前地图无法与已采集画面比较倍率，请让已拍区域进入画面后继续。");
    }

    internal static Point Anchor(CaptureProfile profile, GuideLocation measured, Point2d referenceFocus, int direction)
    {
        var crop = profile.Crop;
        var focus = new Point2d(crop.X + measured.X + measured.Scale * referenceFocus.X,
            crop.Y + measured.Y + measured.Scale * referenceFocus.Y);
        if (!crop.Contains((int)Math.Round(focus.X), (int)Math.Round(focus.Y)))
            focus = new(crop.X + crop.Width / 2d, crop.Y + crop.Height / 2d);
        var distance = Math.Min(profile.Width * .08, Math.Min(crop.Width, crop.Height) * .22);
        var candidates = new[] { new Point2d(focus.X - distance, focus.Y), new(focus.X + distance, focus.Y),
            new(focus.X, focus.Y - distance), new(focus.X, focus.Y + distance) };
        // Zoom around a point beside the vehicle, avoiding its hover card. Choose
        // the side that keeps the reference region near the centre of the screen.
        var pointer = candidates.Select(p => new Point2d(Math.Clamp(p.X, crop.X + 16, crop.Right - 17), Math.Clamp(p.Y, crop.Y + 16, crop.Bottom - 17)))
            .Where(p => Math.Sqrt(Math.Pow(p.X - focus.X, 2) + Math.Pow(p.Y - focus.Y, 2)) >= distance * .8)
            .MinBy(p => Math.Pow(focus.X + direction * .1 * (focus.X - p.X) - profile.Width / 2d, 2) +
                Math.Pow(focus.Y + direction * .1 * (focus.Y - p.Y) - profile.Height / 2d, 2));
        return new((int)Math.Round(pointer.X), (int)Math.Round(pointer.Y));
    }

    public static async Task<Mat> RestoreAsync(IGameDesktop game, CaptureProfile profile, Mat initial,
        MapZoomReferences references, Func<CancellationToken, Task<Mat>> settled, Func<Mat, CancellationToken, Mat> prepare,
        Action<string> progress, Action<object> record, Action<string, Mat> diagnostic, CancellationToken token)
    {
        Mat? frame = initial.Clone(); var control = new MapZoomControl(); var changed = false;
        try
        {
            while (true)
            {
                game.Check(token);
                using var view = prepare(frame, token);
                var match = references.Measure(view, token); var measured = match.Location;
                var steps = control.Next(measured.Scale);
                if (steps == 0)
                {
                    if (changed)
                    {
                        await game.ParkCursorAsync(token);
                        frame.Dispose(); frame = await settled(token);
                        using var parked = prepare(frame, token);
                        if (Math.Abs(references.Measure(parked, token).Location.Scale - 1) > MapZoomControl.Tolerance)
                            throw new CaptureStoppedException("地图倍率尚未稳定，已保留进度。");
                        progress("已恢复采集倍率");
                    }
                    var result = frame; frame = null; return result;
                }
                if (!changed) progress("正在恢复采集倍率");
                changed = true;
                var pointer = Anchor(profile, measured, match.Focus, Math.Sign(steps));
                record(new { Kind = "zoom", ReferenceTile = match.TileIndex, measured.Scale, Steps = steps, PointerX = pointer.X, PointerY = pointer.Y });
                game.MoveCursor(pointer.X, pointer.Y, token);
                await game.DelayAsync(180, token);
                await game.ZoomAsync(steps, token);
                frame.Dispose(); frame = await settled(token);
            }
        }
        catch (Exception error) when (error is InvalidDataException or CaptureStoppedException)
        {
            if (frame is not null && !frame.IsDisposed) diagnostic(error.Message, frame);
            throw;
        }
        finally { frame?.Dispose(); }
    }
}
