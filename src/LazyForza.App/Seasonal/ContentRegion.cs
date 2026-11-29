using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

internal class ContentRegion : Grid
{
    private readonly Grid content = new();
    private readonly RefreshTransition refresh;
    private string? key;
    internal UIElement? Current => content.Children.Count == 0 ? null : content.Children[0];
    internal bool IsChanging => refresh.IsBusy || Current is PreviewCard { IsChanging: true } || Current is ContentRegion { IsChanging: true } || Current is SectionFrame { IsChanging: true };
    public ContentRegion() { Children.Add(content); refresh = new(content); }
    internal UIElement TakeContent() { var child = Current!; content.Children.Clear(); return child; }
    internal void Set(string value, Func<UIElement> factory)
    {
        if (key == value) return;
        key = value; Show(factory());
    }
    protected internal void Show(UIElement next, Action? committed = null)
    {
        if (Current is PreviewCard card && next is PreviewCard replacement) { card.Adopt(replacement, committed); return; }
        if (Current is SectionFrame section && next is SectionFrame nextSection) { section.Adopt(nextSection); committed?.Invoke(); return; }
        if (Current is MotionSlot slot && next is MotionSlot nextSlot) { slot.Adopt(nextSlot); committed?.Invoke(); return; }
        void Commit() { content.Children.Clear(); content.Children.Add(next); committed?.Invoke(); }
        if (Current == null) Commit(); else refresh.Replace(Commit);
    }
}

internal sealed class PreviewCard : Border
{
    private readonly Grid layers = new();
    private readonly ContentRegion content = new();
    private RaceLight? light;
    private string? raceType;
    internal bool IsChanging => content.IsChanging;

    public PreviewCard(UIElement child, string? edge = null, Thickness? padding = null)
    {
        CornerRadius = new(9); BorderBrush = Brush(edge ?? "#294651"); BorderThickness = new(1);
        Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#0C1E27"), (Color)ColorConverter.ConvertFromString("#091720"), 105);
        SnapsToDevicePixels = true;
        LazyForza.App.RoundedContent.SetEnabled(this, true);
        var glow = new RadialGradientBrush(Color.FromArgb(17, 173, 223, 240), Colors.Transparent) { RadiusX = .7, RadiusY = .9 };
        var reflection = new Border { Background = glow, Opacity = 0, IsHitTestVisible = false, Tag = "CardHoverLight" };
        layers.Children.Add(reflection);
        content.Margin = padding ?? new(20, 14, 20, 14); content.Show(child); layers.Children.Add(content); Child = layers;
        MouseMove += (_, e) => { var p = e.GetPosition(layers); if (layers.ActualWidth > 0 && layers.ActualHeight > 0) glow.Center = glow.GradientOrigin = new(p.X / layers.ActualWidth, p.Y / layers.ActualHeight); };
        MouseEnter += (_, _) => reflection.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 220 : 0)));
        MouseLeave += (_, _) => reflection.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 350 : 0)));
    }
    internal void SetRaceType(string value)
    {
        if (raceType == value) return;
        raceType = value;
        var previous = light;
        light = new RaceLight(value); layers.Children.Insert(0, light);
        if (previous == null) return;
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation) { layers.Children.Remove(previous); return; }
        light.Opacity = 0;
        light.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(240)));
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)); fade.Completed += (_, _) => layers.Children.Remove(previous); previous.BeginAnimation(OpacityProperty, fade);
    }
    internal void Adopt(PreviewCard next, Action? committed)
    {
        content.Show(next.content.TakeContent(), () =>
        {
            content.Margin = next.content.Margin;
            if (next.raceType != null) SetRaceType(next.raceType);
            if (BorderBrush is SolidColorBrush oldColor && next.BorderBrush is SolidColorBrush newColor && oldColor.Color != newColor.Color)
            {
                var brush = new SolidColorBrush(newColor.Color); BorderBrush = brush;
                if (SystemParameters.ClientAreaAnimation) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(oldColor.Color, newColor.Color, TimeSpan.FromMilliseconds(220)));
            }
            committed?.Invoke();
        });
    }
}

internal sealed class SectionFrame : Grid
{
    private readonly ContentRegion body = new();
    private readonly ContentRegion trailing = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    internal Grid Body { get; } = new() { Margin = new(20, 6, 20, 10) };
    internal bool IsChanging => body.IsChanging || trailing.IsChanging;
    public SectionFrame(string icon, string label, UIElement? tail)
    {
        RowDefinitions.Add(new() { Height = new(43) }); RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var header = new Grid { Margin = new(20, 0, 20, 0) };
        var symbol = Icon(icon, 26); symbol.Margin = new(0, 0, 20, 0); header.Children.Add(Row(symbol, Text(label, 20, bold: true)));
        if (tail != null) trailing.Show(tail);
        header.Children.Add(trailing); Children.Add(header);
        Children.Add(new Border { Height = 1, Background = Brush("#1A333E"), VerticalAlignment = VerticalAlignment.Bottom });
        body.Show(Body); Grid.SetRow(body, 1); Children.Add(body);
    }
    internal void Adopt(SectionFrame next)
    {
        var tail = next.trailing.Current;
        if (tail != null && TextKey(trailing.Current) != TextKey(tail)) trailing.Show(next.trailing.TakeContent());
        body.Show(next.body.TakeContent());
    }
    internal void AddDetailBackground()
    {
        var background = new Border { Background = Brush("#172C38"), CornerRadius = new(8), Margin = new(20, 225, 14, 18), IsHitTestVisible = false, Tag = "DailyDetailBackground" };
        Grid.SetRow(background, 1); Children.Insert(Children.IndexOf(body), background);
    }
    private static string TextKey(UIElement? element) => element == null ? "" : string.Join("|", RoutePreviewButton.Descendants(element).OfType<TextBlock>().Select(t => t.Text));
}
