using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

internal sealed class RoutePreviewButton : Button
{
    private readonly Popup popup;
    private readonly FrameworkElement card;
    private readonly Border surface;
    private readonly Border hoverArea;
    private readonly TranslateTransform surfaceOffset = new();
    private readonly RotateTransform arrowRotation = new();
    private readonly SolidColorBrush buttonBackground;
    private readonly Color restingColor;
    private readonly Color activeColor;
    private readonly HashSet<MotionSlot> heldSlots = [];
    private readonly DispatcherTimer openDelay = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer closeDelay = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private Window? owner;
    private bool keyboardOpen;
    private bool closing;
    private int transition;
    private double entranceOffset = -6;
    private static WeakReference<RoutePreviewButton>? active;

    internal FrameworkElement PopupContent => hoverArea;

    public RoutePreviewButton(SeasonalEvent race, FrameworkElement card, bool english)
    {
        this.card = card;
        var accent = Visuals.Brush(RaceColor(race.RaceType));
        restingColor = Color.FromArgb(20, accent.Color.R, accent.Color.G, accent.Color.B);
        activeColor = Color.FromArgb(65, accent.Color.R, accent.Color.G, accent.Color.B);
        buttonBackground = new(restingColor); Background = buttonBackground;
        MinHeight = 0; Height = 28; Width = 84; Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Center;
        FontFamily = UiFont;
        var routeCount = english ? $"{race.Routes.Length} routes" : $"{race.Routes.Length}条路线";
        var label = Text(routeCount, 13, Muted);
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L3.5,3.5 L7,0"), Stroke = Muted, StrokeThickness = 1.3,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 0, 0, 0),
            RenderTransform = arrowRotation, RenderTransformOrigin = new(.5, .5)
        };
        Content = Row(label, arrow);
        Flat(this);
        AutomationProperties.SetName(this, $"{race.Name} · {routeCount}");

