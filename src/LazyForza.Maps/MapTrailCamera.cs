namespace LazyForza.Maps;

public readonly record struct MapCameraFrame(MapPoint Center, double Zoom);

/// <summary>A continuous pullback from the first recorded point to the period's final extent.</summary>
public sealed class MapTrailCamera
{
    public static TimeSpan Duration { get; } = TimeSpan.FromSeconds(.8);
    public MapCameraFrame Start { get; }
    public MapCameraFrame End { get; }

    public MapTrailCamera(MapDisplayBoundary boundary, double width, double height,
        MapPoint firstPoint, MapRect? trailBounds, bool fitWholeMap)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var viewport = new MapViewport(); viewport.Configure(boundary, width, height);
        var bounds = !fitWholeMap && trailBounds is { } trails ? trails : boundary.Bounds;
        var center = new MapPoint(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var zoom = fitWholeMap || trailBounds is null ? viewport.MinimumZoom :
            Math.Min(Math.Max(1, width - 48) / Math.Max(1, bounds.Width), Math.Max(1, height - 48) / Math.Max(1, bounds.Height));
        viewport.SetView(center, zoom);
        End = new(viewport.Center, viewport.Zoom);
        // A neighbourhood view, or at least four times the final fit, within the native zoom limit.
        viewport.SetView(firstPoint, Math.Max(End.Zoom * 4, Math.Min(width, height) / 1400));
        Start = new(viewport.Center, viewport.Zoom);
    }

    public MapCameraFrame At(TimeSpan elapsed) => Frame(elapsed.TotalSeconds / Duration.TotalSeconds);

    public MapCameraFrame Frame(double progress)
    {
        var t = Math.Clamp(progress, 0, 1);
        if (t <= 0) return Start;
        if (t >= 1) return End;
        // A brisk opening move with a short ease-out; the rest of the trail playback is stationary.
        var eased = 1 - Math.Pow(1 - t, 3);
        var zoom = Math.Exp(Math.Log(Start.Zoom) + (Math.Log(End.Zoom) - Math.Log(Start.Zoom)) * eased);
        // Move the centre with the expanding native field of view, keeping the starting area
        // visible instead of sweeping it off-screen while the camera is still close.
        var span = 1 / End.Zoom - 1 / Start.Zoom;
        var move = Math.Abs(span) < 1e-9 ? eased : (1 / zoom - 1 / Start.Zoom) / span;
        return new(new(Start.Center.X + (End.Center.X - Start.Center.X) * move,
            Start.Center.Y + (End.Center.Y - Start.Center.Y) * move), zoom);
    }
}
