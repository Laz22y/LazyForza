using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

internal sealed record SeasonTheme(string Icon, string Accent, string Surface, string Edge)
{
    public static SeasonTheme For(int season) => season switch
    {
        0 => new("sun", "#F2CC78", "#30291C", "#776342"),
        1 => new("maple", "#EBA074", "#33231F", "#7D5543"),
        2 => new("snow", "#86CDEB", "#1B2D38", "#446C7F"),
        _ => new("leaf", "#94D7A7", "#203129", "#4D7059")
    };
}

internal sealed class SeasonSelector : Border
{
    private readonly List<Action<bool, bool>> markers = [];
    private readonly List<Button> buttons = [];
    private readonly Action<int> choose;

    private static readonly string[] ChineseNames = ["夏季", "秋季", "冬季", "春季"];
    private static readonly string[] EnglishNames = ["Summer", "Autumn", "Winter", "Spring"];
    internal static string SeasonName(int season, bool english) => (english ? EnglishNames : ChineseNames)[season];
    public SeasonSelector(int selected, Action<int> choose, bool english)
    {
        this.choose = choose;
        CornerRadius = new(8); BorderThickness = new(1); BorderBrush = Brush("#43505A");
        Background = Brush("#101C24"); SnapsToDevicePixels = true;
        LazyForza.App.RoundedContent.SetEnabled(this, true);
        var segments = new Grid(); Child = segments;
        for (var i = 0; i < 4; i++) segments.ColumnDefinitions.Add(new());
        for (var i = 0; i < 4; i++)
        {
            var index = i; var theme = SeasonTheme.For(i); var accent = Brush(theme.Accent);
            var icon = Icon(theme.Icon, english ? 16 : 18, accent);
            icon.Margin = new(0, 0, english ? 5 : 7, 0);
            var label = Text(SeasonName(i, english), english ? 15 : 16, White, true);
            var button = Button(new Viewbox
            {
                Child = Row(icon, label),
                Margin = new(6, 0, 6, 0),
                StretchDirection = StretchDirection.DownOnly
            }, () => choose(index));
            Flat(button, 0); button.Background = Brush(theme.Surface); button.Padding = new(0); button.Margin = new(0); button.BorderThickness = new(0);
            AutomationProperties.SetName(button, SeasonName(i, english)); buttons.Add(button);
            var cell = new Grid(); cell.Children.Add(button);
            var hover = new Border { Background = accent, Opacity = 0, IsHitTestVisible = false, CornerRadius = SegmentCorners(i, 7) };
            cell.Children.Add(hover);
            if (i > 0)
            {
                cell.Children.Add(new Border
                {
                    Width = 1, Background = Brush("#36434C"), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new(0, 8, 0, 8), IsHitTestVisible = false
                });
            }

            // Draw the outline above the divider and inside the strip's rounded clip.
            const double outlineInset = 1;
            var outline = new Border
            {
                BorderBrush = accent, BorderThickness = new(1), CornerRadius = SegmentCorners(i, 7 - outlineInset),
                Margin = new(outlineInset), IsHitTestVisible = false, Opacity = 0
            };
            cell.Children.Add(outline);
            var underline = new Border
            {
                Height = 2, Background = accent, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new(12, 0, 12, outlineInset), IsHitTestVisible = false, Opacity = 0
            };
            cell.Children.Add(underline);
            button.MouseEnter += (_, _) => Fade(hover, .07, true);
            button.MouseLeave += (_, _) => Fade(hover, 0, true);
            button.PreviewKeyDown += (_, e) => Navigate(index, e);
            markers.Add((active, animate) =>
            {
                Fade(outline, active ? .8 : 0, animate); Fade(underline, active ? 1 : 0, animate);
                label.Foreground = active ? White : Brush("#C1C9CE"); icon.Opacity = active ? 1 : .75;
                AutomationProperties.SetItemStatus(button, active ? (english ? "Selected" : "已选中") : "");
            });
            Grid.SetColumn(cell, i); segments.Children.Add(cell);
        }
        Select(selected, false);
    }

    private static CornerRadius SegmentCorners(int index, double radius) => index switch
    {
        0 => new(radius, 0, 0, radius),
        3 => new(0, radius, radius, 0),
        _ => new(0)
    };

    public void Select(int selected, bool animate = true)
    {
        for (var i = 0; i < markers.Count; i++) markers[i](i == selected, animate);
    }
    private void Navigate(int current, KeyEventArgs e)
    {
        var next = e.Key switch { Key.Left => (current + 3) % 4, Key.Right => (current + 1) % 4, Key.Home => 0, Key.End => 3, _ => -1 };
        if (next < 0) return;
        e.Handled = true; buttons[next].Focus(); choose(next);
    }
    private static void Fade(FrameworkElement element, double value, bool animate)
    {
        if (animate && element.IsLoaded && SystemParameters.ClientAreaAnimation)
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(value, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else { element.BeginAnimation(OpacityProperty, null); element.Opacity = value; }
    }
}
