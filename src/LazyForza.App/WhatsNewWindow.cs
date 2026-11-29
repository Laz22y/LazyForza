using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Shapes;
using VectorPath = System.Windows.Shapes.Path;

namespace LazyForza.App;

internal sealed class WhatsNewWindow : AppWindow
{
    private const double CaptionHeight = 48;
    private const double PageInset = 24;
    private static readonly Uri Wordmark = new(
        "pack://application:,,,/LazyForza.App;component/Assets/LazyForzaWordmark.png");

    private readonly IReadOnlyList<WhatsNewPage> pages;
    private readonly (DockPanel Page, ScrollViewer Scroll)[] pageViews;
    private readonly Button previous, next, done;
    private readonly WrapPanel pageDots = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly HashSet<string> shownIds = new(StringComparer.Ordinal);
    private readonly bool reduceMotion;
    private int pageIndex;

    private enum PageDensity { Single, Pair, List }

    internal WhatsNewAction? SelectedAction { get; private set; }
    internal IReadOnlySet<string> ShownIds => shownIds;

    internal WhatsNewWindow(Window owner, IReadOnlyList<WhatsNewPage> pages, bool reduceMotion)
    {
        ArgumentOutOfRangeException.ThrowIfZero(pages.Count);
        this.pages = pages;
        this.reduceMotion = reduceMotion;
        Owner = owner;
        Title = AppLocalization.Text("whatsNew.title", "新功能");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        SizeToContent = SizeToContent.Height;
        Width = Math.Min(670, Available(owner.ActualWidth, owner.Width, SystemParameters.WorkArea.Width) - 24);
        MaxHeight = Math.Min(SystemParameters.WorkArea.Height,
            Available(owner.ActualHeight, owner.Height, SystemParameters.WorkArea.Height)) - 24;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = CaptionHeight,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };

        // Hidden pages retain their measured height so the window and footer stay put while paging.
        var pageHost = new Grid { ClipToBounds = true };
        pageViews = pages.Select(BuildPage).ToArray();
        foreach (var view in pageViews) pageHost.Children.Add(view.Page);
        previous = PagerButton("whatsNew.previous", "上一页", "M 7 1 L 2 6 L 7 11");
        next = PagerButton("whatsNew.next", "下一页", "M 2 1 L 7 6 L 2 11");
        done = new Button
        {
            Content = AppLocalization.Text("whatsNew.done", "完成"),
            Margin = new Thickness(0), MinWidth = 66, Height = 32, Padding = new Thickness(9, 4, 9, 4),
            HorizontalAlignment = HorizontalAlignment.Right, BorderBrush = Brushes.Transparent
        };
        AutomationProperties.SetAutomationId(done, "whats-new-done");
        done.SetResourceReference(Control.BackgroundProperty, "AccentSoftBrush");
        done.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        previous.Click += (_, _) =>
        {
            ShowPage(pageIndex - 1);
            if (previous.Visibility != Visibility.Visible) next.Focus();
        };
        next.Click += (_, _) =>
        {
            ShowPage(pageIndex + 1);
            if (done.Visibility == Visibility.Visible) done.Focus();
        };
        done.Click += (_, _) => Close();

