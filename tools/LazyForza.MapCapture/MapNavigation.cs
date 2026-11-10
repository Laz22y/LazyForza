namespace LazyForza.MapCapture;

public sealed record MapMotion(double X, double Y, double CursorDistance, int HoldMilliseconds, double CursorX = 0, double CursorY = 0)
{
    public double Along(bool horizontal, int sign) => (horizontal ? X : Y) * sign;
    public bool Stationary => Math.Abs(X) < 1 && Math.Abs(Y) < 1 && CursorDistance <= 3;
}

internal sealed record NavigationStep(bool Horizontal, int Sign, double Pixels, bool Sideways = false);

internal sealed class MapNavigationRoute(int width, int height, double targetX, double targetY, PixelRect? required, double tolerance, bool preferView = false,
    double inputSpeed = 1)
{
    private NavigationStep? sideStep;
    public bool HasSideStep => sideStep is not null;
    private int blocked, sideAttempts;
    private (bool Horizontal, int Sign)? previous;
    private bool reachedLimit;
    private readonly Dictionary<(bool Horizontal, int Sign), (double X, double Y)> responses = [];
    private bool sliding;
    private double bestDistance = double.PositiveInfinity;
    private int unproductiveCameraSteps;

    private bool Visible(double x, double y) => required is not null && required.X >= Math.Round(x) && required.Y >= Math.Round(y) &&
        required.Right <= Math.Round(x) + width && required.Bottom <= Math.Round(y) + height;

    private bool BroadCoverage(double x, double y) => required is not null && preferView && !sliding &&
        MapCoverage.Intersection(required, new((int)Math.Round(x), (int)Math.Round(y), width, height), out var visible) &&
        (long)visible.Width * visible.Height >= (long)required.Width * required.Height * .9;

    public bool Arrived(double x, double y) => required is null
        ? Math.Abs(targetX - x) <= tolerance && Math.Abs(targetY - y) <= tolerance
        : (Visible(x, y) || BroadCoverage(x, y)) && (!preferView || reachedLimit || sliding ||
            (Math.Abs(targetX - x) <= Math.Max(tolerance, width * .25) && Math.Abs(targetY - y) <= Math.Max(tolerance, height * .25)));

    private static double Deficit(double position, int first, int last, int size) =>
        position > first ? first - position : position + size < last ? last - position - size : 0;

    private (double X, double Y) Error(double x, double y) => required is null || (preferView && !sliding)
        ? (targetX - x, targetY - y)
        : (Deficit(Math.Round(x), required.X, required.Right, width), Deficit(Math.Round(y), required.Y, required.Bottom, height));

    private (double Gain, double Travel) Project(double x, double y, (double X, double Y) response)
    {
        var lowX = required is null ? targetX : required.Right - width;
        var highX = required is null ? targetX : required.X;
        var lowY = required is null ? targetY : required.Bottom - height;
        var highY = required is null ? targetY : required.Y;
        double Distance(double travel)
        {
            var px = x + travel * response.X; var py = y + travel * response.Y;
            return Math.Sqrt(Math.Pow(px - Math.Clamp(px, lowX, highX), 2) + Math.Pow(py - Math.Clamp(py, lowY, highY), 2));
        }
        var candidates = new List<double> { 0 };
        if (Math.Abs(response.X) > .0001) { candidates.Add((lowX - x) / response.X); candidates.Add((highX - x) / response.X); }
        if (Math.Abs(response.Y) > .0001) { candidates.Add((lowY - y) / response.Y); candidates.Add((highY - y) / response.Y); }
        var norm = response.X * response.X + response.Y * response.Y;
        foreach (var px in new[] { lowX, highX })
        foreach (var py in new[] { lowY, highY })
            candidates.Add(((px - x) * response.X + (py - y) * response.Y) / norm);
        var best = candidates.Where(t => t >= 0).OrderBy(Distance).ThenBy(t => t).First();
        return (Distance(0) - Distance(best), best);
    }

    public NavigationStep Next(double x, double y)
    {
        if (sideStep is not null) return sideStep;
        // Work on the visibility deficit, not the error to an exact camera pose.
        var (dx, dy) = Error(x, y);
        var horizontal = Math.Abs(dx) >= Math.Abs(dy); var along = horizontal ? dx : dy;
        // At a sloped camera boundary, A and W can produce opposite movements
        // along the same boundary. Choose by their measured two-dimensional
        // progress; independently correcting X/Y would repeatedly undo each other.
        if (sliding)
        {
            var choices = new[] { (Horizontal: true, Error: dx), (Horizontal: false, Error: dy) }
                .Where(c => Math.Abs(c.Error) >= 1)
                .Select(c =>
                {
                    if (!responses.TryGetValue((c.Horizontal, Math.Sign(c.Error)), out var response))
                        return (c.Horizontal, c.Error, Gain: double.PositiveInfinity, Travel: Math.Abs(c.Error));
                    var projected = Project(x, y, response);
                    return (c.Horizontal, c.Error, projected.Gain, projected.Travel);
                }).OrderByDescending(c => c.Gain).ToArray();
            if (choices.Length == 0 || choices[0].Gain < 4) throw new NavigationUnavailableException();
            var choice = choices[0]; horizontal = choice.Horizontal;
            along = Math.Sign(choice.Error) * Math.Max(4, choice.Travel);
        }
        var size = horizontal ? width : height;
        var minimum = required is null || sliding ? 0 : Math.Min(size * .15, (size - (horizontal ? required.Width : required.Height)) / 3d);
        return new(horizontal, Math.Sign(along), Math.Min(size * .6, Math.Max(Math.Abs(along), minimum)));
    }

    public void Observe(NavigationStep step, MapMotion motion, double x, double y)
    {
        var travel = Math.Sqrt(motion.X * motion.X + motion.Y * motion.Y);
        if (travel >= 8)
        {
            var alongCamera = Math.Abs(step.Horizontal ? motion.X : motion.Y);
            var crossCamera = Math.Abs(step.Horizontal ? motion.Y : motion.X);
            // At a curved limit the reticle itself also moves. Waiting for a
            // stationary reticle discards the very evidence needed here.
            if (motion.Along(step.Horizontal, step.Sign) >= 3)
            {
                var input = Math.Max(1, motion.HoldMilliseconds * inputSpeed);
                responses[(step.Horizontal, step.Sign)] = (motion.X / input, motion.Y / input);
                if (!sliding && crossCamera > Math.Max(8, alongCamera * .2))
                { sliding = true; bestDistance = double.PositiveInfinity; unproductiveCameraSteps = 0; }
            }
            var error = Error(x, y); var distance = error.X * error.X + error.Y * error.Y;
            if (distance + 64 < bestDistance) { bestDistance = distance; unproductiveCameraSteps = 0; }
            else if (++unproductiveCameraSteps >= 4) throw new NavigationUnavailableException();
        }
        var direction = (step.Horizontal, step.Sign);
        if (previous != direction) { blocked = 0; previous = direction; }
        var along = motion.Along(step.Horizontal, step.Sign);
        var cursorAlong = step.Horizontal ? motion.CursorX : motion.CursorY;
        blocked = along < 1 && Math.Abs(cursorAlong) < 8 ? blocked + 1 : 0;
        if (step.Sideways)
        {
            if (along >= 3) { sideStep = null; blocked = 0; }
            else if (blocked >= 3) throw new NavigationUnavailableException();
            return;
        }
        if (blocked < 3) return;
        if (preferView && Visible(x, y)) { reachedLimit = true; return; }
        if (required is null || ++sideAttempts > 2) throw new NavigationUnavailableException();
        var horizontal = !step.Horizontal; var size = horizontal ? width : height;
        var position = horizontal ? x : y; var preferred = horizontal ? targetX : targetY;
        var low = (horizontal ? required.Right : required.Bottom) - size;
        var high = horizontal ? required.X : required.Y;
        var directionSign = Math.Sign(preferred - position);
        if (directionSign == 0) directionSign = Math.Sign((low + high) / 2d - position);
        if (directionSign == 0) directionSign = sideAttempts == 1 ? 1 : -1;
        if (directionSign > 0 && high - position < 3) directionSign = -1;
        if (directionSign < 0 && position - low < 3) directionSign = 1;
        var space = directionSign > 0 ? high - position : position - low;
        if (space < 3) throw new NavigationUnavailableException();
        sideStep = new(horizontal, directionSign, Math.Min(size * .2, space), true); blocked = 0;
    }
}

