using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

public sealed partial class MapView : FrameworkElement
{
    private readonly Guid consumer = Guid.NewGuid();
    private MapTileCache? cache;
    private Point? dragging;
    private Point? pointerDown;
    private bool pointerMoved;
    private int redrawPending;
    private MapRouteDrawing? routeDrawing;
    private Guid? selectedRouteId;
    private MapRegionDrawing? regionDrawing;
    public MapRegionLayer? RegionLayer { get; private set; }
    public string? SelectedRegionId { get; private set; }
    public event Action<string?>? RegionSelected;
    public MapRouteLayer? RouteLayer { get; private set; }
    public Guid? SelectedRouteId => selectedRouteId;
    public Guid? HighlightedRouteId { get; private set; }
    public MapViewport Viewport { get; } = new();
    public MapPoint? Marker { get; private set; }
    public bool FollowPosition { get; set; } = true;
    public bool ShowCalibrationPoints { get; set; }
    public bool ContextualRegions { get; set; }
    private bool hoverRegions = true;
    public bool HoverRegions
    {
        get => hoverRegions;
        set { hoverRegions = value; if (!value) ClearHover(); InvalidateVisual(); }
    }
    public bool CompactScale { get; set; }
    public bool ShowScale { get; set; } = true;
    public IReadOnlySet<Guid>? VisibleRouteIds { get; set; }
    public MapFootprintDrawing? Footprints { get; set; }
    public bool Heatmap { get; set; }
    public event Action<MapRegion?>? RegionHovered;
    public event Action<Guid?>? RouteClicked;
    private string? hoveredRegion;
    public bool Stale { get; set; }
    public event Action? ViewChanged;
    public event Action<MapPoint>? MapClicked;
    public MapTileCache? TileCache => cache;
    public MapView()
    {
        ClipToBounds = true; Focusable = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Unloaded += (_, _) => { if (cache is not null) { cache.Release(consumer); cache.Changed -= OnTilesChanged; } };
        Loaded += (_, _) => { if (cache is not null) { cache.Changed -= OnTilesChanged; cache.Changed += OnTilesChanged; } };
        SizeChanged += (_, _) => { Viewport.Configure(DisplayBoundary, ActualWidth, ActualHeight); InvalidateVisual(); ViewChanged?.Invoke(); };
    }
    public void Attach(MapTileCache? value)
    {
        if (cache is not null) { cache.Changed -= OnTilesChanged; cache.Release(consumer); }
        cache = value;
        DisplayBoundary = value is null ? null : MapDisplayBoundary.For(value.Package.Map);
        Viewport.Configure(DisplayBoundary, ActualWidth, ActualHeight);
        if (value is null || RouteLayer?.Matches(value.Package.Map) == false) SetRouteLayer(null);
        if (value is null || RegionLayer?.Matches(value.Package.Map) == false) SetRegionLayer(null);
        if (cache is not null) cache.Changed += OnTilesChanged;
        InvalidateVisual();
    }
    public void SetRouteLayer(MapRouteLayer? layer)
    {
        if (layer is not null && cache is not null && !layer.Matches(cache.Package.Map)) throw new ArgumentException("赛道覆盖层与当前地图坐标不一致。");
        if (ReferenceEquals(layer, RouteLayer)) return;
        RouteLayer = layer; routeDrawing = layer is null ? null : new(layer); selectedRouteId = HighlightedRouteId = null; InvalidateVisual();
    }
    public void HighlightRoute(Guid? id)
    {
        if (id is not null && (RouteLayer?.Routes.Any(r => r.Id == id) != true || VisibleRouteIds?.Contains(id.Value) == false)) id = null;
        if (HighlightedRouteId == id) return;
        HighlightedRouteId = id; InvalidateVisual();
    }
    public void SelectRoute(Guid? id)
    {
        if (id is not null && RouteLayer?.Routes.Any(r => r.Id == id) != true) throw new ArgumentException("赛道不在当前覆盖层中。");
        selectedRouteId = id; InvalidateVisual();
    }
    public void FitRoutes()
    {
        if (RouteLayer?.Bounds(selectedRouteId) is not { } bounds || ActualWidth <= 0 || ActualHeight <= 0) return;
        FollowPosition = false;
        Viewport.SetView(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
            Math.Min(ActualWidth / Math.Max(100, bounds.Width), ActualHeight / Math.Max(100, bounds.Height)) * .85);
        InvalidateVisual(); ViewChanged?.Invoke();
    }
    public static Color RouteCategoryColor(string? category) => MapRouteDrawing.CategoryColor(category);
    public void SetRegionLayer(MapRegionLayer? layer)
    {
        if (layer is not null && cache is not null && !layer.Matches(cache.Package.Map)) throw new ArgumentException("区域覆盖层与当前地图坐标不一致。");
        if (ReferenceEquals(layer, RegionLayer)) return;
        RegionLayer = layer; regionDrawing = layer is null ? null : new(layer); SelectedRegionId = null; InvalidateVisual();
    }
    public void SelectRegion(string? id)
    {
        if (id is not null && RegionLayer?.Regions.Any(r => r.Id == id) != true) throw new ArgumentException("区域不在当前覆盖层中。");
        SelectedRegionId = id; InvalidateVisual();
    }
    public void SelectRegionAt(MapPoint point)
    {
        if (RegionLayer is null) return;
        SelectRegion(RegionLayer.FindAt(point)?.Id); RegionSelected?.Invoke(SelectedRegionId);
    }
    public void FitRegions()
    {
        if (RegionLayer?.Bounds(SelectedRegionId) is not { } bounds || ActualWidth <= 0 || ActualHeight <= 0) return;
        FollowPosition = false;
        Viewport.SetView(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
            Math.Min(ActualWidth / Math.Max(100, bounds.Width), ActualHeight / Math.Max(100, bounds.Height)) * .86);
        InvalidateVisual(); ViewChanged?.Invoke();
    }
    private void OnTilesChanged()
    {
        if (Interlocked.Exchange(ref redrawPending, 1) != 0 || Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.BeginInvoke(() => { Interlocked.Exchange(ref redrawPending, 0); InvalidateVisual(); });
    }
    public void SetPosition(MapPoint? position)
    {
        Marker = position;
        if (FollowPosition && position is { } p && cache?.Package.Map.Contains(p) == true) Viewport.SetCenter(p);
        InvalidateVisual();
    }
    public void Fit()
    {
        if (cache is null) return;
        FollowPosition = false; Viewport.Fit(cache.Package.Map.Width, cache.Package.Map.Height, ActualWidth, ActualHeight);
        InvalidateVisual(); ViewChanged?.Invoke();
    }
    public void SetView(MapCameraFrame frame)
    {
        FollowPosition = false;
        var before = new MapCameraFrame(Viewport.Center, Viewport.Zoom);
        Viewport.SetView(frame.Center, frame.Zoom);
        if (before == new MapCameraFrame(Viewport.Center, Viewport.Zoom)) return;
        InvalidateVisual(); ViewChanged?.Invoke();
    }
    public void Zoom(double factor)
    { Viewport.ZoomAt(factor, new(ActualWidth / 2, ActualHeight / 2), ActualWidth, ActualHeight); InvalidateVisual(); ViewChanged?.Invoke(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ClearHover();
        var p = e.GetPosition(this); Viewport.ZoomAt(Math.Pow(1.2, e.Delta / 120d), new(p.X, p.Y), ActualWidth, ActualHeight);
        FollowPosition = false; InvalidateVisual(); ViewChanged?.Invoke(); e.Handled = true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        { MapClicked?.Invoke(Viewport.ToNative(new(point.X, point.Y), ActualWidth, ActualHeight)); e.Handled = true; return; }
        pointerDown = dragging = point; pointerMoved = false; CaptureMouse(); e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging is not { } old)
        {
            if (ContextualRegions && HoverRegions)
            {
                var cursor = e.GetPosition(this);
                var region = RegionLayer?.FindAt(Viewport.ToNative(new(cursor.X, cursor.Y), ActualWidth, ActualHeight));
                if (hoveredRegion != region?.Id) { hoveredRegion = region?.Id; RegionHovered?.Invoke(region); InvalidateVisual(); }
            }
            return;
        }
        ClearHover();
        var point = e.GetPosition(this);
        if (!pointerMoved && pointerDown is { } down)
        {
            if (Math.Abs(point.X - down.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(point.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pointerMoved = true; FollowPosition = false;
        }
        Viewport.Pan(point.X - old.X, point.Y - old.Y); dragging = point;
        InvalidateVisual(); ViewChanged?.Invoke();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        var click = pointerDown is { } down && !pointerMoved &&
            Math.Abs(point.X - down.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(point.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance;
        dragging = pointerDown = null; ReleaseMouseCapture();
        if (click)
        {
            var native = Viewport.ToNative(new(point.X, point.Y), ActualWidth, ActualHeight);
            if (ContextualRegions) RouteClicked?.Invoke(RouteLayer is null ? null : MapRouteSelection.HitTest(RouteLayer, VisibleRouteIds, native, 8 / Viewport.Zoom));
            else SelectRegionAt(native);
        }
        e.Handled = true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { dragging = pointerDown = null; base.OnLostMouseCapture(e); }
    protected override void OnMouseLeave(MouseEventArgs e) { ClearHover(); base.OnMouseLeave(e); }
    private void ClearHover() { if (hoveredRegion is null) return; hoveredRegion = null; RegionHovered?.Invoke(null); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(BackgroundColor), null, new(0, 0, ActualWidth, ActualHeight));
        if (cache is null || ActualWidth < 1 || ActualHeight < 1) return;
        var package = cache.Package; var visible = Viewport.Visible(ActualWidth, ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(this); var level = package.ChooseLevel(Viewport.Zoom * dpi.DpiScaleX);
        var coarse = package.Manifest.Levels[^1];
        var fallback = package.TilesIn(visible, coarse.Downsample).ToArray();
        var detail = package.TilesIn(visible, level.Downsample).Take(200).ToArray();
        cache.SetDemand(consumer, fallback.Concat(detail), MutedTerrain);
        dc.PushClip(ScreenBoundary());
        var terrainPushes = PushTerrainStyle(dc);
        var loaded = detail.Select(key => (Key: key, Bitmap: cache.Get(key, MutedTerrain))).ToArray();
        var missing = loaded.Where(tile => tile.Bitmap is null).ToArray();
        if (missing.Length > 0)
        {
            // Transparent detail must replace coarse content, not reveal a blurred copy of the road below it.
            var gaps = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var tile in missing)
            {
                var bounds = package.TileBounds(tile.Key); var origin = Viewport.ToScreen(new(bounds.X, bounds.Y), ActualWidth, ActualHeight);
                gaps.Children.Add(new RectangleGeometry(new(origin.X, origin.Y, bounds.Width * Viewport.Zoom, bounds.Height * Viewport.Zoom)));
            }
            dc.PushClip(gaps);
            foreach (var key in fallback) if (cache.Get(key, MutedTerrain) is { } bitmap) DrawTile(key, bitmap);
            dc.Pop();
        }
        foreach (var tile in loaded) if (tile.Bitmap is { } bitmap) DrawTile(tile.Key, bitmap);
        for (var i = 0; i < terrainPushes; i++) dc.Pop();
        void DrawTile(MapTileKey key, System.Windows.Media.Imaging.BitmapSource bitmap)
        {
            var bounds = package.TileBounds(key);
            var screen = Viewport.ToScreen(new(bounds.X, bounds.Y), ActualWidth, ActualHeight);
            var zoom = Viewport.Zoom; var gutter = key.Downsample * zoom;
            // Adjacent gutters overlap. Clipping each tile separately creates anti-aliased hairlines
            // at fractional screen positions even when the source pixels align exactly.
            dc.DrawImage(bitmap,
                new(screen.X - gutter, screen.Y - gutter, bitmap.PixelWidth * gutter, bitmap.PixelHeight * gutter));
        }
        regionDrawing?.SetAccent(TrailBrush.Color);
        regionDrawing?.DrawBoundaries(dc, Viewport, ActualWidth, ActualHeight, ContextualRegions ? HoverRegions ? hoveredRegion : null : SelectedRegionId, !ContextualRegions);
        routeDrawing?.Draw(dc, Viewport, ActualWidth, ActualHeight, selectedRouteId, VisibleRouteIds, HighlightedRouteId);
        Footprints?.Draw(dc, Viewport, ActualWidth, ActualHeight, Heatmap, TrailBrush.Color);
        if (!ContextualRegions) regionDrawing?.DrawLabels(dc, Viewport, ActualWidth, ActualHeight, SelectedRegionId, dpi.PixelsPerDip);
        if (ShowCalibrationPoints)
            foreach (var point in package.Map.CheckPoints)
            {
                var p = Viewport.ToScreen(point.MeasuredPixel, ActualWidth, ActualHeight);
                var brush = point.Validation ? Brushes.LightGreen : Brushes.DeepSkyBlue;
                dc.DrawEllipse(null, new(brush, 1.5), new(p.X, p.Y), 7, 7);
                Text(dc, $"{point.Id + 1}", p.X + 9, p.Y - 8, brush, 12);
            }
        if (Marker is { } marker)
        {
            var p = Viewport.ToScreen(marker, ActualWidth, ActualHeight);
            var brush = Stale ? Brushes.Orange : Brushes.Yellow;
            dc.DrawEllipse(Brushes.Black, null, new(p.X, p.Y), 9, 9);
            dc.DrawEllipse(brush, null, new(p.X, p.Y), 5, 5);
            dc.DrawLine(new(brush, 1.5), new(p.X - 15, p.Y), new(p.X - 9, p.Y));
            dc.DrawLine(new(brush, 1.5), new(p.X + 9, p.Y), new(p.X + 15, p.Y));
            dc.DrawLine(new(brush, 1.5), new(p.X, p.Y - 15), new(p.X, p.Y - 9));
            dc.DrawLine(new(brush, 1.5), new(p.X, p.Y + 9), new(p.X, p.Y + 15));
        }
        dc.Pop();
        if (!ShowScale) return;
        var nativeSpan = 120 / Viewport.Zoom;
        var a = package.Map.PixelToWorld.Transform(0, 0); var b = package.Map.PixelToWorld.Transform(nativeSpan, 0);
        var meters = Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(190, 8, 12, 17)), null, new(12, ActualHeight - 50, 146, 40));
        dc.DrawLine(new(Brushes.White, 2), new(24, ActualHeight - 21), new(144, ActualHeight - 21));
        Text(dc, CompactScale ? (meters >= 1000 ? $"{meters / 1000:0.0} km" : $"{meters:0} m") : $"{meters:N0} m  ·  {Viewport.Zoom * dpi.DpiScaleX * 100:N0}%", 24, ActualHeight - 46, Brushes.White, 12);
    }
    private void Text(DrawingContext dc, string value, double x, double y, Brush brush, double size) =>
        dc.DrawText(new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), new(x, y));
}
