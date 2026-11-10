namespace LazyForza.MapCapture;

public sealed class SweepView
{
    public PixelRect View { get; init; } = new(0, 0, 1, 1);
    public PixelRect Region { get; init; } = new(0, 0, 1, 1);
    public int Row { get; init; }
    public int Direction { get; init; }
    public int Attempts { get; set; }
    public bool Visited { get; set; }
    public bool Limited { get; set; }
}

public sealed record SweepLimit(double X, double Y, bool Horizontal, int Sign, PixelRect? Goal = null);
public sealed record SweepRowEnd(int Row, int Direction, int X);

// The photographed windows overlap; their responsibility regions partition the
// output. Coverage, camera limits and the output rectangle remain separate.
public sealed class SurveySweep
{
    public const double Overlap = .25;
    public const double Stride = 1 - Overlap;
    public int Version { get; init; } = 1;
    public List<SweepView> Views { get; init; } = [];
    public List<SweepLimit> Limits { get; init; } = [];
    public List<SweepRowEnd> RowEnds { get; init; } = [];
    public int Pass { get; set; }
    public int Cursor { get; set; }
    public int? Active { get; set; }
    public int ActiveInputs { get; set; }

    public static SurveySweep Create(SurveyPlan plan, CaptureProfile profile)
    {
        var bounds = MapRegions.Bounds(plan.RequiredRegions);
        var xs = Positions(bounds.X, bounds.Right, profile.Crop.Width);
        var ys = Positions(bounds.Y, bounds.Bottom, profile.Crop.Height);
        var result = new SurveySweep();
        for (var row = 0; row < ys.Length; row++)
        {
            var yi = ys.Length - 1 - row;
            var direction = row % 2 == 0 ? 1 : -1;
            for (var c = 0; c < xs.Length; c++)
            {
                var xi = direction == 1 ? c : xs.Length - 1 - c;
                var view = new PixelRect(xs[xi], ys[yi], profile.Crop.Width, profile.Crop.Height);
                var left = xi == 0 ? bounds.X : (xs[xi - 1] + profile.Crop.Width + xs[xi]) / 2;
                var right = xi == xs.Length - 1 ? bounds.Right : (xs[xi] + profile.Crop.Width + xs[xi + 1]) / 2;
                var top = yi == 0 ? bounds.Y : (ys[yi - 1] + profile.Crop.Height + ys[yi]) / 2;
                var bottom = yi == ys.Length - 1 ? bounds.Bottom : (ys[yi] + profile.Crop.Height + ys[yi + 1]) / 2;
                var region = new PixelRect(left, top, right - left, bottom - top);
                if (plan.RequiredRegions.Any(r => r.Intersects(region)))
                    result.Views.Add(new() { View = view, Region = region, Row = row, Direction = direction });
            }
        }
        return result;
    }

    private static int[] Positions(int first, int last, int size)
    {
        if (last - first <= size) return [first];
        var intervals = (int)Math.Ceiling((last - first - size) / (size * Stride));
        return Enumerable.Range(0, intervals + 1).Select(i => first + (int)Math.Round((last - first - size) * (double)i / intervals)).ToArray();
    }

    public void Validate()
    {
        if (Version != 1 || Views.Count is < 1 or > 10000 || Pass is < 0 or > 2 || Cursor < 0 || Cursor > Views.Count ||
            Active is { } active && (active < 0 || active >= Views.Count) || ActiveInputs is < 0 or > 32 ||
            Views.Any(v => v.Attempts is < 0 or > 3 || v.View.Width < 1 || v.View.Height < 1 || v.Region.Width < 1 || v.Region.Height < 1) ||
            Limits.Any(l => !double.IsFinite(l.X) || !double.IsFinite(l.Y) || Math.Abs(l.Sign) != 1))
            throw new InvalidDataException("逐行采集记录无效。");
    }

    public static long MissingArea(PixelRect region, IReadOnlyList<PixelRect> missing) =>
        missing.Sum(g => MapCoverage.Intersection(region, g, out var part) ? (long)part.Width * part.Height : 0);

