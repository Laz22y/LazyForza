using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LazyForza.Seasonal;

internal static class Visuals
{
    public static SolidColorBrush Brush(string hex) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); return brush; }
    public static readonly Brush White = Brush("#F0F3F5"), Muted = Brush("#BCC7D1"), Cyan = Brush("#02DEEA");
    public static readonly FontFamily UiFont = new("Microsoft YaHei UI");
    public static TextBlock TargetText(string value)
    {
        var text = Text("", 23, bold: true); SetTargetText(text, value); return text;
    }
    public static void SetTargetText(TextBlock text, string value)
    {
        var split = value.LastIndexOf(' ');
        if (split < 0 || value[(split + 1)..] is not ("km/h" or "mph" or "m" or "ft" or "km" or "mi")) { text.Text = value; return; }
        text.Text = value[..split];
        text.Inlines.Add(new System.Windows.Documents.Run(" " + value[(split + 1)..]) { FontSize = 15, FontWeight = FontWeights.Normal, Foreground = Muted });
    }
    public static TextBlock Text(string text, double size = 16, Brush? ink = null, bool bold = false) => new() { Text = text, FontFamily = UiFont, FontSize = size, Foreground = ink ?? White, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Padding = new(0, 1, 1, 1) };
    public static StackPanel Row(params UIElement[] children) { var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; foreach (var c in children) p.Children.Add(c); return p; }
    public static void At(Canvas canvas, FrameworkElement child, double x, double y, double width, double height) { child.Width = width; child.Height = height; Canvas.SetLeft(child, x); Canvas.SetTop(child, y); canvas.Children.Add(child); }
    public static string RaceColor(string type) => type switch { "街头" => "#B52DAE", "泥地" => "#FF5B01", "越野" => "#199149", "山道" => "#12D8D3", "直线" => "#E51F79", _ => "#0397FC" };
    public static FrameworkElement Icon(string key, double size = 24, Brush? ink = null)
    {
        var data = key switch
        {
            "trophy" => "M7,3 L17,3 L17,10 C17,17 7,17 7,10 Z M7,5 L3,5 L3,9 Q3,13 8,13 M17,5 L21,5 L21,9 Q21,13 16,13 M12,15 L12,21 M7,21 L17,21",
            "car" => "M2,15 L2,11 L6,9 L9,5 L16,5 L20,10 L23,11 L23,16 L20,16 M16,16 L8,16 M4,16 L2,16 M8,16 A2,2 0 1 1 4,16 A2,2 0 1 1 8,16 M20,16 A2,2 0 1 1 16,16 A2,2 0 1 1 20,16",
            "shirt" => "M8,3 L4,5 L1,10 L5,12 L7,9 L7,22 L18,22 L18,9 L20,12 L24,10 L21,5 L17,3 Q12,9 8,3 Z",
            "horn" => "M2,10 L10,10 L20,5 L20,19 L10,14 L2,14 Z M8,14 L8,21 L12,21 L11,15 M23,9 L25,8 M23,13 L26,13 M23,17 L25,18",
            "badge" => "M12,2 L22,6 L21,18 L12,23 L3,18 L2,6 Z M12,6 L14,11 L19,11 L15,14 L16,19 L12,16 L8,19 L9,14 L5,11 L10,11 Z",
            "wheel" => "M12,2 A10,10 0 1 1 11.99,2 M12,2 L12,22 M2,12 L22,12 M5,5 L19,19 M5,19 L19,5",
            "emote" => "M14,2 A2,2 0 1 1 13.99,2 M12,7 L10,14 L6,20 M10,14 L17,21 M12,8 L20,7 L23,3 M12,8 L5,10 L2,7",
            "clock" => "M12,2 A10,10 0 1 1 11.99,2 M12,5 L12,12 L17,14",
            "timer" => "M12,5 A8,8 0 1 1 11.99,5 M8,1 L16,1 M12,1 L12,5 M12,8 L12,13 L15,15 M19,4 L21,6",
            "gauge" => "M3,19 A10,10 0 1 1 21,19 M12,15 L18,7 M5,10 L7,11 M11,5 L11,7 M19,12 L21,11",
            "calendar" => "M3,5 L21,5 L21,22 L3,22 Z M3,10 L21,10 M7,2 L7,7 M17,2 L17,7 M8,14 L12,17 L8,20",
            "target" => "M20,9 A9,9 0 1 1 15,3 M17,10 A5,5 0 1 1 12,7 M12,12 L22,2 M18,2 L22,2 L22,6",
            "star" => "M12,2 L15,9 L23,10 L17,15 L19,23 L12,19 L5,23 L7,15 L1,10 L9,9 Z",
            "leaf" => "M3,20 C1,5 14,4 23,2 C22,15 18,23 6,21 M2,24 L18,8",
            "sun" => "M12,6 A6,6 0 1 1 11.99,6 M12,0 L12,3 M12,21 L12,24 M0,12 L3,12 M21,12 L24,12 M3.5,3.5 L5.6,5.6 M18.4,18.4 L20.5,20.5 M3.5,20.5 L5.6,18.4 M18.4,5.6 L20.5,3.5",
            "maple" => "M12,1 L15,6 L18,4 L17,10 L23,8 L21,13 L24,15 L16,18 L17,21 L12,20 L7,21 L8,18 L0,15 L3,13 L1,8 L7,10 L6,4 L9,6 Z M12,8 L12,25 M7,13 L12,17 L17,13",
            "snow" => "M12,1 L12,23 M2.5,6.5 L21.5,17.5 M2.5,17.5 L21.5,6.5 M8.5,3 L12,6 L15.5,3 M8.5,21 L12,18 L15.5,21 M3,10.5 L6.8,9 L6,5 M18,19 L17.2,15 L21,13.5 M3,13.5 L6.8,15 L6,19 M18,5 L17.2,9 L21,10.5",
            "layers" => "M2,8 L12,2 L22,8 L12,14 Z M2,12 L12,18 L22,12 M2,16 L12,22 L22,16",
            "game" => "M7,6 L17,6 Q22,6 24,19 Q23,23 19,20 L16,17 L8,17 L4,21 Q0,23 1,17 Q3,6 7,6 Z M7,9 L7,15 M4,12 L10,12 M16,11 L17,11 M20,14 L21,14",
            "camera" => "M3,6 L8,6 L10,3 L17,3 L19,6 L23,6 L23,22 L2,22 L2,6 Z M17,14 A5,5 0 1 1 7,14 A5,5 0 1 1 17,14",
            "box" => "M2,7 L12,2 L22,7 L22,19 L12,24 L2,19 Z M2,7 L12,12 L22,7 M12,12 L12,24 M7,4 L17,9",
            "lock" => "M7,10 L7,6 A5,5 0 1 1 17,6 L17,10 M4,10 L20,10 L20,23 L4,23 Z M12,14 L12,19",
            "sand" => "M4,2 L20,2 M5,2 Q4,7 12,12 Q4,17 5,22 M19,2 Q20,7 12,12 Q20,17 19,22 M4,22 L20,22",
            "flag" => "M3,23 L3,2 L21,2 L21,14 L3,14 M9,2 L9,14 M15,2 L15,14 M3,8 L21,8",
            "settings" => "M5,2 L5,22 M12,2 L12,22 M20,2 L20,22 M2,7 L8,7 M9,17 L15,17 M17,11 L23,11",
            "play" => "M4,2 L22,12 L4,22 Z",
            _ => "M12,2 A10,10 0 1 1 11.99,2 M12,7 L12,8 M12,11 L12,18"
        };
        if (key == "cr") return new Border { Width = size, Height = size, CornerRadius = new(size), BorderBrush = ink ?? White, BorderThickness = new(1.4), Child = new TextBlock { Text = "CR", FontFamily = new("Segoe UI"), FontSize = size * .36, FontWeight = FontWeights.SemiBold, Foreground = ink ?? White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var geometry = Geometry.Parse(data);
        var bounds = geometry.GetRenderBounds(new Pen(Brushes.White, 1.45));
        var square = Math.Max(bounds.Width, bounds.Height) + 3;
        var canvas = new Canvas { Width = square, Height = square };
        var path = new Path { Data = geometry, Stroke = ink ?? White, StrokeThickness = 1.45, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Canvas.SetLeft(path, (square - bounds.Width) / 2 - bounds.Left); Canvas.SetTop(path, (square - bounds.Height) / 2 - bounds.Top); canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Stretch = Stretch.Uniform, Child = canvas };
    }
    public static string RewardIcon(SeasonalEvent e) => e.RewardKind;
    public static Grid Reward(string icon, string label, double size = 16)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center, ToolTip = label };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var i = Icon(icon, size + 7); i.Margin = new(0, 0, 10, 0); grid.Children.Add(i);
        var text = Text(label, size); Grid.SetColumn(text, 1); grid.Children.Add(text); return grid;
    }
    public static PreviewCard Panel(UIElement child, string? edge = null, Thickness? padding = null) => new(child, edge, padding);
    public static Button Button(object label, Action click)
    {
        var button = new Button { Content = label, Padding = new(12, 5, 12, 5), MinHeight = 0, FontSize = 15, Cursor = Cursors.Hand, Foreground = White, Background = Brush("#152833"), BorderBrush = Brush("#314958"), BorderThickness = new(1) };
        button.Click += (_, _) => click(); return button;
    }
    public static void Flat(Button button, double radius = 6)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Control.Background)) { RelativeSource = new(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter); template.VisualTree = border; button.Template = template;
    }
    public static void Enter(UIElement element, int delay = 0)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var transform = new TranslateTransform(0, 12);
        element.RenderTransform = new TransformGroup { Children = { element.RenderTransform, transform } };
        element.Opacity = 0;
        var animation = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        transform.BeginAnimation(TranslateTransform.YProperty, animation);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)) { BeginTime = TimeSpan.FromMilliseconds(delay) });
    }
}

