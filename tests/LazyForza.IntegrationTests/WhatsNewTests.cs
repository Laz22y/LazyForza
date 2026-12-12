using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LazyForza.App;
using LazyForza.Update;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class WhatsNewTests
{
    private static readonly UpdateSemanticVersion Previous = UpdateSemanticVersion.Parse("1.6.0");
    private static readonly UpdateSemanticVersion Preview = UpdateSemanticVersion.Parse("1.6.1-formula-15");
    private static readonly UpdateSemanticVersion Release = UpdateSemanticVersion.Parse("1.6.1");
    private static readonly UpdateSemanticVersion Current = UpdateSemanticVersion.Parse("1.6.2");

    [TestMethod]
    [DataRow("1.6.0", true)]
    [DataRow("1.6.1-formula-15", true)]
    [DataRow("1.6.1", true)]
    [DataRow(WhatsNewCatalog.LocalUpgradeDemoVersion, true)]
    [DataRow("1.6.2", true)]
    [DataRow("1.6.3", true)]
    public void FreshInstallOnlyOffersTheExactInstalledVersionAndDoesNotPopUp(string version, bool hasCurrentPage)
    {
        var current = UpdateSemanticVersion.Parse(version);
        var fresh = WhatsNewStartupState.Restore(null, null, null).Observe(current, existingInstallation: false);
        Assert.AreEqual(current.Value, fresh.HistoryStartVersion);
        Assert.IsFalse(fresh.IsPending(current));
        var restarted = WhatsNewStartupState.Restore(fresh.HighestVersion, fresh.PendingVersion, "[]", fresh.HistoryStartVersion);
        Assert.AreEqual(restarted, restarted.Observe(current, existingInstallation: true));
        var pages = restarted.Pages(current, new());
        Assert.HasCount(hasCurrentPage ? 1 : 0, pages);
        if (hasCurrentPage) Assert.AreEqual(current.Value, pages[0].Version.Value);
    }

    [TestMethod]
    [DataRow("1.5.1", "1.6.1")]
    [DataRow("1.6.0", "1.6.2")]
    [DataRow("1.6.1-formula-15", "1.6.1")]
    [DataRow(null, "1.7.0-preview.1")]
    [DataRow(null, WhatsNewCatalog.LocalUpgradeDemoVersion)]
    public void FirstUpgradeAcross161RestoresAllHistoryEvenWhenOlderHighlightsWereSeen(string? previousVersion, string targetVersion)
    {
        var previous = WhatsNewStartupState.Restore(previousVersion, "", """["map","formula"]""", previousVersion);
        var target = UpdateSemanticVersion.Parse(targetVersion);
        var upgraded = previous.Observe(target, existingInstallation: true);
        Assert.IsTrue(upgraded.IsPending(target));
        Assert.AreEqual("", upgraded.HistoryStartVersion);
        Assert.HasCount(0, upgraded.ShownIds);
        var currentHighlightsVersion = targetVersion == WhatsNewCatalog.LocalUpgradeDemoVersion ? targetVersion : "1.6.1";
        string[] history = [currentHighlightsVersion, "1.6.0", "1.5.5", "1.5.4", "1.5.3", "1.5.1"];
        if (target.CompareTo(Current) >= 0) history = [Current.Value, .. history];
        if (target.CompareTo(UpdateSemanticVersion.Parse("1.6.3")) >= 0) history = ["1.6.3", .. history];
        CollectionAssert.AreEqual(history,
            upgraded.Pages(target, new(), unseenOnly: true).Select(page => page.Version.Value).ToArray());
    }

    [TestMethod]
    public void UpgradesWithinTheSameSideOf161KeepTheInstallBaseline()
    {
        var freshOld = WhatsNewStartupState.Restore(null, null, null).Observe(Previous, existingInstallation: false);
        var previewUpgrade = freshOld.Observe(Preview, existingInstallation: true);
        CollectionAssert.AreEqual(new[] { Preview.Value, Previous.Value },
            previewUpgrade.Pages(Preview, new(), unseenOnly: true).Select(page => page.Version.Value).ToArray());

        var freshRelease = WhatsNewStartupState.Restore(null, null, null).Observe(Release, existingInstallation: false);
        var shown = freshRelease.Pages(Release, new()).Single().Highlights.Select(card => card.Id).ToHashSet();
        var acknowledged = freshRelease.RecordShown(Release, shown);
        var newer = Current;
        var upgraded = acknowledged.Observe(newer, existingInstallation: true);
        Assert.IsTrue(upgraded.IsPending(newer));
        Assert.AreEqual(newer.Value, upgraded.Pages(newer, new(), unseenOnly: true).Single().Version.Value);
        CollectionAssert.AreEqual(new[] { newer.Value, Release.Value }, upgraded.Pages(newer, new()).Select(page => page.Version.Value).ToArray());
    }

    [TestMethod]
    public void ClosingAfterOnePageKeepsOtherPagesForTheNextUpgrade()
    {
        var upgrade = UpdateSemanticVersion.Parse("1.6.2");
        var existing = WhatsNewStartupState.Restore(null, null, null).Observe(Previous, existingInstallation: false);
        var pending = existing.Observe(Release, existingInstallation: true);
        Assert.IsTrue(pending.Observe(Release, existingInstallation: true).IsPending(Release));
        var downgrade = pending.Observe(Preview, existingInstallation: true);
        Assert.IsFalse(downgrade.IsPending(Preview));
        Assert.AreEqual(pending, downgrade);
        Assert.AreEqual(pending, pending.RecordShown(Release, new HashSet<string>()));
        var firstPage = WhatsNewCatalog.PagesThrough(Release, new())[0];
        var acknowledged = downgrade.RecordShown(Release, firstPage.Highlights.Select(card => card.Id).ToHashSet());
        Assert.IsFalse(acknowledged.Observe(Release, existingInstallation: true).IsPending(Release));
        var remaining = acknowledged.Pages(upgrade, new(), unseenOnly: true);
        Assert.AreEqual(Current.Value, remaining[0].Version.Value);
        Assert.AreEqual("1.6.0", remaining[1].Version.Value);
        Assert.IsTrue(acknowledged.Observe(upgrade, existingInstallation: true).IsPending(upgrade));
    }

    [TestMethod]
    public void CatalogOrdersEligibleVersionsAndDoesNotRepeatPreviewFeatures()
    {
        var stable = WhatsNewCatalog.PagesThrough(Release, new());
        CollectionAssert.AreEqual(new[] { "1.6.1", "1.6.0", "1.5.5", "1.5.4", "1.5.3", "1.5.1" },
            stable.Select(page => page.Version.Value).ToArray());
        var preview = WhatsNewCatalog.PagesThrough(Preview, new());
        Assert.AreEqual(Preview.Value, preview[0].Version.Value);
        var shownInPreview = preview.SelectMany(page => page.Highlights).Select(highlight => highlight.Id).ToHashSet();
        Assert.HasCount(0, WhatsNewCatalog.PagesThrough(Release, new(), shownInPreview));
        shownInPreview.Remove("formula");
        var remaining = WhatsNewCatalog.PagesThrough(Release, new(), shownInPreview).Single();
        Assert.AreEqual(Release.Value, remaining.Version.Value);
        Assert.AreEqual("formula", remaining.Highlights.Single().Id);

        var newer = Current;
        var acknowledged = WhatsNewStartupState.Restore(Release.Value, "", "[]")
            .RecordShown(Release, stable.SelectMany(page => page.Highlights).Select(card => card.Id).ToHashSet());
        var upgraded = acknowledged.Observe(newer, existingInstallation: true);
        Assert.IsTrue(upgraded.IsPending(newer));
        var page = upgraded.Pages(newer, new(), unseenOnly: true).Single();
        Assert.AreEqual(string.Empty, page.ReleaseName);
        CollectionAssert.AreEqual(new[] { WhatsNewAction.OpenSeasonal, WhatsNewAction.OpenOfficialTrackCatalog },
            page.Highlights.Select(card => card.Action).ToArray());
    }

    [TestMethod]
    [DataRow("zh-Hans", false, true, "赛后摘要", "预览录入提示")]
    [DataRow("en", false, true, "Race summary", "Preview tips")]
    [DataRow("en", true, false, "Race summary", "Set up recording tips")]
    public void UpgradeFrom162OffersNotificationActionsAndPlaylist(string language, bool summary, bool enrollment,
        string title, string action) => WpfTestHost.Run(() =>
    {
        var previous = AppLocalization.CurrentLanguage;
        try
        {
            AppLocalization.UseLanguage(language);
            var installed = WhatsNewStartupState.Restore(null, null, null).Observe(Current, existingInstallation: false);
            installed = installed.RecordShown(Current, installed.Pages(Current, new()).SelectMany(p => p.Highlights).Select(h => h.Id).ToHashSet());
            var next = UpdateSemanticVersion.Parse("1.6.3");
            var upgraded = installed.Observe(next, existingInstallation: true);
            var page = upgraded.Pages(next, new(ShowRaceSummary: summary, ShowTrackEnrollment: enrollment), unseenOnly: true).Single();
            Assert.AreEqual(next.Value, page.Version.Value);
            Assert.AreEqual("", page.ReleaseName);
            Assert.AreEqual(title, page.Highlights[0].Title);
            Assert.AreEqual(action, page.Highlights[1].ActionLabel);
            CollectionAssert.AreEqual(new[] {
                summary ? WhatsNewAction.PreviewRaceSummary : WhatsNewAction.ConfigureRaceSummary,
                enrollment ? WhatsNewAction.PreviewEnrollment : WhatsNewAction.ConfigureEnrollment,
                WhatsNewAction.OpenSeasonal
            }, page.Highlights.Select(item => item.Action).ToArray());
            var window = ShowWindow([page], summary ? 520 : 960);
            try
            {
                Assert.AreEqual(next.Value, VersionHeading(window).Text);
                var viewport = Descendants<ScrollViewer>(window).First();
                Assert.AreEqual(0, viewport.ScrollableWidth, .5);
                var buttons = Descendants<Button>(viewport).ToArray();
                CollectionAssert.AreEqual(page.Highlights.Select(h => h.ActionLabel).ToArray(),
                    buttons.Select(AutomationProperties.GetName).ToArray());
                Capture(window, $"whats-new-163-{language}-{summary}.png");
                var selected = summary ? 0 : 1;
                Click(buttons[selected]);
                Assert.AreEqual(page.Highlights[selected].Action, window.SelectedAction);
            }
            finally { window.Owner?.Close(); }
            var seen = upgraded.RecordShown(next, page.Highlights.Select(item => item.Id).ToHashSet());
            Assert.HasCount(0, seen.Pages(next, new(), unseenOnly: true));
        }
        finally { AppLocalization.UseLanguage(previous); }
    });

    [TestMethod]
    public void OriginalStartupSettingsPreserveAcknowledgedCardsAndDoNotConsumePendingOnes()
    {
        var original = WhatsNewStartupState.Restore(Preview.Value, "", null);
        Assert.IsTrue(original.ShownIds.SetEquals(["seasonalFinish", "seasonalProgress", "formula"]));
        Assert.HasCount(0, WhatsNewStartupState.Restore(Preview.Value, Preview.Value, null).ShownIds);
        var saved = WhatsNewStartupState.Restore(Preview.Value, "", """["map","map","formula"]""");
        Assert.IsTrue(saved.ShownIds.SetEquals(["map", "formula"]));
    }

    [TestMethod]
    [DataRow("zh-Hans", false, 960, "配置赛后确认", "打开季节赛", "设置 HUD", 0)]
    [DataRow("zh-Hans", true, 960, "预览弹窗", "打开季节赛", "设置 HUD", 0)]
    [DataRow("en", false, 520, "Configure confirmation", "Open Festival Playlist", "Configure HUD", 2)]
    [DataRow("en", true, 960, "Preview popup", "Open Festival Playlist", "Configure HUD", 1)]
    public void WindowUsesLocalizedGuidanceAndSharedScreenshotResources(
        string language, bool enabled, int width, string confirmationLabel, string playlistLabel,
        string formulaLabel, int actionIndex) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage(language);
        var page = WhatsNewCatalog.PagesThrough(Preview, new(Enabled: enabled))[0];
        var cards = page.Highlights;
        Assert.HasCount(3, cards);
        Assert.AreEqual("seasonal-finish.png", cards[0].Screenshot!.FileName);
        Assert.AreEqual("seasonal-progress.png", cards[1].Screenshot!.FileName);
        Assert.IsNull(cards[1].Enabled);
        Assert.AreEqual("formula-lap.png", cards[2].Screenshot!.FileName);
        Assert.AreEqual("formula-dashboard.png", cards[2].SecondaryScreenshot!.FileName);
        Assert.IsNull(cards[2].Enabled);

        var window = ShowWindow([page], width);
        Assert.IsTrue(ButtonById(window, "done").IsVisible);
        Assert.IsFalse(ButtonById(window, "previous").IsVisible);
        Assert.IsFalse(ButtonById(window, "next").IsVisible);
        Assert.IsFalse(Indicators(window).IsVisible);
        Assert.IsTrue(ButtonById(window, "close").IsVisible);
        var viewport = Descendants<ScrollViewer>(window).First();
        var heading = VersionHeading(window);
        Assert.AreEqual(Preview.Value, heading.Text);
        var headingPosition = heading.TranslatePoint(new Point(), window);
        Assert.IsTrue(headingPosition.Y < viewport.TranslatePoint(new Point(), window).Y);
        Assert.IsTrue(heading.FontSize > 24);
        Assert.AreEqual(0, viewport.ScrollableWidth, .5);
        if (width >= 960) Assert.AreEqual(0, viewport.ScrollableHeight, .5);
        var images = Descendants<Image>(viewport).ToArray();
        CollectionAssert.AreEqual(new[] { 350, 850, 750, 1500 },
            images.Select(image => ((BitmapSource)image.Source).PixelWidth).ToArray());

        var actions = Descendants<Button>(viewport).ToArray();
        CollectionAssert.AreEqual(new[] { confirmationLabel, playlistLabel, formulaLabel },
            actions.Select(AutomationProperties.GetName).ToArray());
        if (width < 960)
        {
            viewport.ScrollToEnd();
            window.UpdateLayout();
            Assert.AreEqual(headingPosition, heading.TranslatePoint(new Point(), window));
            var formulaButton = actions[2];
            var top = formulaButton.TranslatePoint(new Point(), viewport).Y;
            Assert.IsTrue(top >= 0 && top + formulaButton.ActualHeight <= viewport.ActualHeight);
        }
        Capture(window, $"whats-new-{language}-{enabled}.png");
        actions[actionIndex].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.IsFalse(window.IsVisible);
        var expectedAction = actionIndex switch
        {
            0 => enabled ? WhatsNewAction.PreviewSeasonalFinish : WhatsNewAction.ConfigureSeasonalFinish,
            1 => WhatsNewAction.OpenSeasonal,
            _ => WhatsNewAction.ConfigureFormulaHud
        };
        Assert.AreEqual(expectedAction, window.SelectedAction);
    });

    [TestMethod]
    [DataRow("zh-Hans", 960)]
    [DataRow("en", 960)]
    [DataRow("en", 520)]
    public void PagerHidesEndArrowsAndOnlyRecordsVisitedPages(string language, int width) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage(language);
        var pages = WhatsNewCatalog.PagesThrough(Release, new());
        var window = ShowWindow(pages, width);
        var next = ButtonById(window, "next");
        var previous = ButtonById(window, "previous");
        var done = ButtonById(window, "done");
        var close = ButtonById(window, "close");
        var dots = Indicators(window);
        Assert.AreEqual(pages.Count, dots.Children.Count);
        CollectionAssert.AreEqual(pages.Select(page => page.Version.Value).ToArray(),
            dots.Children.Cast<Button>().Select(dot => dot.ToolTip).ToArray());
        Assert.IsFalse(previous.IsVisible);
        Assert.IsFalse(done.IsVisible);
        Assert.IsTrue(next.IsVisible && close.IsVisible);
        Assert.IsTrue(window.ShownIds.SetEquals(pages[0].Highlights.Select(item => item.Id)));
        var height = window.ActualHeight;
        Capture(window, $"whats-new-{language}-first-{width}.png");

        Click(next);
        Assert.IsTrue(previous.IsVisible && next.IsVisible && close.IsVisible);
        Assert.AreEqual(height, window.ActualHeight, 1);
        Assert.AreEqual("1.6.0", VersionHeading(window).Text);
        Assert.IsTrue(Descendants<TextBlock>(window).Any(text => text.IsVisible && text.Text == (language == "en" ? "Map Update" : "地图更新")));
        Click(previous);
        Assert.IsFalse(previous.IsVisible);
        Click(close);
        Assert.IsFalse(window.IsVisible);
        Assert.IsTrue(window.ShownIds.SetEquals(pages.Take(2).SelectMany(page => page.Highlights).Select(item => item.Id)));

        window = ShowWindow(pages, width);
        next = ButtonById(window, "next");
        for (var index = 1; index < pages.Count; index++)
        {
            Click(next);
            var page = pages[index];
            var active = Descendants<ScrollViewer>(window).Single(view => view.IsVisible);
            var previews = Descendants<Image>(active).Where(image => image.IsVisible).ToArray();
            Assert.HasCount(page.Highlights.Count, previews, $"Each {page.Version} highlight should show an application screenshot.");
            Assert.IsTrue(previews.All(preview => preview.Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 }));
            Capture(window, $"whats-new-{language}-{page.Version.Value}-{width}.png");
        }
        Assert.IsFalse(next.IsVisible);
        Assert.IsTrue(ButtonById(window, "previous").IsVisible && ButtonById(window, "close").IsVisible);
        done = ButtonById(window, "done");
        Assert.IsTrue(done.IsVisible);
        Assert.AreEqual(language == "en" ? "Done" : "完成", done.Content);
        var lastView = Descendants<ScrollViewer>(window).Single(view => view.IsVisible);
        Assert.AreEqual(0, lastView.ScrollableHeight, .5);
        if (width == 960)
            Assert.IsTrue(Descendants<Image>(lastView).First().ActualWidth > 500, "Wide captures should use the full row.");
        Capture(window, $"whats-new-{language}-last-{width}.png");
        Click(done);
        Assert.IsFalse(window.IsVisible);
        Assert.IsTrue(window.ShownIds.SetEquals(pages.SelectMany(page => page.Highlights).Select(item => item.Id)));
    });

    [TestMethod]
    public void ClickingPageDotsJumpsDirectlyAndKeepsSkippedPagesUnseen() => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage("en");
        var pages = WhatsNewCatalog.PagesThrough(Release, new());
        var window = ShowWindow(pages, 520);
        var dots = Indicators(window).Children.Cast<Button>().ToArray();
        var last = dots[^1];
        Assert.IsTrue(last.IsTabStop && last.Focusable);
        Assert.AreEqual($"View {pages[^1].Version.Value}", AutomationProperties.GetName(last));

        Click(last);
        Assert.AreEqual(pages[^1].Version.Value, VersionHeading(window).Text);
        Assert.AreEqual("Current page", AutomationProperties.GetItemStatus(last));
        Assert.AreEqual("", AutomationProperties.GetItemStatus(dots[0]));
        Assert.IsFalse(ButtonById(window, "next").IsVisible);
        Assert.IsTrue(ButtonById(window, "done").IsVisible);
        Assert.IsTrue(window.ShownIds.SetEquals(pages[0].Highlights.Concat(pages[^1].Highlights).Select(item => item.Id)));

        Click(dots[0]);
        Assert.AreEqual(pages[0].Version.Value, VersionHeading(window).Text);
        Assert.AreEqual("Current page", AutomationProperties.GetItemStatus(dots[0]));
        Assert.IsFalse(ButtonById(window, "previous").IsVisible);
        Assert.IsTrue(ButtonById(window, "next").IsVisible);
        Click(ButtonById(window, "close"));
    });

    [TestMethod]
    [DataRow(960)]
    [DataRow(520)]
    public void SparsePagesUseMoreRoomForPreviewsAndAFocusedSinglePageFits(int width) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage("zh-Hans");
        var pages = WhatsNewCatalog.PagesThrough(Release, new());
        var pair = pages[1];
        var window = ShowWindow([pages[0], pair], width);
        var footer = Indicators(window);
        var footerPosition = footer.TranslatePoint(new Point(), window);
        var listHeight = window.ActualHeight;
        Click(ButtonById(window, "next"));

        var viewport = Descendants<ScrollViewer>(window).Single(view => view.IsVisible);
        var map = Descendants<Image>(viewport).First();
        Assert.IsTrue(map.ActualHeight >= 150, "A short page can give the map more than the compact preview height.");
        Assert.AreEqual(0, viewport.ScrollableWidth, .5);
        Assert.AreEqual(footerPosition, footer.TranslatePoint(new Point(), window));
        Assert.AreEqual(listHeight, window.ActualHeight, .5);
        Capture(window, $"whats-new-pair-{width}.png");
        Click(ButtonById(window, "close"));

        var single = pages[0] with { Highlights = [pages[0].Highlights[2]] };
        window = ShowWindow([single], width);
        viewport = Descendants<ScrollViewer>(window).Single(view => view.IsVisible);
        var media = Descendants<Image>(viewport).ToArray();
        Assert.HasCount(2, media);
        Assert.IsTrue(media[1].ActualWidth > 320, "The larger dashboard preview should use the full content column.");
        Assert.IsTrue(window.ActualHeight < listHeight, "A standalone feature should only reserve the height it needs.");
        Assert.AreEqual(0, viewport.ScrollableHeight, .5);
        Assert.AreEqual(0, viewport.ScrollableWidth, .5);
        Assert.IsTrue(ButtonById(window, "done").IsVisible);
        Capture(window, $"whats-new-single-{width}.png");
        Click(ButtonById(window, "done"));
    });

    private static WhatsNewWindow ShowWindow(IReadOnlyList<WhatsNewPage> pages, int width)
    {
        var owner = new Window
        {
            Width = width, Height = 800, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false
        };
        owner.Show();
        var window = new WhatsNewWindow(owner, pages, reduceMotion: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowActivated = false
        };
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        return window;
    }

    private static Button ButtonById(WhatsNewWindow window, string id) =>
        Descendants<Button>(window).Single(button => AutomationProperties.GetAutomationId(button) == $"whats-new-{id}");

    private static WrapPanel Indicators(WhatsNewWindow window) =>
        Descendants<WrapPanel>(window).Single(panel => AutomationProperties.GetAutomationId(panel) == "whats-new-page-indicators");

    private static TextBlock VersionHeading(WhatsNewWindow window) =>
        Descendants<TextBlock>(window).Single(text => text.IsVisible &&
            AutomationProperties.GetAutomationId(text) == "whats-new-page-version");

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        button.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("LAZYFORZA_WHATS_NEW_QA") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        var size = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.ActualWidth), (int)Math.Ceiling(size.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(size);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(output, name));
        encoder.Save(stream);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T element) yield return element;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