    public SweepView? Next(IReadOnlyList<PixelRect> missing)
    {
        if (Active is { } active) return Views[active];
        while (Pass < 2)
        {
            while (Cursor < Views.Count)
            {
                var index = Cursor++; var view = Views[index];
                var area = MissingArea(view.Region, missing);
                if (area == 0) { view.Visited = true; continue; }
                if (Pass == 0)
                {
                    if (view.Visited) continue;
                    view.Visited = true;
                    // Small cursor holes are handled together after the main pass.
                    if (area < (long)view.View.Width * view.View.Height * .04) continue;
                    if (RowEnds.Any(e => e.Row == view.Row && e.Direction == view.Direction && (view.View.X - e.X) * e.Direction > 0)) continue;
                }
                if (view.Attempts >= 3) continue;
                view.Attempts++; Active = index; ActiveInputs = 0; return view;
            }
            Pass++; Cursor = 0;
        }
        return null;
    }

    public static PixelRect Aim(SweepView target, IReadOnlyList<PixelRect> missing)
    {
        var parts = missing.Select(g => MapCoverage.Intersection(target.Region, g, out var part) ? part : null)
            .Where(p => p is not null).Cast<PixelRect>().ToArray();
        return MapRegions.Bounds(parts);
    }

    public void Finish(SweepView view, bool limited, SweepLimit? end = null)
    {
        view.Limited |= limited;
        if (Pass == 0 && end is { Horizontal: true } && end.Sign == view.Direction &&
            Math.Abs(end.Y - view.View.Y) < view.View.Height * .25 &&
            !RowEnds.Any(e => e.Row == view.Row && e.Direction == view.Direction))
            RowEnds.Add(new(view.Row, view.Direction, view.View.X));
        Active = null; ActiveInputs = 0;
    }

    public bool IsLimited(double x, double y, bool horizontal, int sign, int width, int height, PixelRect? goal = null) =>
        Limits.Any(l => l.Horizontal == horizontal && l.Sign == sign &&
            Math.Abs(l.X - x) < Math.Max(8, width * (horizontal ? .08 : .015)) &&
            Math.Abs(l.Y - y) < Math.Max(8, height * (horizontal ? .015 : .08)) && SameApproach(l, goal, width, height));

    public void Remember(SweepLimit limit, int width, int height)
    {
        if (!IsLimited(limit.X, limit.Y, limit.Horizontal, limit.Sign, width, height, limit.Goal)) Limits.Add(limit);
    }

    private static bool SameApproach(SweepLimit limit, PixelRect? goal, int width, int height)
    {
        if (limit.Goal is null || goal is null) return true;
        (double X, double Y) Direction(PixelRect r) =>
            (Math.Max(0, r.Right - limit.X - width) - Math.Max(0, limit.X - r.X),
             Math.Max(0, r.Bottom - limit.Y - height) - Math.Max(0, limit.Y - r.Y));
        var a = Direction(limit.Goal); var b = Direction(goal);
        return a.X * b.X + a.Y * b.Y > .5 * Math.Sqrt((a.X * a.X + a.Y * a.Y) * (b.X * b.X + b.Y * b.Y));
    }

    internal bool BlocksApproach(double x, double y, PixelRect required, int width, int height) => Limits.Any(l => SameApproach(l, required, width, height) && (l.Horizontal
        ? Math.Abs(y - l.Y) < Math.Max(8, height * .015) && (l.Sign > 0 ? required.Right - width > l.X + 1 && x <= l.X : required.X < l.X - 1 && x >= l.X)
        : Math.Abs(x - l.X) < Math.Max(8, width * .015) && (l.Sign > 0 ? required.Bottom - height > l.Y + 1 && y <= l.Y : required.Y < l.Y - 1 && y >= l.Y)));

    public static void Ensure(CaptureSession session)
    {
        var plan = session.Manifest.SurveyPlan!;
        if (plan.Sweep is not null) return;
        var sweep = Create(plan, session.Manifest.Profile);
        var backup = Path.Combine(session.DirectoryPath, "session-before-row-sweep.json");
        CaptureSession.RejectLinks(backup);
        if (!File.Exists(backup)) File.Copy(Path.Combine(session.DirectoryPath, "session.json"), backup);
        // Keep old target history as well as all native images, edges and calibration.
        plan.Sweep = sweep; session.Save();
    }
}