internal sealed class MotionSlot : ContentRegion
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Func<int, UIElement> factory;
    private int count;
    private readonly HashSet<object> pauseOwners = [];
    private double elapsed;
    private int requestedIndex;
    public int Index { get; private set; }
    public UIElement? PauseTarget { get; set; }
    public bool PauseAtCard { get; set; }
    public bool AutoRotate { get; private set; }
    internal double Elapsed => elapsed;
    public event Action<int>? Changed;
    public MotionSlot(int count, Func<int, UIElement> factory, int selected = 0, bool autoRotate = true)
    {
        this.count = count; this.factory = factory; AutoRotate = autoRotate; Index = requestedIndex = selected; ClipToBounds = true;
        Show(factory(Index));
        timer.Tick += (_, _) => AdvanceRotation(timer.Interval);
        Loaded += (_, _) =>
        {
            if (PauseAtCard) for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
                if (parent is PreviewCard card) { PauseTarget = card; break; }
            if (AutoRotate && count > 1) timer.Start();
        };
        Unloaded += (_, _) => timer.Stop();
    }
    public void Hold(object owner, bool active)
    {
        if (active) pauseOwners.Add(owner);
        else pauseOwners.Remove(owner);
    }
    internal void AdvanceRotation(TimeSpan duration)
    {
        if (!AutoRotate || count < 2 || !IsLoaded || IsChanging || pauseOwners.Count > 0 || IsMouseOver || IsKeyboardFocusWithin || PauseTarget?.IsMouseOver == true || PauseTarget?.IsKeyboardFocusWithin == true || !SystemParameters.ClientAreaAnimation) return;
        elapsed += Math.Max(0, duration.TotalSeconds);
        if (elapsed >= 7) Select((Index + 1) % count);
    }
    public void Select(int index)
    {
        if (index < 0 || index >= count || index == requestedIndex) return;
        elapsed = 0; requestedIndex = index;
        Show(factory(index), () => { Index = index; Changed?.Invoke(Index); });
    }
    internal void Adopt(MotionSlot next)
    {
        timer.Stop(); factory = next.factory; count = next.count; AutoRotate = next.AutoRotate; elapsed = 0; requestedIndex = next.requestedIndex;
        Show(next.TakeContent(), () => { Index = next.Index; Changed?.Invoke(Index); });
        if (IsLoaded && AutoRotate && count > 1) timer.Start();
    }
}
