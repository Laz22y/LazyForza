using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

internal sealed class SeasonalSeriesButton : Button
{
    private readonly Border artwork = new() { CornerRadius = new(8) };
    private readonly Border accentFrame = new() { CornerRadius = new(8), BorderThickness = new(1), Opacity = 0 };
    private readonly TextBlock status = Text("", 11, Muted);
    private readonly TextBlock title = Text("", 14, bold: true);
    private readonly TranslateTransform sweepOffset = new();
    private readonly string actionLabel;
    private readonly SeasonalCoverSource? covers;
    private int? number;

    internal SeasonalSeriesButton(bool english, SeasonalCoverSource? covers)
    {
        this.covers = covers;
        Name = "SeriesPicker";
        Cursor = Cursors.Hand;
        Template = GalleryButtonTemplate();
        FocusVisualStyle = null;
        actionLabel = english ? "Switch series" : "切换系列";
        var surface = new Grid { ClipToBounds = true, IsHitTestVisible = false };
        surface.Children.Add(artwork);
        surface.Children.Add(new Border
        {
            CornerRadius = new(8), BorderThickness = new(1), BorderBrush = Brush("#4C6C7A"),
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(247, 8, 19, 29), 0), new(Color.FromArgb(225, 8, 19, 29), .37),
                new(Color.FromArgb(36, 8, 19, 29), .92)
            }, 0)
        });
        var sweep = new Rectangle
        {
            Name = "SeriesSweep", RenderTransform = sweepOffset, Opacity = 0,
            OpacityMask = new LinearGradientBrush(new GradientStopCollection
            {
                new(Colors.Transparent, .23), new(Color.FromArgb(136, 255, 255, 255), .50), new(Colors.Transparent, .77)
            }, new Point(0, .9), new Point(1, .1))
        };
        sweep.SetResourceReference(Shape.FillProperty, "AccentBrush");
        surface.Children.Add(sweep);
        accentFrame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        surface.Children.Add(accentFrame);

        var copy = new StackPanel { Margin = new(12, 0, 36, 0), VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(status);
        copy.Children.Add(title);
        surface.Children.Add(copy);
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = White, StrokeThickness = 1.3,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        surface.Children.Add(new Border
        {
            Width = 24, Height = 24, CornerRadius = new(6), Background = Brush("#BA10222D"),
            BorderBrush = Brush("#586C89A1"), BorderThickness = new(1), Child = arrow,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 8, 0)
        });
        var clip = new Border { CornerRadius = new(8), Child = surface };
        LazyForza.App.RoundedContent.SetEnabled(clip, true);
        Content = clip;
        MouseEnter += (_, _) =>
        {
            AccentFrame();
            if (!SystemParameters.ClientAreaAnimation) return;
            sweep.Opacity = 1;
            sweepOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-ActualWidth, ActualWidth, TimeSpan.FromMilliseconds(650)));
        };
        MouseLeave += (_, _) => { AccentFrame(); sweep.Opacity = 0; };
        IsKeyboardFocusedChanged += (_, _) => AccentFrame();
    }

    internal void ShowSeries(SeasonalSeries series, bool active, bool english)
    {
        var state = active ? (english ? "Current series" : "当前系列") : (english ? "Series" : "系列");
        if (status.Text != state) status.Text = state;
        if (number == series.Number) return;
        number = series.Number;
        title.Text = $"S{series.Number:00} · {series.Title(english)}";
        ToolTip = $"{actionLabel} · {title.Text}";
        AutomationProperties.SetName(this, (string)ToolTip);
        artwork.Background = ArtworkPlaceholder;
        RefreshCover(series);
    }

    internal void RefreshCover(SeasonalSeries series)
    {
        if (covers is not null && artwork.Background is not ImageBrush) _ = LoadCoverAsync(covers, series);
    }

    private async Task LoadCoverAsync(SeasonalCoverSource source, SeasonalSeries series)
    {
        if (await source.LoadAsync(series).ConfigureAwait(false) is not { } image) return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (number == series.Number) artwork.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        });
    }

    private void AccentFrame() => accentFrame.Opacity = IsMouseOver || IsKeyboardFocused ? 1 : 0;

    internal static readonly Brush ArtworkPlaceholder = new LinearGradientBrush(
        Color.FromRgb(18, 39, 51), Color.FromRgb(46, 76, 92), 18);

    static SeasonalSeriesButton() => ArtworkPlaceholder.Freeze();

    internal static ControlTemplate GalleryButtonTemplate()
    {
        var root = new FrameworkElementFactory(typeof(Border));
        root.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        root.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(Button)) { VisualTree = root };
    }
}