        surface = CreateSurface(race, accent);
        surface.RenderTransform = surfaceOffset;
        // Keep the hit area stationary; alpha 1 also makes the gap hit-testable in the layered Win32 popup.
        hoverArea = new Border { Background = Visuals.Brush("#01081722"), Padding = new(0, 6, 0, 6), Child = surface };
        popup = new Popup
        {
            Child = hoverArea, PlacementTarget = this, Placement = PlacementMode.Custom,
            AllowsTransparency = true, StaysOpen = true,
            CustomPopupPlacementCallback = (size, target, _) =>
            [new(new(target.Width - size.Width, target.Height), PopupPrimaryAxis.Horizontal),
             new(new(target.Width - size.Width, -size.Height), PopupPrimaryAxis.Horizontal)]
        };
        openDelay.Tick += (_, _) => { openDelay.Stop(); if (IsMouseOver) Open(); };
        closeDelay.Tick += (_, _) =>
        {
            closeDelay.Stop();
            if (!IsMouseOver && !hoverArea.IsMouseOver && !(keyboardOpen && IsKeyboardFocusWithin)) Close();
        };
        MouseEnter += (_, _) => { closeDelay.Stop(); if (popup.IsOpen) { if (closing) Open(); } else openDelay.Start(); };
        MouseLeave += (_, _) => { openDelay.Stop(); closeDelay.Start(); };
        hoverArea.MouseEnter += (_, _) => { closeDelay.Stop(); keyboardOpen = false; if (closing) Open(); };
        hoverArea.MouseLeave += (_, _) => closeDelay.Start();
        Click += (_, _) => Open(IsKeyboardFocused && !IsMouseOver);
        LostKeyboardFocus += (_, _) => { keyboardOpen = false; closeDelay.Start(); };
        popup.Opened += (_, _) =>
        {
            entranceOffset = hoverArea.PointToScreen(new()).Y >= PointToScreen(new()).Y ? -6 : 6;
            surfaceOffset.Y = entranceOffset;
            AnimateVisibility(true);
        };
        popup.Closed += (_, _) => Release();
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            if (owner == null) return;
            owner.Deactivated += OwnerDeactivated;
            owner.PreviewMouseDown += OwnerMouseDown;
            owner.PreviewKeyDown += OwnerKeyDown;
            owner.LocationChanged += OwnerGeometryChanged;
            owner.SizeChanged += OwnerGeometryChanged;
        };
        Unloaded += (_, _) =>
        {
            Close(immediate: true);
            if (owner == null) return;
            owner.Deactivated -= OwnerDeactivated;
            owner.PreviewMouseDown -= OwnerMouseDown;
            owner.PreviewKeyDown -= OwnerKeyDown;
            owner.LocationChanged -= OwnerGeometryChanged;
            owner.SizeChanged -= OwnerGeometryChanged;
            owner = null;
        };
    }

    internal void Open(bool fromKeyboard = false)
    {
        openDelay.Stop(); closeDelay.Stop();
        keyboardOpen = fromKeyboard;
        if (!IsLoaded) return;
        if (active?.TryGetTarget(out var previous) == true && previous != this) previous.Close();
        active = new(this);
        if (popup.IsOpen)
        {
            if (closing) AnimateVisibility(true);
            return;
        }
        foreach (var slot in Descendants(card).OfType<MotionSlot>()) heldSlots.Add(slot);
        for (DependencyObject? parent = this; parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is MotionSlot slot) heldSlots.Add(slot);
        foreach (var slot in heldSlots) slot.Hold(this, true);
        surface.Opacity = SystemParameters.ClientAreaAnimation ? 0 : 1;
        popup.IsOpen = true;
    }

    internal void Close(bool immediate = false)
    {
        openDelay.Stop(); closeDelay.Stop();
        if (!immediate && popup.IsOpen && SystemParameters.ClientAreaAnimation)
        {
            if (!closing) AnimateVisibility(false);
            return;
        }
        popup.IsOpen = false;
        Release();
    }

    private void AnimateVisibility(bool show)
    {
        var currentTransition = ++transition;
        closing = !show;
        if (!SystemParameters.ClientAreaAnimation)
        {
            surface.Opacity = show ? 1 : 0; surfaceOffset.Y = 0;
            arrowRotation.Angle = show ? 180 : 0; buttonBackground.Color = show ? activeColor : restingColor;
            if (!show) Close(immediate: true);
            return;
        }
        var duration = TimeSpan.FromMilliseconds(show ? 240 : 180);
        var easing = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseInOut };
        // Omit From so reversing an in-flight transition starts at the current displayed value.
        var fade = new DoubleAnimation(show ? 1 : 0, duration) { EasingFunction = easing };
        if (!show) fade.Completed += (_, _) =>
        {
            if (currentTransition == transition && closing) Close(immediate: true);
        };
        surface.BeginAnimation(OpacityProperty, fade);
        surfaceOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : entranceOffset, duration) { EasingFunction = easing });
        arrowRotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(show ? 180 : 0, duration) { EasingFunction = easing });
        buttonBackground.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(show ? activeColor : restingColor, duration) { EasingFunction = easing });
    }

    private void Release()
    {
        ++transition; closing = false; keyboardOpen = false;
        openDelay.Stop(); closeDelay.Stop();
        surface.BeginAnimation(OpacityProperty, null); surface.Opacity = 0;
        surfaceOffset.BeginAnimation(TranslateTransform.YProperty, null); surfaceOffset.Y = 0;
        arrowRotation.BeginAnimation(RotateTransform.AngleProperty, null); arrowRotation.Angle = 0;
        buttonBackground.BeginAnimation(SolidColorBrush.ColorProperty, null); buttonBackground.Color = restingColor;
        foreach (var slot in heldSlots) slot.Hold(this, false);
        heldSlots.Clear();
        if (active?.TryGetTarget(out var current) == true && current == this) active = null;
    }

    private void OwnerDeactivated(object? sender, EventArgs e) => Close(immediate: true);
    private void OwnerGeometryChanged(object? sender, EventArgs e) => Close(immediate: true);
    private void OwnerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (popup.IsOpen && !IsMouseOver && !hoverArea.IsMouseOver) Close();
    }
    private void OwnerKeyDown(object sender, KeyEventArgs e)
    {
        if (popup.IsOpen && e.Key == Key.Escape) { Close(); e.Handled = true; }
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static Border CreateSurface(SeasonalEvent race, SolidColorBrush accent)
    {
        var content = new StackPanel();
        var heading = Text(race.Name, 17, bold: true);
        heading.TextWrapping = TextWrapping.Wrap; heading.TextTrimming = TextTrimming.None;
        heading.Margin = new(0, 0, 0, 12); content.Children.Add(heading);
        var routes = new StackPanel();
        for (var i = 0; i < race.Routes.Length; i++)
        {
            var line = new Grid { Margin = new(0, i == 0 ? 0 : 9, 0, 0) };
            line.ColumnDefinitions.Add(new() { Width = new(36) });
            line.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            var number = Text((i + 1).ToString("00"), 13, accent, true);
            number.VerticalAlignment = VerticalAlignment.Top; number.Margin = new(0, 3, 0, 0); line.Children.Add(number);
            var name = Text(race.Routes[i], 16);
            name.TextWrapping = TextWrapping.Wrap; name.TextTrimming = TextTrimming.None;
            Grid.SetColumn(name, 1); line.Children.Add(name); routes.Children.Add(line);
        }
        content.Children.Add(new Border
        {
            BorderBrush = Visuals.Brush("#30424E"), BorderThickness = new(0, 1, 0, 0), Padding = new(0, 12, 0, 0),
            Child = new ScrollViewer { Content = routes, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }
        });
        var layers = new Grid();
        layers.Children.Add(new RaceLight(race.RaceType) { Opacity = .6 });
        content.Margin = new(18, 16, 18, 18); layers.Children.Add(content);
        var surface = Panel(layers, RaceColor(race.RaceType), new(0));
        surface.Width = 338; surface.Background = Visuals.Brush("#081722"); surface.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(surface, TextFormattingMode.Display);
        return surface;
    }
}
