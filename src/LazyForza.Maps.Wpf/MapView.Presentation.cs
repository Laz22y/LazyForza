using System.Windows;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

public sealed partial class MapView
{
    public static readonly DependencyProperty TrailBrushProperty = DependencyProperty.Register(nameof(TrailBrush), typeof(SolidColorBrush), typeof(MapView),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(32, 184, 207)), FrameworkPropertyMetadataOptions.AffectsRender));
    public SolidColorBrush TrailBrush { get => (SolidColorBrush)GetValue(TrailBrushProperty); set => SetValue(TrailBrushProperty, value); }
    public MapDisplayBoundary? DisplayBoundary { get; private set; }
    public bool MutedTerrain { get; set; }
    public bool FeatherTerrain { get; set; }
    public double TerrainOpacity { get; set; } = 1;
    public Color BackgroundColor { get; set; } = Color.FromRgb(13, 19, 25);

    public Geometry ScreenBoundary()
    {
        if (DisplayBoundary is null) return new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
        var shape = new StreamGeometry();
        using (var context = shape.Open())
        {
            var first = Viewport.ToScreen(DisplayBoundary.Polygon[0], ActualWidth, ActualHeight);
            context.BeginFigure(new(first.X, first.Y), true, true);
            foreach (var point in DisplayBoundary.Polygon.Skip(1))
            { var p = Viewport.ToScreen(point, ActualWidth, ActualHeight); context.LineTo(new(p.X, p.Y), true, false); }
        }
        shape.Freeze(); return shape;
    }

    private int PushTerrainStyle(DrawingContext dc)
    {
        var count = 0;
        if (TerrainOpacity < 1) { dc.PushOpacity(Math.Clamp(TerrainOpacity, 0, 1)); count++; }
        if (FeatherTerrain && cache is not null)
        {
            var origin = Viewport.ToScreen(new(0, 0), ActualWidth, ActualHeight);
            var width = cache.Package.Map.Width * Viewport.Zoom; var height = cache.Package.Map.Height * Viewport.Zoom;
            var center = new Point(origin.X + width * .52, origin.Y + height * .52);
            var mask = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center,
                RadiusX = width * .5, RadiusY = height * .5,
                GradientStops = [new(Colors.White, 0), new(Colors.White, .62), new(Color.FromArgb(112, 255, 255, 255), .91), new(Colors.Transparent, 1)]
            };
            mask.Freeze(); dc.PushOpacityMask(mask); count++;
            // A close camera can place every map edge outside the panel. Keep its terrain
            // blended into the card as well; the additional mask disappears at overview.
            var close = Math.Clamp(Viewport.Zoom / Viewport.MinimumZoom - 1, 0, 1);
            if (close > 0)
            {
                var edge = Color.FromArgb((byte)Math.Round(255 * (1 - close)), 255, 255, 255);
                var horizontal = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(ActualWidth, 0),
                    GradientStops = [new(edge, 0), new(Colors.White, .12), new(Colors.White, .9), new(edge, 1)]
                };
                var vertical = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, ActualHeight),
                    GradientStops = [new(edge, 0), new(Colors.White, .14), new(Colors.White, .86), new(edge, 1)]
                };
                horizontal.Freeze(); vertical.Freeze();
                dc.PushOpacityMask(horizontal); dc.PushOpacityMask(vertical); count += 2;
            }
        }
        return count;
    }

}
