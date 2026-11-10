namespace LazyForza.Maps;

public readonly record struct MapPoint(double X, double Y)
{
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);
}

// The second input is world Z. Elevation Y is never used for map placement.
public sealed record MapAffine(double A, double B, double C, double D, double E, double F)
{
    public MapPoint Transform(double x, double z) => new(A * x + B * z + C, D * x + E * z + F);
    public MapAffine Inverse()
    {
        var det = A * E - B * D;
        if (new[] { A, B, C, D, E, F }.Any(v => !double.IsFinite(v)) || Math.Abs(det) < 1e-12)
            throw new InvalidDataException("地图坐标转换无效。");
        return new(E / det, -B / det, (B * F - E * C) / det, -D / det, A / det, (D * C - A * F) / det);
    }
}

public readonly record struct MapRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

public sealed class MapViewport
{
    private MapDisplayBoundary? boundary;
    private double viewWidth, viewHeight;
    public double MinimumZoom => boundary is null || viewWidth <= 0 || viewHeight <= 0 ? .002 :
        Math.Clamp(Math.Min(viewWidth / boundary.Bounds.Width, viewHeight / boundary.Bounds.Height) * .96, .002, 8);
    public MapPoint Center { get; private set; }
    public double Zoom { get; private set; } = .05; // DIPs per original map pixel.
    public void Configure(MapDisplayBoundary? value, double width, double height)
    {
        var fitted = boundary is not null && viewWidth > 0 && viewHeight > 0 && Zoom <= MinimumZoom * 1.001;
        boundary = value; viewWidth = Math.Max(0, width); viewHeight = Math.Max(0, height);
        if (fitted) Zoom = MinimumZoom;
        Constrain();
    }
    public void SetCenter(MapPoint value) { if (value.IsFinite) { Center = value; Constrain(); } }
    public void SetZoom(double value) { if (double.IsFinite(value)) { Zoom = Math.Clamp(value, MinimumZoom, 8); Constrain(); } }
    public void SetView(MapPoint center, double zoom)
    { if (center.IsFinite && double.IsFinite(zoom)) { Center = center; Zoom = Math.Clamp(zoom, MinimumZoom, 8); Constrain(); } }
    private void Constrain()
    {
        Zoom = Math.Clamp(Zoom, MinimumZoom, 8);
        if (boundary is not null && viewWidth > 0 && viewHeight > 0)
            Center = boundary.ConstrainCenter(Center, viewWidth / Zoom / 2, viewHeight / Zoom / 2);
    }
    public void Fit(int mapWidth, int mapHeight, double width, double height)
    {
        var bounds = boundary?.Bounds ?? new(0, 0, mapWidth, mapHeight);
        SetView(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), Math.Min(width / bounds.Width, height / bounds.Height) * .96);
    }
    public MapPoint ToScreen(MapPoint native, double width, double height) =>
        new((native.X - Center.X) * Zoom + width / 2, (native.Y - Center.Y) * Zoom + height / 2);
    public MapPoint ToNative(MapPoint screen, double width, double height) =>
        new((screen.X - width / 2) / Zoom + Center.X, (screen.Y - height / 2) / Zoom + Center.Y);
    public void ZoomAt(double multiplier, MapPoint screen, double width, double height)
    {
        var before = ToNative(screen, width, height);
        SetZoom(Zoom * multiplier);
        var after = ToNative(screen, width, height);
        SetCenter(new(Center.X + before.X - after.X, Center.Y + before.Y - after.Y));
    }
    public void Pan(double screenX, double screenY) => SetCenter(new(Center.X - screenX / Zoom, Center.Y - screenY / Zoom));
    public MapRect Visible(double width, double height) => new(Center.X - width / Zoom / 2, Center.Y - height / Zoom / 2, width / Zoom, height / Zoom);
}