// A stationary viewport while the selection cursor crosses the screen is not an edge.
// Evidence is accumulated per direction, including the perpendicular camera motion.
public sealed class EdgeObservation
{
    private int samples, heldMilliseconds;
    public bool Add(MapMotion motion)
    {
        if (!motion.Stationary) { samples = heldMilliseconds = 0; return false; }
        samples++; heldMilliseconds += motion.HoldMilliseconds;
        return samples >= 3 && heldMilliseconds >= 1500;
    }
}

public sealed class PanTiming(int initialMilliseconds)
{
    private readonly Dictionary<string, double> speeds = [];
    private readonly Dictionary<string, double> cursorLimits = [];
    private readonly Dictionary<string, double> crossSpeeds = [];
    private string? previousKey;
    private int idleMilliseconds;
    private double maximumSpeed;

    public void CursorRepositioned() { previousKey = null; idleMilliseconds = 0; }
    public double PositionTolerance => Math.Max(32, maximumSpeed * 60 * .6 + 2);
    internal double SelectionSpeed => maximumSpeed > 0 ? maximumSpeed : 1;

    public int Duration(string key, double wantedPixels, double maximumPixels = double.PositiveInfinity, double? cursorPosition = null, int sign = 0,
        double maximumCrossPixels = double.PositiveInfinity, bool broad = false)
    {
        // Reversals may first move only the cursor. Never infer a slower camera speed
        // from that interval or from a clipped displacement at a boundary.
        var speed = Math.Max(maximumSpeed, speeds.GetValueOrDefault(key));
        var allowance = broad ? 1.06 : 1.2;
        var maximumHold = broad ? 2200 : 1200;
        var transit = cursorPosition is { } position && cursorLimits.TryGetValue(key, out var edge) ? Math.Max(0, (edge - position) * sign) : 0;
        wantedPixels += transit; maximumPixels += transit;
        var ceiling = speed > 0 ? Math.Clamp(maximumPixels / (speed * allowance), 60, maximumHold) : initialMilliseconds;
        // Cursor transit is not permission to overshoot a nearby destination once
        // the camera starts moving. Bound reversals and idle recovery by distance too.
        if (speed > 0) ceiling = Math.Min(ceiling, Math.Clamp(wantedPixels / (speed * allowance), 60, maximumHold));
        if (crossSpeeds.GetValueOrDefault(key) is > 0 and var crossSpeed)
            ceiling = Math.Min(ceiling, Math.Clamp(maximumCrossPixels / (crossSpeed * 1.2), 60, maximumHold));
        if (key != previousKey) return (int)(previousKey is not null && cursorLimits.ContainsKey(key) || transit > 0
            ? ceiling : Math.Min(initialMilliseconds, ceiling));
        if (idleMilliseconds > 0) return (int)Math.Min(ceiling, initialMilliseconds + idleMilliseconds);
        return speed > 0 ? (int)Math.Clamp(Math.Min(ceiling, wantedPixels / (speed * allowance)), 60, maximumHold) : initialMilliseconds;
    }

