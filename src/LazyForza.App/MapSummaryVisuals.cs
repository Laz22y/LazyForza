using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using LazyForza.Storage;

namespace LazyForza.App;

internal static class MapSummaryVisuals
{
    private static readonly SolidColorBrush DefaultAccent = (SolidColorBrush)Frozen("#20B8CF");
    private static readonly AccentState ColorState = new() { Color = (Application.Current?.TryFindResource("AccentBrush") as SolidColorBrush ?? DefaultAccent).Color };
    private static readonly AccentPalette Palette = new(ColorState);
    static MapSummaryVisuals() => AppAccentColors.Changed += color => ColorState.Color = color;
    internal static SolidColorBrush Accent => Palette.Accent;
    internal static readonly Brush Ink = Frozen("#F3F4F5");
    internal static readonly Brush Muted = Frozen("#B5BEC7");
    internal static readonly Brush Empty = Frozen("#66727E");
    internal static readonly Brush Line = Frozen("#30414D");
    internal static readonly Brush Surface = new LinearGradientBrush(Color.FromRgb(16, 23, 29), Color.FromRgb(13, 18, 23), 90);
    internal static Brush Bar => Palette.Bar;
    internal static Brush Selection => Palette.Selection;
    internal static Brush Soft => Palette.Soft;
    internal static Brush DimAccent => Palette.Dim;
    internal static Brush Tint(double opacity) => BoundTint(ColorState, opacity);
    private sealed class AccentState : DependencyObject
    {
        internal static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(Color), typeof(AccentState));
        public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    }
    private static SolidColorBrush BoundTint(AccentState source, double opacity)
    {
        var brush = new SolidColorBrush { Opacity = opacity };
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding(nameof(SolidColorBrush.Color)) { Source = source });
        return brush;
    }
    private sealed class AccentPalette
    {
        internal SolidColorBrush Accent { get; }
        internal Brush Bar { get; }
        internal Brush Selection { get; }
        internal Brush Soft { get; }
        internal Brush Dim { get; }
        internal AccentPalette(AccentState source)
        {
            Accent = BoundTint(source, 1);
            Bar = Gradient(1.08, .82, false); Selection = Gradient(.80, .60, true);
            Soft = BoundTint(source, .14); Dim = BoundTint(source, .35);
            Brush Gradient(double start, double end, bool readable)
            {
                var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
                foreach (var (factor, offset) in new[] { (start, 0d), (end, 1d) })
                {
                    var stop = new GradientStop { Offset = offset };
                    BindingOperations.SetBinding(stop, GradientStop.ColorProperty, new Binding(nameof(SolidColorBrush.Color)) { Source = source, Converter = new AccentTone(factor, readable) });
                    brush.GradientStops.Add(stop);
                }
                return brush;
            }
        }
    }
    private sealed class AccentTone(double factor, bool readable) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var color = (Color)value; var scale = factor;
            Color Result() => Color.FromRgb((byte)Math.Min(255, Math.Round(color.R * scale)), (byte)Math.Min(255, Math.Round(color.G * scale)), (byte)Math.Min(255, Math.Round(color.B * scale)));
            var result = Result();
            while (readable && .2126 * Linear(result.R) + .7152 * Linear(result.G) + .0722 * Linear(result.B) > .16) { scale *= .95; result = Result(); }
            return result;
            static double Linear(byte channel) { var v = channel / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
    internal static string T(string zh, string en) => MapText.T(zh, en);
    private static Brush Frozen(string color) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush; }

    internal static TextBlock Label(string value, double size = 14, bool bold = false, Brush? color = null) => new()
    {
        Text = value, FontFamily = new("Microsoft YaHei UI"), FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = color ?? Ink,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        Padding = new(0, 2, 0, 2), LineStackingStrategy = LineStackingStrategy.MaxHeight
    };

    internal static Border Card(UIElement content) => new()
    {
        Background = Surface, BorderBrush = Line, BorderThickness = new(1), CornerRadius = new(7), Child = content,
        SnapsToDevicePixels = true
    };

    internal static FrameworkElement Icon(string kind, double width = 30)
    {
        var data = kind switch
        {
            "distance" => "M9,27 C2,25 2,18 6,16 C10,14 14,17 13,21 C12,24 8,24 7,21 M9,27 C21,34 31,23 27,13 M27,13 C24,9 21,6 23,3 C25,-1 31,-1 33,3 C35,7 29,12 27,13 M28,3 A2,2 0 1 0 28,7 A2,2 0 1 0 28,3 M8,18 A2,2 0 1 0 8,22 A2,2 0 1 0 8,18",
            "time" => "M13,1 L21,1 M17,1 L17,5 M27,5 L30,8 M28,7 L26,9 M30,20 A13,13 0 1 1 4,20 A13,13 0 1 1 30,20 M17,11 L17,20 L22,23",
            "calendar" => "M5,7 L29,7 Q32,7 32,10 L32,30 Q32,33 29,33 L5,33 Q2,33 2,30 L2,10 Q2,7 5,7 M2,14 L32,14 M9,2 L9,10 M25,2 L25,10",
            "speed" => "M4,28 A17,17 0 1 1 32,28 M18,7 L18,11 M7,13 L10,16 M29,13 L26,16 M18,24 L27,12 M21,24 A3,3 0 1 1 15,24 A3,3 0 1 1 21,24 M11,31 L25,31",
            "mountain" => "M1,29 L13,8 L20,19 L25,12 L35,29 Z M8,17 L13,19 L16,14 M25,3 L25,8 M22,6 L25,3 L28,6",
            "streak" => "M20,1 C22,12 11,11 13,22 C7,21 7,16 8,12 C-2,24 6,35 17,34 C32,32 34,19 27,12 C27,20 22,21 22,17 C25,9 23,4 20,1 Z",
            "region" => "M2,9 L12,4 L24,9 L34,4 L34,29 L24,34 L12,29 L2,34 Z M12,4 L12,29 M24,9 L24,34",
            "car" => "M3,22 L7,17 L21,14 L31,6 Q34,4 39,4 L58,4 L69,12 L82,17 L86,23 L86,28 L78,29 M65,29 L24,29 M11,29 L3,28 Z M23,14 L66,14 L56,7 L37,7 Z M24,27 A6,6 0 1 1 12,27 A6,6 0 1 1 24,27 M78,27 A6,6 0 1 1 66,27 A6,6 0 1 1 78,27",
            "previous" => "M14,2 L6,10 L14,18",
            "next" => "M6,2 L14,10 L6,18",
            "down" => "M2,5 L10,13 L18,5",
            "arrow" => "M3,15 L15,3 M6,3 L15,3 L15,12",
            "play" => "M4,2 L17,10 L4,18 Z",
            "pause" => "M4,2 L7,2 L7,18 L4,18 Z M13,2 L16,2 L16,18 L13,18 Z",
            _ => "M2,2 L26,2 L26,26 L2,26 Z"
        };
        return new Path { Data = Geometry.Parse(data), Stroke = Ink, StrokeThickness = kind == "car" ? 1.5 : 1.6,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.Uniform, Width = width, Height = kind == "car" ? width * .42 : width,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    internal static Button Action(string name, Action action, UIElement? content = null, bool plain = false)
    {
        var button = new Button { Content = content ?? Label(name), Style = (Style)Application.Current.FindResource("MapSummaryButton"),
            Padding = new(12, 6, 12, 6), Height = 36, MinHeight = 0, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (plain) { button.Background = Brushes.Transparent; button.BorderThickness = new(0); button.Foreground = Accent; }
        AutomationProperties.SetName(button, name); button.Click += (_, _) => action(); return button;
    }

    internal static TextBlock Number(string value, string unit, double size = 32)
    {
        var label = Label("", size, true); label.FontFamily = new("Segoe UI");
        label.Inlines.Add(new Run(value) { FontWeight = FontWeights.SemiBold });
        label.Inlines.Add(new Run(" " + unit) { FontSize = 18, FontWeight = FontWeights.Normal, FontFamily = new("Microsoft YaHei UI") });
        return label;
    }
    internal static TextBlock Duration(double seconds, double size = 32)
    {
        var minutes = (int)Math.Floor(seconds / 60); var hours = minutes / 60;
        if (minutes == 0) return Number(((int)seconds).ToString(CultureInfo.InvariantCulture), T("秒", "s"), size);
        if (hours == 0) return Number(minutes.ToString(CultureInfo.InvariantCulture), T("分", "min"), size);
        var value = Number(hours.ToString(CultureInfo.InvariantCulture), T("小时", "h"), size);
        if (minutes % 60 > 0)
        {
            value.Inlines.Add(new Run(" " + (minutes % 60).ToString(CultureInfo.InvariantCulture)) { FontSize = size, FontWeight = FontWeights.SemiBold });
            value.Inlines.Add(new Run(T(" 分", " min")) { FontSize = 18, FontWeight = FontWeights.Normal, FontFamily = new("Microsoft YaHei UI") });
        }
        return value;
    }
    internal static string Kilometers(double meters) => (meters / 1000).ToString(meters >= 1_000_000 ? "N0" : "0.#", CultureInfo.InvariantCulture);
    internal static string Vehicle(int ordinal) => VehicleNameCatalog.TryGetName(ordinal) ?? T($"车辆 {ordinal}", $"Car {ordinal}");
}