        var content = new DockPanel();
        var header = BuildHeader();
        var footer = BuildFooter();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(header);
        content.Children.Add(footer);
        content.Children.Add(pageHost);
        var frame = new Border
        {
            Background = Fill(16, 21, 28),
            BorderThickness = new Thickness(1),
            BorderBrush = Fill(44, 54, 66),
            CornerRadius = new CornerRadius(12),
            Child = content
        };
        Background = frame.Background;
        Content = frame;
        ShowPage(0);
        ContentRendered += (_, _) => MarkPageShown();
    }

    private (DockPanel Page, ScrollViewer Scroll) BuildPage(WhatsNewPage page)
    {
        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var version = Text(page.Version.Value, 32, FontWeights.SemiBold);
        version.MaxWidth = Math.Max(1, Width - 2 * PageInset - 2);
        version.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(version, "whats-new-page-version");
        heading.Children.Add(version);
        if (!string.IsNullOrEmpty(page.ReleaseName))
        {
            var release = Text(page.ReleaseName, 19, FontWeights.Normal);
            release.TextWrapping = TextWrapping.Wrap;
            release.MaxWidth = Math.Max(1, version.MaxWidth - 12);
            release.Margin = new Thickness(12, 0, 0, 5);
            release.VerticalAlignment = VerticalAlignment.Bottom;
            release.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            heading.Children.Add(release);
        }
        var title = new Border
        {
            Child = heading,
            Margin = new Thickness(PageInset, 7, PageInset, 0),
            Padding = new Thickness(0, 0, 0, 13),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Fill(40, 50, 62)
        };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var scroll = new ScrollViewer
        {
            Content = BuildCards(page.Highlights),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly
        };
        var view = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        view.Children.Add(title);
        view.Children.Add(scroll);
        return (view, scroll);
    }

    private Grid BuildCards(IReadOnlyList<WhatsNewHighlight> highlights)
    {
        var density = highlights.Count switch
        {
            1 => PageDensity.Single,
            2 => PageDensity.Pair,
            _ => PageDensity.List
        };
        var cards = new Grid
        {
            Margin = new Thickness(PageInset, 0, PageInset, 2),
            VerticalAlignment = density == PageDensity.Single ? VerticalAlignment.Center : VerticalAlignment.Stretch
        };
        // Pair rows share spare height, while the scroll viewer can still grow with long text or narrow windows.
        var featureHeight = density == PageDensity.Pair ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        for (var index = 0; index < highlights.Count; index++)
        {
            if (index > 0)
                AddRow(new Border { Height = 1, Background = Fill(34, 43, 54) }, GridLength.Auto);
            AddRow(BuildCard(highlights[index], featured: index == 0, density), featureHeight);
        }
        void AddRow(FrameworkElement child, GridLength height)
        {
            Grid.SetRow(child, cards.RowDefinitions.Count);
            cards.RowDefinitions.Add(new RowDefinition { Height = height });
            cards.Children.Add(child);
        }
        return cards;
    }

    private Border BuildFooter()
    {
        var controls = new Grid();
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        previous.HorizontalAlignment = HorizontalAlignment.Left;
        next.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetAutomationId(previous, "whats-new-previous");
        AutomationProperties.SetAutomationId(next, "whats-new-next");
        AutomationProperties.SetAutomationId(pageDots, "whats-new-page-indicators");
        controls.Children.Add(previous);
        Grid.SetColumn(pageDots, 1);
        controls.Children.Add(pageDots);
        Grid.SetColumn(next, 2);
        controls.Children.Add(next);
        Grid.SetColumn(done, 2);
        controls.Children.Add(done);
        if (pages.Count == 1) pageDots.Visibility = Visibility.Collapsed;
        else
        {
            for (var index = 0; index < pages.Count; index++)
            {
                var targetIndex = index;
                var version = pages[index].Version.Value;
                var dot = new Button
                {
                    Style = (Style)FindResource("SidebarQuickAction"),
                    Width = 24, Height = 26, Padding = new Thickness(0), ToolTip = version,
                    Content = new Ellipse { Width = 6, Height = 6 }
                };
                AutomationProperties.SetName(dot, AppLocalization.Format("whatsNew.goToVersion", "查看 {0}", version));
                ToolTipService.SetInitialShowDelay(dot, 200);
                dot.Click += (_, _) =>
                {
                    if (targetIndex != pageIndex) ShowPage(targetIndex);
                };
                pageDots.Children.Add(dot);
            }
        }
        return new Border
        {
            MinHeight = 49,
            Padding = new Thickness(PageInset - 4, 6, PageInset - 4, 6),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Fill(34, 43, 54), Child = controls
        };
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= pages.Count) return;
        var direction = Math.Sign(index - pageIndex);
        pageIndex = index;
        for (var i = 0; i < pageViews.Length; i++)
            pageViews[i].Page.Visibility = i == index ? Visibility.Visible : Visibility.Hidden;
        var currentPage = AppLocalization.Text("whatsNew.currentPage", "当前页");
        for (var i = 0; i < pageDots.Children.Count; i++)
        {
            var button = (Button)pageDots.Children[i];
            var dot = (Ellipse)button.Content;
            var active = i == index;
            dot.SetResourceReference(Shape.FillProperty, active ? "AccentBrush" : "MutedBrush");
            dot.Width = dot.Height = active ? 7 : 5;
            dot.Opacity = active ? 1 : 0.6;
            AutomationProperties.SetItemStatus(button, active ? currentPage : "");
        }
        AutomationProperties.SetName(pageDots, AppLocalization.Format("whatsNew.pageNumber", "第 {0} 页，共 {1} 页", index + 1, pages.Count));
        previous.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        next.Visibility = index == pages.Count - 1 ? Visibility.Collapsed : Visibility.Visible;
        done.Visibility = index == pages.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        var page = pageViews[index];
        page.Scroll.ScrollToTop();
        if (!IsLoaded) return;
        if (direction != 0 && !reduceMotion && SystemParameters.ClientAreaAnimation)
            AnimatePage(page.Page, direction);
        MarkPageShown();
    }

    private static void AnimatePage(FrameworkElement page, int direction)
    {
        var duration = TimeSpan.FromMilliseconds(160);
        var slide = new TranslateTransform();
        page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(direction * 8, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.72, 1, duration) { FillBehavior = FillBehavior.Stop });
    }

    private void MarkPageShown() => shownIds.UnionWith(pages[pageIndex].Highlights.Select(highlight => highlight.Id));

    private static Button PagerButton(string key, string fallback, string geometry)
    {
        var arrow = new VectorPath
        {
            Data = Geometry.Parse(geometry), Width = 8, Height = 12, Stretch = Stretch.Uniform,
            StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        arrow.SetResourceReference(Shape.StrokeProperty, "TextBrush");
        var label = AppLocalization.Text(key, fallback);
        var button = new Button
        {
            Content = arrow, Width = 36, Height = 32, Padding = new Thickness(0), Margin = new Thickness(0),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, ToolTip = label
        };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private Border BuildHeader()
    {
        var heading = new DockPanel { LastChildFill = true };
        var close = new Button
        {
            Content = "×",
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            Margin = new Thickness(10, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            FontSize = 21,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(close, "whats-new-close");
        AutomationProperties.SetName(close, AppLocalization.Text("whatsNew.close", "关闭新功能"));
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        if (Width >= 440)
        {
            var logo = new Image
            {
                Source = BitmapFrame.Create(Wordmark),
                Width = 84,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            AutomationProperties.SetName(logo, "LazyForza");
            DockPanel.SetDock(logo, Dock.Left);
            heading.Children.Add(logo);
        }
        var title = Text(Title, 14, FontWeights.SemiBold);
        title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        heading.Children.Add(title);
        return new Border
        {
            Height = CaptionHeight, Padding = new Thickness(PageInset, 0, PageInset - 5, 0), Child = heading
        };
    }

    private Grid BuildCard(WhatsNewHighlight card, bool featured, PageDensity density)
    {
        var screenshot = card.Screenshot;
        var preview = screenshot is null ? null : CreateImage(screenshot);
        var stacked = density == PageDensity.Single || Width < 545 ||
            (density == PageDensity.Pair && card.SecondaryScreenshot is null && preview?.Source is BitmapSource pixels &&
             (screenshot?.Crop is { } crop ? (double)crop.Width / crop.Height : (double)pixels.PixelWidth / pixels.PixelHeight) > 4);
        var copy = new StackPanel
        {
            Margin = new Thickness(0, 8, stacked || card.Screenshot is null ? 0 : 12, stacked ? 5 : 8),
            VerticalAlignment = VerticalAlignment.Center
        };
        var title = Text(card.Title, density switch
        {
            PageDensity.Single => 22,
            PageDensity.Pair => 18,
            _ => 17
        }, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        if (card.Enabled is { } enabled)
            title.Inlines.Add(new System.Windows.Documents.InlineUIContainer(BuildStatus(enabled))
            {
                BaselineAlignment = BaselineAlignment.Center
            });
        copy.Children.Add(title);
        var description = Text(card.Summary, 13);
        description.TextWrapping = TextWrapping.Wrap;
        description.Margin = new Thickness(0, 5, 0, 6);
        description.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        copy.Children.Add(description);
        var action = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { Text(card.ActionLabel, 13, FontWeights.SemiBold),
                    new TextBlock { Text = "↗", FontSize = 15, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } }
            },
            Margin = new Thickness(0),
            Padding = new Thickness(0, 4, 8, 4),
            MinHeight = 29,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent
        };
        if (featured)
            action.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        AutomationProperties.SetName(action, card.ActionLabel);
        action.Click += (_, _) =>
        {
            SelectedAction = card.Action;
            Close();
        };
        copy.Children.Add(action);

        var inset = density == PageDensity.List ? 6 : 8;
        var layout = new Grid { Margin = new Thickness(0, inset, 0, inset) };
        layout.Children.Add(copy);
        if (screenshot is not null && preview is not null)
        {
            FrameworkElement media = card.SecondaryScreenshot is { } secondary
                ? BuildScreenshotPair(preview, CreateImage(secondary), stacked, density)
                : BuildScreenshot(screenshot, preview, stacked, density);
            if (stacked)
            {
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(media, 1);
            }
            else
            {
                var textWeight = density == PageDensity.Pair ? 0.84 : 0.91;
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(textWeight, GridUnitType.Star) });
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2 - textWeight, GridUnitType.Star) });
                Grid.SetColumn(media, 1);
            }
            layout.Children.Add(media);
        }
        return layout;
    }

    private static Border BuildScreenshot(WhatsNewScreenshot screenshot, Image image, bool stacked, PageDensity density)
    {
        var well = new Border { Child = image, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        var previewHeight = density switch
        {
            PageDensity.Single => 224,
            PageDensity.Pair => 184,
            _ => 118
        };
        if (screenshot.Crop is { } crop)
        {
            image.Source = new CroppedBitmap((BitmapSource)image.Source, crop);
            if (density == PageDensity.Single)
            {
                image.MaxHeight = previewHeight;
                image.StretchDirection = StretchDirection.DownOnly;
                return well;
            }
            image.Stretch = Stretch.UniformToFill;
            image.OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black, 0)
            {
                EndPoint = new Point(stacked ? 0.03 : 0.15, 0.5)
            };
            well.OpacityMask = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop(Colors.Black, 0.74), new GradientStop(Colors.Transparent, 1) }
            };
            well.Height = density == PageDensity.Pair ? previewHeight : 112;
        }
        else if (screenshot.Compact)
        {
            image.MaxHeight = previewHeight;
            image.StretchDirection = StretchDirection.DownOnly;
            well.Padding = stacked ? new Thickness(14, 0, 14, 14) : new Thickness(12, 8, 16, 8);
        }
        else
        {
            image.MaxWidth = density switch
            {
                PageDensity.Single => 350,
                PageDensity.Pair => 310,
                _ => stacked ? 250 : 252
            };
            well.Padding = stacked ? new Thickness(14, 0, 14, 6) : new Thickness(12, 4, 16, 4);
        }
        return well;
    }

    private static StackPanel BuildScreenshotPair(Image top, Image bottom, bool stacked, PageDensity density)
    {
        top.MaxWidth = density switch { PageDensity.Single => 240, PageDensity.Pair => 192, _ => 168 };
        top.Margin = new Thickness(0, 0, 0, 6);
        bottom.MaxWidth = density switch { PageDensity.Single => 440, PageDensity.Pair => 310, _ => 268 };
        return new StackPanel
        {
            Margin = stacked ? new Thickness(14, 0, 14, 12) : new Thickness(12, 8, 20, 8),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { top, bottom }
        };
    }

    private static Image CreateImage(WhatsNewScreenshot screenshot)
    {
        var image = new Image { Source = BitmapFrame.Create(screenshot.Source), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, screenshot.AccessibleName);
        return image;
    }

    private static Border BuildStatus(bool enabled)
    {
        var text = Text(enabled
            ? AppLocalization.Text("whatsNew.enabled", "已开启")
            : AppLocalization.Text("whatsNew.disabled", "未开启"), 11);
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 5, Height = 5, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, enabled ? "AccentBrush" : "MutedBrush");
        var status = new Border
        {
            Margin = new Thickness(9, 2, 0, 0),
            Padding = new Thickness(7, 2, 7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(4),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } }
        };
        status.SetResourceReference(Border.BackgroundProperty, enabled ? "AccentSoftBrush" : "PanelBrush");
        return status;
    }

    private static TextBlock Text(string text, double size, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    private static SolidColorBrush Fill(byte red, byte green, byte blue) => new(Color.FromRgb(red, green, blue));

    private static double Available(double actual, double specified, double fallback) =>
        Math.Max(48, actual > 0 ? actual : double.IsFinite(specified) ? specified : fallback);
}