    public void Observe(string key, MapMotion motion, bool horizontal, int sign, double? cursorPosition = null)
    {
        // Ignore mouse-to-keyboard recentering; subsequent keyboard moves give
        // a conservative bound for sliding in the perpendicular camera axis.
        if (previousKey is not null)
        {
            var cross = Math.Abs(horizontal ? motion.Y : motion.X);
            // A slope is local. A later straight movement must not retain the
            // largest cross-axis velocity ever seen at a distant map boundary.
            crossSpeeds[key] = cross / motion.HoldMilliseconds;
        }
        if (key != previousKey) idleMilliseconds = 0;
        previousKey = key;
        var forward = motion.Along(horizontal, sign);
        var selection = forward + (horizontal ? motion.CursorX : motion.CursorY) * sign;
        if (cursorPosition is { } position && forward >= 20 && Math.Abs(horizontal ? motion.CursorX : motion.CursorY) <= 8)
            cursorLimits[key] = position;
        // A mouse-to-keyboard transition can recenter the camera and move the
        // reticle the opposite way. Only their sum is selection travel in map space.
        maximumSpeed = Math.Max(maximumSpeed, Math.Max(0, selection) / motion.HoldMilliseconds);
        if (forward < 1) { idleMilliseconds += motion.HoldMilliseconds; return; }
        idleMilliseconds = 0;
        speeds[key] = Math.Max(speeds.GetValueOrDefault(key), Math.Max(0, selection) / motion.HoldMilliseconds);
    }
}
