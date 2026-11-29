using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace LazyForza.Seasonal;

internal sealed class RaceLight : FrameworkElement
{
    private readonly string type;
    private readonly Color color;
    private readonly Stopwatch clock = new();
    private TimeSpan last;
    public RaceLight(string type)
    {
        this.type = type; color = (Color)ColorConverter.ConvertFromString(Visuals.RaceColor(type)); IsHitTestVisible = false;
        Loaded += (_, _) => { clock.Start(); CompositionTarget.Rendering += Frame; };
        Unloaded += (_, _) => { CompositionTarget.Rendering -= Frame; clock.Stop(); };
    }
    private void Frame(object? sender, EventArgs e)
    {
        if (!IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation) return;
        if (clock.Elapsed - last < TimeSpan.FromMilliseconds(32)) return;
        last = clock.Elapsed; InvalidateVisual();
    }
    private Color Alpha(double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), color.R, color.G, color.B);
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var w = ActualWidth; var h = ActualHeight; var t = clock.Elapsed.TotalSeconds;
        var period = type switch { "街头" => 16, "泥地" => 14, "越野" => 19, "山道" => 17, "直线" => 10, _ => 13 };
        var phase = t * Math.PI * 2 / period;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 8, 8));
        var glow = new RadialGradientBrush(Alpha(.23), Alpha(0)) { Center = new(.72 + .08 * Math.Sin(phase), .94), GradientOrigin = new(.72 + .08 * Math.Sin(phase), .94), RadiusX = .58, RadiusY = .47 };
        dc.DrawRectangle(glow, null, new(0, 0, w, h));
        for (var band = 0; band < (type is "越野" or "直线" ? 3 : 2); band++)
        {
            var path = new StreamGeometry();
            using (var context = path.Open())
            {
                for (var n = 0; n <= 72; n++)
                {
                    var x = n / 72.0; var p = new Point(x * w, Curve(x, phase, band) * h);
                    if (n == 0) context.BeginFigure(p, false, false); else context.LineTo(p, true, false);
                }
            }
            path.Freeze();
            foreach (var (width, alpha) in new[] { (32.0, .055), (16.0, .09), (7.0, .2), (1.6, .95) })
            {
                var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
                for (var n = 0; n <= 12; n++)
                {
                    var x = n / 12.0; var envelope = Math.Pow(Math.Sin(Math.PI * x), .45) * (.4 + .6 * x);
                    var flow = .4 + .6 * Math.Pow(.5 + .5 * Math.Cos(x * Math.PI * 2 - phase - band * .7), 2);
                    brush.GradientStops.Add(new(Alpha(1.25 * alpha * envelope * flow * (band == 0 ? 1 : .43)), x));
                }
                brush.Freeze(); dc.DrawGeometry(null, new Pen(brush, width), path);
            }
        }
        if (type == "泥地") for (var n = 0; n < 18; n++)
        {
            var x = (n * .618 + t / 23) % 1; var y = Curve(x, phase, 0) + .03 * Math.Sin(n * 9.3);
            dc.DrawEllipse(new SolidColorBrush(Alpha(.22 * Math.Pow(Math.Sin(Math.PI * x), 2))), null, new(x * w, y * h), .8, .6);
        }
        dc.Pop();
    }
    private double Curve(double x, double p, int band) => type switch
    {
        "街头" => .94 - .19 * x + .065 * Math.Sin(x * 5.2 - p + band * 1.5) - band * .025,
        "泥地" => 1.01 - .26 * Math.Exp(-Math.Pow((x - (.76 + .07 * Math.Sin(p * .7))) / .32, 2)) + .014 * Math.Sin(12 * x - p) + band * .03,
        "越野" => 1.01 - .19 * Math.Sin(x * 2.5 + .28 * Math.Sin(p)) + .04 * Math.Sin(x * 7 - p * .6) + band * .035,
        "山道" => .9 - .13 * Math.Sin(x * 6.4 - p * .55) + .025 * Math.Sin(x * 13 + p * .7) + band * .035,
        "直线" => .85 + band * .055 - .035 * x + .009 * Math.Sin(x * 2 - p),
        _ => .99 - .32 * x * x + .02 * Math.Sin(x * 4 - p) + band * .035 * (.5 + x)
    };
}