internal sealed class SweepNavigation(int width, int height, PixelRect view, PixelRect required, SurveySweep sweep)
{
    private (double X, double Y)? previousMotion;
    private int noProgress, cursorOnly;
    public SweepLimit? End { get; private set; }

    private (double X, double Y) Deficit(double x, double y) =>
        (x > required.X ? required.X - x : x + width < required.Right ? required.Right - x - width : 0,
         y > required.Y ? required.Y - y : y + height < required.Bottom ? required.Bottom - y - height : 0);

    public bool Arrived(double x, double y)
    {
        var (dx, dy) = Deficit(Math.Round(x), Math.Round(y)); return dx == 0 && dy == 0;
    }

    public NavigationStep Next(double x, double y)
    {
        var (dx, dy) = Deficit(Math.Round(x), Math.Round(y));
        // Align the row first. A remembered vertical limit permits entry from
        // another column; it never proves that the whole row is unreachable.
        var choices = new[] { (Horizontal: false, Error: dy), (Horizontal: true, Error: dx) };
        foreach (var c in choices)
        {
            if (c.Error == 0 || sweep.IsLimited(x, y, c.Horizontal, Math.Sign(c.Error), width, height, required)) continue;
            var preferred = c.Horizontal ? view.X - x : view.Y - y;
            var distance = Math.Sign(preferred) == Math.Sign(c.Error) ? Math.Max(Math.Abs(c.Error), Math.Abs(preferred)) : Math.Abs(c.Error);
            return new(c.Horizontal, Math.Sign(c.Error), Math.Min((c.Horizontal ? width : height) * SurveySweep.Stride, distance));
        }
        // A curved top/bottom may be reachable from the middle of this window
        // although X already contains the gap. Try that different entrance once;
        // a local limit never invalidates every camera pose that can see the gap.
        foreach (var horizontal in new[] { true, false })
        {
            var delta = horizontal ? view.X - x : view.Y - y;
            if (Math.Abs(delta) < (horizontal ? width : height) * .1 ||
                sweep.IsLimited(x, y, horizontal, Math.Sign(delta), width, height, required)) continue;
            return new(horizontal, Math.Sign(delta), Math.Min((horizontal ? width : height) * SurveySweep.Stride, Math.Abs(delta)), true);
        }
        throw new NavigationUnavailableException();
    }

    public void Observe(NavigationStep step, MapMotion motion, double beforeX, double beforeY, double x, double y)
    {
        if (motion.Along(step.Horizontal, step.Sign) < 0 &&
            motion.Along(step.Horizontal, step.Sign) + (step.Horizontal ? motion.CursorX : motion.CursorY) * step.Sign > 0)
        { previousMotion = null; noProgress = 0; return; }
        var old = Deficit(beforeX, beforeY); var now = Deficit(x, y);
        var gain = Math.Sqrt(old.X * old.X + old.Y * old.Y) - Math.Sqrt(now.X * now.X + now.Y * now.Y);
        var travel = Math.Sqrt(motion.X * motion.X + motion.Y * motion.Y);
        if (travel < 3 && motion.CursorDistance >= 8)
        {
            if (++cursorOnly < 5) return;
        }
        else cursorOnly = 0;
        var reversing = previousMotion is { } p && travel > 20 &&
            p.X * motion.X + p.Y * motion.Y < -.4 * Math.Sqrt(p.X * p.X + p.Y * p.Y) * travel;
        if (travel >= 20) previousMotion = (motion.X, motion.Y);
        noProgress = gain >= Math.Min(32, (step.Horizontal ? width : height) * .04) ? 0 : noProgress + 1;
        if (reversing || noProgress >= 2 || cursorOnly >= 5)
        {
            End = new(x, y, step.Horizontal, step.Sign, travel >= 3 || motion.CursorDistance >= 8 ? required : null);
            sweep.Remember(End, width, height);
            if (reversing) throw new NavigationUnavailableException();
            noProgress = cursorOnly = 0;
        }
    }
}
