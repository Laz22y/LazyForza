using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using LazyForza.Seasonal;
using LazyForza.Overlay;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    internal async Task CaptureSeasonalQaAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var (language, width, height) in new[]
        {
            ("zh-Hans", 1440, 900),
            ("en", 1720, 640),
            ("en", 1100, 720),
            ("zh-Hans", 960, 640),
            ("en", 800, 1000)
        })
        {
            WindowState = WindowState.Normal;
            MinWidth = Math.Min(MinWidth, width);
            Width = width;
            Height = height;
            AppLocalization.UseLanguage(language);
            PopulateNavigation();
            if (navigation.Children[0] is not ListBox primary || primary.Items[^1] is not ListBoxItem { Tag: SeasonalPageId })
                throw new InvalidOperationException("The playlist must be the last item in the upper navigation.");
            navigation.SelectedIndex = SeasonalPageId;
            RenderSelectedPage();
            await (seasonalCatalog ??= seasonalSource.LoadAsync(lifetimeCancellation.Token));
            await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ApplicationIdle);
            if (content.Content is not ScrollViewer { Content: Viewbox { Child: SeasonalPage page } } viewport)
                throw new InvalidOperationException("Seasonal navigation did not open the playlist.");
            await Task.Delay(800);
            var fileName = $"seasonal-{language}-{width}x{height}";
            CaptureVisual(this, Path.Combine(directory, fileName + ".png"));
            if (width is 1440 or 800)
            {
                var gallery = page.CreateSeriesGallery(this);
                gallery.Show();
                try
                {
                    await Task.Delay(750);
                    CaptureVisual(gallery.Surface, Path.Combine(directory, fileName + "-series-gallery.png"));
                }
                finally { gallery.Close(); }
            }
            if (width == 1440)
            {
                page.Select(7, 3);
                await Task.Delay(450);
                var routes = RoutePreviewButton.Descendants(page).OfType<RoutePreviewButton>().Skip(1).First();
                routes.Open();
                await Task.Delay(330);
                CaptureVisual(routes.PopupContent, Path.Combine(directory, "seasonal-zh-Hans-championship-routes.png"));
                routes.Close(immediate: true);
            }
            if (viewport.ScrollableHeight > 0)
            {
                viewport.ScrollToEnd();
                await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ApplicationIdle);
                CaptureVisual(this, Path.Combine(directory, fileName + "-bottom.png"));
            }
            if (width == 800)
            {
                viewport.ScrollToTop();
                page.Select(1, 0);
                await Task.Delay(550);
                CaptureVisual(this, Path.Combine(directory, fileName + "-history.png"));
                viewport.ScrollToEnd();
                await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ApplicationIdle);
                CaptureVisual(this, Path.Combine(directory, fileName + "-history-bottom.png"));
            }
        }
        await CaptureSeasonalCompletionQaAsync(directory);
    }

    private async Task CaptureSeasonalCompletionQaAsync(string directory)
    {
        var catalog = await (seasonalCatalog ??= seasonalSource.LoadAsync(lifetimeCancellation.Token));
        var sampleSeries = catalog.Series.First(series => series.Number == 7);
        var spring = sampleSeries.Seasons[3];
        var sampleClock = spring.Start.AddDays(4);
        var ledger = SeasonalCompletionLedger.InMemory();
        var earlierWeeks = sampleSeries.Seasons.Take(3).SelectMany((week, index) =>
            SeasonalProgress.Bind(week.Events.Where(e => e.Type != "Daily Challenge"), sampleSeries.Number, (SeasonalScope)index, week.Start)
                .Where(e => e.Points > 0).Take(5));
        var completed = SeasonalProgress.Bind(spring.Events, sampleSeries.Number, SeasonalScope.Spring, spring.Start)
            .Where(e => e.Type is "Championship" or "Horizon Life - The Trial" or "PR Stunt - Speed Trap");
        ledger.Set(earlierWeeks.Concat(completed).Where(e => e.ProgressKey.HasValue).Select(e => e.ProgressKey!.Value), true, sampleClock);
        var perfectHistory = catalog.Series.Last(series => series.Number < sampleSeries.Number);
        ledger.Set(SeasonalProgress.BindSeries(perfectHistory).Where(e => e.ProgressKey.HasValue).Select(e => e.ProgressKey!.Value), true, sampleClock);

        AppLocalization.UseLanguage("zh-Hans");
        Width = 1500; Height = 1000;
        var page = new SeasonalPage(catalog, () => sampleClock, SeasonalUnitSystem.Metric, _ => { }, false, ledger, seasonalCovers);
        content.Content = page.CreateViewport();
        await Task.Delay(750);
        CaptureVisual(this, Path.Combine(directory, "seasonal-completion-zh-Hans.png"));
        page.Select(perfectHistory.Number, 0);
        var gallery = page.CreateSeriesGallery(this);
        gallery.Show();
        try
        {
            await Task.Delay(750);
            CaptureVisual(gallery.Surface, Path.Combine(directory, "seasonal-series-viewing-and-perfect.png"));
        }
        finally { gallery.Close(); }
        page.Select(sampleSeries.Number, 3);
        await Task.Delay(450);
        var undoMode = RoutePreviewButton.Descendants(page).OfType<Button>().First(button => button.Content as string == "选择撤销已完成项");
        undoMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var mark = RoutePreviewButton.Descendants(page).OfType<Button>().First(button =>
            AutomationProperties.GetName(button).EndsWith(" 撤销", StringComparison.Ordinal));
        mark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(300);
        CaptureVisual(this, Path.Combine(directory, "seasonal-completion-undo-zh-Hans.png"));
        Width = 960; Height = 800;
        await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ApplicationIdle);
        CaptureVisual(this, Path.Combine(directory, "seasonal-completion-undo-narrow.png"));
        OverlayCoordinator.CaptureSeasonalFinishPng(Path.Combine(directory, "seasonal-finish-flow.png"));
        OverlayCoordinator.CaptureSeasonalFinishPng(Path.Combine(directory, "seasonal-finish-saved.png"), saved: true);
    }
}
