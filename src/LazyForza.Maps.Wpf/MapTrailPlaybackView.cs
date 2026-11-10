using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Data;
using SkiaSharp;

namespace LazyForza.Maps.Wpf;

/// <summary>Bounded raster layers keep dense trail compositing independent of WPF's vector tessellator.</summary>
public sealed class MapTrailPlaybackView : FrameworkElement, IDisposable
{
    public static readonly DependencyProperty TrailBrushProperty = MapView.TrailBrushProperty.AddOwner(typeof(MapTrailPlaybackView),
        new FrameworkPropertyMetadata(MapView.TrailBrushProperty.DefaultMetadata.DefaultValue, FrameworkPropertyMetadataOptions.AffectsRender));
    public SolidColorBrush TrailBrush { get => (SolidColorBrush)GetValue(TrailBrushProperty); set => SetValue(TrailBrushProperty, value); }
    private Color? rasterInk;
    private readonly MapView map;
    private MapTrailTimeline? timeline;
    private MapTrailCamera? camera;
    private readonly Stopwatch stopwatch = new();
    private TimeSpan lastFrame;
    private MapPlaybackClock clock = new(TimeSpan.FromSeconds(2.2));
    private TimeSpan? durationOverride;
    private bool subscribed, replay;
    private int? selected;
    private Window? window;
    private Trail[] trails = [];
    private Trail[] closeTrails = [], overviewTrails = [];
    private SKBitmap? backdrop, settled, frame;
    private WriteableBitmap? bitmap;
    private MapCameraFrame? rasterCamera;
    private int? rasterSelection;
    private double rasterProgress = -1, rasterScaleX, rasterScaleY;
    public bool IsPlaying => clock.IsPlaying;
    public bool HasPlayback => replay && clock.Progress < 1;
    public double Progress => clock.Progress;
    public TimeSpan PlaybackDuration => clock.Duration;
    public int? SelectedBucket => selected;
    public int? PlayingBucket => replay ? selected ?? timeline?.BucketAt(TimelineProgress) : null;
    public MapTrailTimeline? Timeline => timeline;
    public double LastRenderMilliseconds { get; private set; }
    public long RenderRevision { get; private set; }
    public int RenderedVertexCount => trails.Sum(t => t.Stroke.Vertices.Count);
    public event Action? StateChanged;
    public event Action? ProgressChanged;
    public double TimelineProgress
    {
        get
        {
            if (timeline is null || selected is null) return clock.Progress;
            var matches = timeline.Strokes.Where(s => s.Bucket == selected).ToArray();
            if (matches.Length == 0) return clock.Progress;
            var start = matches.Min(s => s.Start); var end = matches.Max(s => s.Start + s.Duration);
            return (start + (end - start) * clock.Progress) / timeline.End;
        }
    }
    private sealed class Trail(MapTrailTimeline.Stroke stroke) : IDisposable
    {
        public MapTrailTimeline.Stroke Stroke { get; } = stroke;
        public SKPath Complete { get; } = Path(stroke, 0, stroke.Vertices.Count - 1, double.PositiveInfinity);
        public bool Settled { get; set; }
        public (int From, int To, SKPath Path)[] Chunks { get; } = Enumerable.Range(0, (stroke.Vertices.Count - 2) / 128 + 1)
            .Select(i => (From: i * 128, To: Math.Min((i + 1) * 128, stroke.Vertices.Count - 1)))
            .Select(c => (c.From, c.To, Path(stroke, c.From, c.To, double.PositiveInfinity))).ToArray();
        public void Dispose() { Complete.Dispose(); foreach (var chunk in Chunks) chunk.Path.Dispose(); }
    }
    public MapTrailPlaybackView(MapView map)
    {
        this.map = map; ClipToBounds = true; IsHitTestVisible = false;
        SetBinding(TrailBrushProperty, new Binding(nameof(MapView.TrailBrush)) { Source = map });
        map.ViewChanged += OnViewChanged;
        SizeChanged += (_, _) => InvalidateVisual();
        Loaded += (_, _) => { window = Window.GetWindow(this); if (window is not null) window.StateChanged += OnWindowStateChanged; };
        Unloaded += (_, _) => { Pause(); ReleaseRaster(); if (window is not null) window.StateChanged -= OnWindowStateChanged; window = null; };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Pause(); };
    }
    private void OnViewChanged() => InvalidateVisual();
    private void OnWindowStateChanged(object? sender, EventArgs args) { if (window?.WindowState == WindowState.Minimized) Pause(); }
    public void SetTimeline(MapTrailTimeline? value, double? seconds = null)
    {
        StopFrames(); timeline = value; camera = null; replay = false; selected = null;
        durationOverride = seconds is { } duration ? TimeSpan.FromSeconds(duration) : null;
        ResetClock();
        ReleaseTrails();
        trails = value?.Strokes.Select(s => new Trail(s)).ToArray() ?? [];
        ReleaseRaster(); InvalidateVisual(); StateChanged?.Invoke();
    }
    public void SetCamera(MapTrailCamera value)
    {
        if (timeline is not null && (camera is null || camera.Start.Zoom != value.Start.Zoom || camera.End.Zoom != value.End.Zoom))
        {
            ReleaseTrails();
            closeTrails = Reduce(value.Start.Zoom);
            overviewTrails = Reduce(value.End.Zoom);
            trails = overviewTrails; ReleaseRaster();
        }
        camera = value; ApplyCamera();
        Trail[] Reduce(double zoom) => timeline!.Strokes.Select(s => new Trail(s with
        { Vertices = MapTrailSimplifier.Reduce(s.Vertices, .3 / zoom) })).ToArray();
    }
    private void ApplyCamera()
    {
        if (camera is not null) map.SetView(replay && SystemParameters.ClientAreaAnimation ? camera.At(clock.Elapsed) : camera.End);
    }
    public void SelectBucket(int? bucket)
    { StopFrames(); replay = false; selected = bucket; ResetClock(); ApplyCamera(); InvalidateVisual(); StateChanged?.Invoke(); }
    private void ResetClock() => clock = new(durationOverride ?? timeline?.PlaybackDuration(selected) ?? TimeSpan.FromSeconds(2.2));
    public void Toggle()
    {
        if (clock.IsPlaying) { Pause(); return; }
        if (timeline?.Strokes.Count is not > 0) return;
        if (!replay) clock.Reset();
        replay = true; clock.Play(); stopwatch.Restart(); lastFrame = TimeSpan.Zero; ApplyCamera();
        if (!subscribed) { CompositionTarget.Rendering += RenderFrame; subscribed = true; }
        InvalidateVisual(); StateChanged?.Invoke();
    }
    public void PlayFromStart(int? bucket = null)
    { StopFrames(); replay = false; selected = bucket; ResetClock(); Toggle(); }
    public void Pause()
    {
        if (!clock.IsPlaying) { StopFrames(); return; }
        clock.Pause(); StopFrames(); StateChanged?.Invoke();
    }
    private void StopFrames()
    {
        if (subscribed) { CompositionTarget.Rendering -= RenderFrame; subscribed = false; }
        stopwatch.Stop();
    }
    private void RenderFrame(object? sender, EventArgs args)
    {
        var now = stopwatch.Elapsed;
        clock.Advance(now - lastFrame); lastFrame = now;
        ApplyCamera(); InvalidateVisual(); ProgressChanged?.Invoke();
        if (!clock.IsPlaying) { StopFrames(); replay = false; StateChanged?.Invoke(); }
    }
    public void Seek(double progress)
    { StopFrames(); if (selected is not null) { selected = null; ResetClock(); } clock.Seek(progress); replay = progress < 1; ApplyCamera(); InvalidateVisual(); ProgressChanged?.Invoke(); StateChanged?.Invoke(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (timeline is null || ActualWidth < 1 || ActualHeight < 1) return;
        var started = Stopwatch.GetTimestamp();
        if (camera is not null)
        {
            var desired = replay && clock.Elapsed < MapTrailCamera.Duration && SystemParameters.ClientAreaAnimation ? closeTrails : overviewTrails;
            if (!ReferenceEquals(trails, desired)) { trails = desired; ReleaseRaster(); }
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        // Three viewport-sized buffers, never native-map-sized surfaces. Cap very large/DPI windows.
        var scale = Math.Min(1, 4096 / Math.Max(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY));
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX * scale));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY * scale));
        if (frame is null || frame.Width != width || frame.Height != height)
        {
            ReleaseRaster();
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            backdrop = new(info); settled = new(info); frame = new(info);
            bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32, null);
        }
        var zoom = map.Viewport.Zoom; var view = new MapCameraFrame(map.Viewport.Center, zoom);
        var scaleChanged = rasterScaleX != width / ActualWidth || rasterScaleY != height / ActualHeight;
        rasterScaleX = width / ActualWidth; rasterScaleY = height / ActualHeight;
        var progress = replay ? TimelineProgress : 1;
        var accent = TrailBrush.Color;
        var cameraChanged = rasterCamera != view || scaleChanged || rasterInk != accent;
        var reset = cameraChanged || rasterSelection != selected || progress < rasterProgress;
        using var ghost = Paint(new(accent.R, accent.G, accent.B, 28), .65 / zoom);
        using var ink = Paint(new(accent.R, accent.G, accent.B), 1.05 / zoom);
        using var halo = Paint(new(accent.R, accent.G, accent.B, 71), 4.4 / zoom);
        if (cameraChanged)
        {
            using var background = new SKCanvas(backdrop!); background.Clear(SKColors.Transparent); Transform(background);
            foreach (var trail in trails) background.DrawPath(trail.Complete, ghost);
        }
        using (var completed = new SKCanvas(settled!))
        {
            if (reset) { completed.Clear(SKColors.Transparent); foreach (var trail in trails) trail.Settled = false; }
            Transform(completed); SetAlpha(.4);
            foreach (var trail in trails)
            {
                if (trail.Settled || selected is { } bucket && trail.Stroke.Bucket != bucket) continue;
                if (replay && SystemParameters.ClientAreaAnimation && timeline.Frame(trail.Stroke, progress).Fraction < 1) continue;
                Draw(completed, trail.Complete); trail.Settled = true;
            }
        }
        using (var canvas = new SKCanvas(frame))
        {
            canvas.Clear(SKColors.Transparent); canvas.DrawBitmap(backdrop!, 0, 0); canvas.DrawBitmap(settled!, 0, 0); Transform(canvas);
            for (var i = 0; i < trails.Length; i++)
            {
                var trail = trails[i]; var stroke = trail.Stroke;
                if (trail.Settled || selected is { } bucket && stroke.Bucket != bucket) continue;
                var state = timeline.Frame(stroke, progress); if (state.Fraction <= 0) continue;
                SetAlpha(.4 + .44 * state.Highlight); var target = stroke.Length * state.Fraction;
                foreach (var chunk in trail.Chunks)
                {
                    if (stroke.Vertices[chunk.From].Distance >= target) break;
                    if (stroke.Vertices[chunk.To].Distance <= target) Draw(canvas, chunk.Path);
                    else { using var tip = Path(stroke, chunk.From, chunk.To, target); Draw(canvas, tip); break; }
                }
                if (i % 5 == 0 && state.Highlight > .01)
                {
                    var tip = PointAlong(stroke, state.Fraction);
                    using var head = new SKPaint { IsAntialias = true, Color = new((byte)(220 + accent.R * .13), (byte)(220 + accent.G * .13), (byte)(220 + accent.B * .13), (byte)Math.Round(255 * state.Highlight * .9)) };
                    canvas.DrawCircle((float)tip.X, (float)tip.Y, (float)(1.6 / zoom), head);
                }
            }
        }
        rasterCamera = view; rasterSelection = selected; rasterProgress = progress; rasterInk = accent;
        bitmap!.WritePixels(new(0, 0, width, height), frame.GetPixels(), frame.ByteCount, frame.RowBytes);
        dc.PushClip(map.ScreenBoundary()); dc.DrawImage(bitmap, new(0, 0, ActualWidth, ActualHeight)); dc.Pop();
        LastRenderMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        RenderRevision++;
        void Draw(SKCanvas target, SKPath path) { target.DrawPath(path, halo); target.DrawPath(path, ink); }
        void SetAlpha(double opacity) { ink.Color = new(accent.R, accent.G, accent.B, (byte)Math.Round(255 * opacity)); halo.Color = new(accent.R, accent.G, accent.B, (byte)Math.Round(71 * opacity)); }
    }
    private void Transform(SKCanvas canvas)
    {
        var zoom = map.Viewport.Zoom;
        canvas.Translate((float)((ActualWidth / 2 - map.Viewport.Center.X * zoom) * rasterScaleX), (float)((ActualHeight / 2 - map.Viewport.Center.Y * zoom) * rasterScaleY));
        canvas.Scale((float)(zoom * rasterScaleX), (float)(zoom * rasterScaleY));
    }
    private static SKPaint Paint(SKColor color, double width) => new() { Color = color, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private static SKPath Path(MapTrailTimeline.Stroke stroke, int from, int to, double target)
    {
        var path = new SKPath(); var first = stroke.Vertices[from].Point; path.MoveTo((float)first.X, (float)first.Y);
        for (var i = from + 1; i <= to; i++)
        {
            var vertex = stroke.Vertices[i];
            if (vertex.Distance > target)
            {
                var previous = stroke.Vertices[i - 1]; var t = (target - previous.Distance) / (vertex.Distance - previous.Distance);
                path.LineTo((float)(previous.Point.X + (vertex.Point.X - previous.Point.X) * t), (float)(previous.Point.Y + (vertex.Point.Y - previous.Point.Y) * t)); break;
            }
            if (vertex.StartsFigure) path.MoveTo((float)vertex.Point.X, (float)vertex.Point.Y);
            else path.LineTo((float)vertex.Point.X, (float)vertex.Point.Y);
        }
        return path;
    }
    private static MapPoint PointAlong(MapTrailTimeline.Stroke stroke, double fraction)
    {
        var target = stroke.Length * fraction; var low = 0; var high = stroke.Vertices.Count - 1;
        while (low < high) { var mid = (low + high) / 2; if (stroke.Vertices[mid].Distance < target) low = mid + 1; else high = mid; }
        var point = stroke.Vertices[low]; if (low == 0 || point.StartsFigure) return point.Point;
        var previous = stroke.Vertices[low - 1]; var t = (target - previous.Distance) / Math.Max(.0001, point.Distance - previous.Distance);
        return new(previous.Point.X + (point.Point.X - previous.Point.X) * t, previous.Point.Y + (point.Point.Y - previous.Point.Y) * t);
    }
    private void ReleaseRaster()
    {
        backdrop?.Dispose(); settled?.Dispose(); frame?.Dispose(); backdrop = settled = frame = null; bitmap = null;
        rasterCamera = null; rasterProgress = -1;
    }
    public void Dispose()
    {
        StopFrames(); map.ViewChanged -= OnViewChanged;
        if (window is not null) window.StateChanged -= OnWindowStateChanged;
        ReleaseTrails(); ReleaseRaster();
    }
    private void ReleaseTrails()
    {
        foreach (var trail in trails.Concat(closeTrails).Concat(overviewTrails).Distinct()) trail.Dispose();
        trails = closeTrails = overviewTrails = [];
    }
}