internal sealed class SeasonalSeriesGallery : LazyForza.App.AppWindow
{
    private static readonly Brush ScoreFill = Brush("#7CA4B9");
    private static readonly Brush PerfectScoreFill = Brush("#F3C95F");
    private readonly List<(SeasonalSeries Series, TextBlock Score, ProgressBar Rail, Button Card, string Label, bool Viewing)> entries = [];
    private readonly Func<SeasonalSeries, SeasonalScore> score;
    private readonly SeasonalCoverSource? covers;

    internal FrameworkElement Surface { get; }

    internal SeasonalSeriesGallery(Window owner, IEnumerable<SeasonalSeries> series, int selected, int? active,
        bool english, Func<SeasonalSeries, SeasonalScore> score, Action<int> select, SeasonalCoverSource? covers = null)
    {
        this.score = score;
        this.covers = covers;
        var title = english ? "Switch series" : "切换系列";
        Title = title;
        Owner = owner;
        Width = owner.ActualWidth;
        Height = owner.ActualHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;
        UseLayoutRounding = true;

        var backdrop = new Grid { Background = Brush("#CC081019") };
        backdrop.MouseLeftButtonDown += (_, e) => { if (ReferenceEquals(e.OriginalSource, backdrop)) Close(); };
        Content = backdrop;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        var availableWidth = Math.Max(240, Width - 44);
        var panelWidth = Math.Min(1148, availableWidth);
        var columns = panelWidth >= 1020 ? 4 : panelWidth >= 766 ? 3 : panelWidth >= 470 ? 2 : 1;
        var siblings = series.Reverse().ToArray();
        var tiles = new UniformGrid { Columns = columns, Margin = new(13, 10, 13, 10) };
        var imageHeight = (panelWidth - 50 - columns * 12) / columns * 9 / 16;
        Button? selectedCard = null;
        foreach (var item in siblings)
        {
            var card = CreateCard(item, imageHeight, item.Number == selected, item.Number == active, english);
            card.Click += (_, _) => { select(item.Number); Close(); };
            tiles.Children.Add(card);
            if (item.Number == selected) selectedCard = card;
        }
        UpdateScores();

        var frame = new Grid();
        frame.RowDefinitions.Add(new() { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new());
        KeyboardNavigation.SetTabNavigation(frame, KeyboardNavigationMode.Cycle);
        var header = new DockPanel { LastChildFill = true, Margin = new(20, 12, 17, 11) };
        var close = Visuals.Button("×", Close);
        close.Width = close.Height = 32;
        close.Padding = new(0);
        close.FontSize = 21;
        AutomationProperties.SetName(close, english ? "Close" : "关闭");
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Text(title, 23, bold: true));
        frame.Children.Add(new Border
        {
            CornerRadius = new(14, 14, 0, 0), BorderBrush = Brush("#2D4658"), BorderThickness = new(0, 0, 0, 1),
            Background = new LinearGradientBrush(Color.FromRgb(26, 55, 65), Color.FromRgb(17, 30, 41), 12), Child = header
        });
        var scroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        frame.Children.Add(scroll);
        var panel = new Border
        {
            Width = panelWidth, MaxHeight = Math.Max(140, Height - 52), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Background = Brush("#111F29"), Child = frame,
            CornerRadius = new(15), BorderThickness = new(1), BorderBrush = Brush("#547487"),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 30, ShadowDepth = 6, Opacity = .65 }
        };
        Surface = backdrop;
        backdrop.Children.Add(panel);
        ContentRendered += (_, _) => (selectedCard ?? close).Focus();
        Loaded += (_, _) =>
        {
            Enter(panel);
            for (var i = 0; i < tiles.Children.Count; i++) Enter(tiles.Children[i], Math.Min(i, 10) * 25);
        };
    }

    internal void UpdateScores()
    {
        foreach (var entry in entries)
        {
            var value = score(entry.Series);
            entry.Score.Text = $"{value.Points} / {value.TotalPoints}";
            entry.Rail.Maximum = Math.Max(1, value.TotalPoints);
            entry.Rail.Value = value.Points;
            if (value.TotalPoints > 0 && value.Points == value.TotalPoints)
            {
                entry.Score.Foreground = PerfectScoreFill;
                entry.Rail.Foreground = PerfectScoreFill;
            }
            else if (entry.Viewing)
            {
                entry.Score.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                entry.Rail.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            }
            else
            {
                entry.Score.Foreground = White;
                entry.Rail.Foreground = ScoreFill;
            }
            AutomationProperties.SetName(entry.Card, $"{entry.Label} · {entry.Score.Text}");
        }
    }

    private Button CreateCard(SeasonalSeries item, double height, bool selected, bool active, bool english)
    {
        var code = $"S{item.Number:00}";
        var name = item.Title(english);
        var dates = SeasonalPage.DateRange(item.Seasons[0].Start, item.Seasons[^1].End);
        var card = new Button { Tag = item.Number, Margin = new(6), Cursor = Cursors.Hand, Template = SeasonalSeriesButton.GalleryButtonTemplate() };
        var viewing = english ? "Viewing" : "正在查看";
        if (selected) AutomationProperties.SetItemStatus(card, viewing);
        var zoom = new ScaleTransform(1, 1, .5, .5);
        var artOverlay = new Grid { Background = new LinearGradientBrush(Color.FromArgb(95, 3, 13, 22), Colors.Transparent, 90) };
        UIElement codeLabel = Text(code, 11, White, bold: true);
        if (selected)
        {
            var eye = new System.Windows.Shapes.Path
            {
                Name = "ViewingSeriesIcon",
                Data = Geometry.Parse("M1,6 Q8,-2 15,6 Q8,14 1,6 Z M10,6 A2,2 0 1 0 6,6 A2,2 0 1 0 10,6 Z"),
                StrokeThickness = 1.25, StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center, Margin = new(5, 0, 0, 0)
            };
            eye.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            codeLabel = Row(codeLabel, eye);
        }
        var seriesBadge = Badge(codeLabel, HorizontalAlignment.Left, Brush("#EC0B1C27"));
        if (selected) seriesBadge.ToolTip = viewing;
        artOverlay.Children.Add(seriesBadge);
        if (active)
            artOverlay.Children.Add(Badge(Text(english ? "Active" : "进行中", 11, Brush("#B5F0C8"), bold: true),
                HorizontalAlignment.Right, Brush("#EC11271F")));
        var art = new Border
        {
            Height = height, Background = SeasonalSeriesButton.ArtworkPlaceholder,
            CornerRadius = new(9, 9, 0, 0), Child = artOverlay
        };
        if (covers is { } source)
            art.Loaded += async (_, _) =>
            {
                if (await source.LoadAsync(item) is { } image && art.IsLoaded)
                    art.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill, RelativeTransform = zoom };
            };
        LazyForza.App.RoundedContent.SetEnabled(art, true);
        var points = Text("", 15, bold: true);
        var rail = new ProgressBar { Height = 3, Margin = new(0, 8, 0, 0), Background = Brush("#36515E"), BorderThickness = new(0), IsHitTestVisible = false };
        var detail = new DockPanel { Margin = new(10, 7, 10, 9) };
        DockPanel.SetDock(rail, Dock.Bottom);
        detail.Children.Add(rail);
        DockPanel.SetDock(points, Dock.Right);
        points.Margin = new(6, 0, 0, 0);
        points.VerticalAlignment = VerticalAlignment.Bottom;
        detail.Children.Add(points);
        detail.Children.Add(new StackPanel { Children = { Text(name, 14, bold: true), Text(dates, 10, Muted) } });
        detail.ToolTip = $"{item.Title(english)} · {dates}";
        var stack = new StackPanel { Children = { art, detail } };
        var chrome = new Border
        {
            Background = Brush("#172832"), BorderBrush = Brush("#355364"), BorderThickness = new(1),
            CornerRadius = new(10), Child = stack
        };
        var surface = new Grid { Children = { chrome } };
        if (selected)
        {
            var glow = new Border
            {
                Name = "ViewingSeriesGlow", BorderThickness = new(4), CornerRadius = new(10),
                IsHitTestVisible = false, Opacity = .58, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 9 }
            };
            glow.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            surface.Children.Add(glow);
        }
        // Keep the highlight out of the card's layout so different states share the same cover and text alignment.
        var edge = new Border
        {
            Name = "SeriesHighlight", BorderThickness = new(selected ? 3 : 1),
            CornerRadius = new(10), IsHitTestVisible = false
        };
        edge.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        surface.Children.Add(edge);
        card.Content = surface;
        SetEdge(false);
        card.MouseEnter += (_, _) => { SetEdge(true); ZoomTo(1.055); };
        card.MouseLeave += (_, _) => { SetEdge(false); ZoomTo(1); };
        card.IsKeyboardFocusedChanged += (_, _) => SetEdge(card.IsMouseOver);
        var scoreLabel = english ? "Recorded points" : "记录积分";
        entries.Add((item, points, rail, card, $"{code} · {name} · {dates} · {scoreLabel}", selected));
        return card;

        void SetEdge(bool hovered) => edge.Opacity = selected ? 1 : hovered || card.IsKeyboardFocused ? .58 : 0;
        void ZoomTo(double factor)
        {
            if (!SystemParameters.ClientAreaAnimation || art.Background is not ImageBrush) return;
            var animation = new DoubleAnimation(factor, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }

    private static Border Badge(UIElement content, HorizontalAlignment position, Brush fill) => new()
    {
        Padding = new(6, 1, 5, 1), Margin = new(8), VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = position, Background = fill, CornerRadius = new(4), Child = content
    };
}
