using LazyForza.Seasonal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LazyForza.SeasonalPreview;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static LazyForza.SeasonalPreview.Tests.RefreshTransitionTests;

namespace LazyForza.SeasonalPreview.Tests;

[TestClass]
public sealed class SeasonalPageRefreshTests
{
    [DataTestMethod]
    [DataRow(-1, 0)]
    [DataRow(0, 0)]
    [DataRow(86399, 0)]
    [DataRow(86400, 1)]
    [DataRow(259200, 3)]
    [DataRow(1209600, 6)]
    public void DailyDefaultUsesMostRecentlyUnlockedItem(int elapsedSeconds, int expected)
    {
        var start = new DateTimeOffset(2026, 11, 12, 22, 30, 0, TimeSpan.FromHours(8));
        Assert.AreEqual(expected, SeasonalPage.DefaultDailyIndex(start, start.AddSeconds(elapsedSeconds), 7));
    }

    [TestMethod]
    public void SparseCatalogRemovesPreviousRacesAndPersistsSelectedUnits() => InWindow((_, host) =>
    {
        var start = new DateTimeOffset(2027, 3, 4, 14, 30, 0, TimeSpan.Zero);
        var weeks = Enumerable.Range(0, 4).Select(i => new
        {
            start = start.AddDays(i * 7), end = start.AddDays((i + 1) * 7),
            events = i == 0 ? new[] { new { type = "Championship", name = "Alpine sprint", points = 5 } } : []
        });
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, series = new[] { new { number = 30, name = "Next", seasons = weeks, shared = Array.Empty<object>() } }
        });
        using var stream = new System.IO.MemoryStream(bytes);
        SeasonalUnitSystem? saved = null;
        var page = new SeasonalPage(SeasonalCatalog.Read(stream), () => start, SeasonalUnitSystem.Metric, v => saved = v, english: true);
        host.Children.Add(page);
        PumpUntil(() => Texts(page).Any(t => t.Text == "Championship"));
        Assert.IsTrue(Texts(page).Any(t => t.Text == "Alpine sprint"));
        var history = Descendants<SeasonalSeriesButton>(page).Single();
        var picker = Descendants<SeasonalPicker>(page).Single(p => p.Name == "UnitPicker");
        Assert.IsTrue(Texts(history).Any(t => t.Text == "S30 · Next"));
        Assert.IsFalse(Descendants<Border>(history).Any(border => border.Background is ImageBrush));
        Assert.AreEqual(SeasonalUnitSystem.Metric, picker.SelectedValue);
        Assert.IsNull(saved);
        picker.SelectedValue = SeasonalUnitSystem.Imperial;
        Assert.AreEqual(SeasonalUnitSystem.Imperial, saved);
        var label = (TextBlock)picker.Template.FindName("Label", picker);
        PumpUntil(() => label.Text == "Imperial");
        page.SetUnits(SeasonalUnitSystem.Metric);
        Assert.AreEqual(SeasonalUnitSystem.Metric, picker.SelectedValue);
        Assert.AreEqual(SeasonalUnitSystem.Imperial, saved);
        page.Select(30, 1);
        Assert.IsFalse(Texts(page).Any(t => t.Text == "Alpine sprint"));
    });

    [TestMethod]
    public void SeriesGalleryUsesRecordedPointsAndOpensHistoryInSummer() => InWindow((window, host) =>
    {
        window.Width = 960;
        window.Height = 640;
        var catalog = SeasonalCatalog.Bundled();
        var active = catalog.Series[^1];
        var previous = catalog.Series[^2];
        var now = active.Seasons[1].Start.AddDays(1);
        var ledger = SeasonalCompletionLedger.InMemory();
        var summer = previous.Seasons[0];
        var recorded = SeasonalProgress.Bind(summer.Events, previous.Number, SeasonalScope.Summer, summer.Start)
            .First(item => item.ProgressKey.HasValue);
        ledger.Set([recorded.ProgressKey!.Value], true, now);
        var covers = new SeasonalCoverSource(AppContext.BaseDirectory, allowRemote: false);
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, true, ledger, covers);
        var blue = new SolidColorBrush(Colors.DeepSkyBlue);
        window.Resources["AccentBrush"] = blue;
        host.Children.Add(page);
        PumpUntil(() => Descendants<SeasonalSeriesButton>(page).Any(button => button.IsLoaded));
        var launcher = Descendants<SeasonalSeriesButton>(page).Single();
        var sweep = Descendants<Rectangle>(launcher).Single(e => e.Name == "SeriesSweep");
        Assert.AreSame(blue, sweep.Fill);
        blue.Color = Colors.MediumPurple;
        Assert.AreEqual(Colors.MediumPurple, ((SolidColorBrush)sweep.Fill).Color);
        var green = new SolidColorBrush(Colors.MediumSeaGreen);
        window.Resources["AccentBrush"] = green;
        Assert.AreSame(green, sweep.Fill);
        PumpUntil(() => Descendants<Border>(launcher).Any(border => border.Background is ImageBrush));
        Assert.AreEqual("Autumn", SelectedSeason());

        Choose(previous.Number, card =>
        {
            var score = SeasonalProgress.ScoreSeries(previous, ledger);
            Assert.AreEqual((long)recorded.Points!.Value, score.Points);
            Assert.IsTrue(Texts(card).Any(t => t.Text == $"{score.Points} / {score.TotalPoints}"));
            PumpUntil(() => Descendants<Border>(card).Any(border => border.Background is ImageBrush));
        });
        Assert.AreEqual("Summer", SelectedSeason());
        page.Select(previous.Number, 2);
        Assert.AreEqual("Winter", SelectedSeason());
        Choose(active.Number);
        Assert.AreEqual("Autumn", SelectedSeason());

        string SelectedSeason() => AutomationProperties.GetName(Descendants<Button>(page)
            .Single(button => AutomationProperties.GetItemStatus(button) == "Selected"));

        void Choose(int number, Action<Button>? inspect = null)
        {
            var selection = window.Dispatcher.InvokeAsync(() =>
            {
                var gallery = window.OwnedWindows.OfType<SeasonalSeriesGallery>().Single();
                try
                {
                    var card = Descendants<Button>(gallery.Surface).Single(b => b.Tag is int value && value == number);
                    inspect?.Invoke(card);
                    card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (gallery.IsVisible) gallery.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => selection.Task.IsCompleted);
            selection.Task.GetAwaiter().GetResult();
        }
    });

    [TestMethod]
    public void SeriesGalleryHighlightsViewingAndColorsFullScoresGold() => InWindow((window, _) =>
    {
        var sample = SeasonalCatalog.Bundled().Series.Take(3).ToArray();
        var viewing = sample[0].Number;
        var active = sample[1].Number;
        var empty = sample[2].Number;
        var scores = new Dictionary<int, SeasonalScore> { [viewing] = new(4, 5), [active] = new(5, 5), [empty] = new(0, 0) };
        var gallery = new SeasonalSeriesGallery(window, sample, viewing, active, true, item => scores[item.Number], _ => { });
        var accent = new SolidColorBrush(Colors.MediumPurple);
        gallery.Resources["AccentBrush"] = accent;
        gallery.Show();
        try
        {
            PumpUntil(() => Descendants<Button>(gallery.Surface).Count(card => card.Tag is int) == sample.Length);
            var viewingCard = Card(viewing);
            Assert.AreEqual("Viewing", AutomationProperties.GetItemStatus(viewingCard));
            Assert.IsTrue(Descendants<System.Windows.Shapes.Path>(viewingCard).Any(path => path.Name == "ViewingSeriesIcon"));
            Assert.IsFalse(Texts(viewingCard).Any(text => text.Text.Contains('✓')));
            Assert.IsFalse(Descendants<System.Windows.Shapes.Path>(Card(active)).Any(path => path.Name == "ViewingSeriesIcon"));
            Assert.IsTrue(Texts(Card(active)).Any(text => text.Text == "Active"));

            var viewingEdge = Edge(viewing);
            var activeEdge = Edge(active);
            var hoverEdge = Edge(empty);
            Assert.AreSame(accent, viewingEdge.BorderBrush);
            Assert.AreEqual(hoverEdge.BorderThickness, activeEdge.BorderThickness);
            Assert.IsTrue(viewingEdge.BorderThickness.Left > hoverEdge.BorderThickness.Left);
            var glow = Descendants<Border>(viewingCard).Single(border => border.Name == "ViewingSeriesGlow");
            Assert.AreSame(accent, glow.BorderBrush);
            Assert.IsFalse(Descendants<Border>(Card(active)).Any(border => border.Name == "ViewingSeriesGlow"));
            Card(empty).RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            Assert.IsTrue(viewingEdge.Opacity > activeEdge.Opacity && viewingEdge.Opacity > hoverEdge.Opacity && hoverEdge.Opacity > 0);

            var rail = Rail(viewing);
            var points = Texts(viewingCard).Single(text => text.Text == "4 / 5");
            var gold = Color.FromRgb(243, 201, 95);
            Assert.AreSame(accent, rail.Foreground);
            Assert.AreSame(accent, points.Foreground);
            Assert.AreEqual(gold, ((SolidColorBrush)Rail(active).Foreground).Color);
            Assert.AreEqual(gold, ((SolidColorBrush)Texts(Card(active)).Single(text => text.Text == "5 / 5").Foreground).Color);
            Assert.AreNotEqual(gold, ((SolidColorBrush)Rail(empty).Foreground).Color);
            Assert.AreNotEqual(gold, ((SolidColorBrush)Texts(Card(empty)).Single(text => text.Text == "0 / 0").Foreground).Color);
            scores[viewing] = new(5, 5);
            gallery.UpdateScores();
            Assert.AreEqual(gold, ((SolidColorBrush)rail.Foreground).Color);
            Assert.AreEqual(gold, ((SolidColorBrush)points.Foreground).Color);
            scores[viewing] = new(4, 5);
            gallery.UpdateScores();
            Assert.AreSame(accent, rail.Foreground);
            Assert.AreSame(accent, points.Foreground);
        }
        finally { gallery.Close(); }

        Button Card(int number) => Descendants<Button>(gallery.Surface).Single(card => card.Tag is int value && value == number);
        ProgressBar Rail(int number) => Descendants<ProgressBar>(Card(number)).Single();
        Border Edge(int number) => Descendants<Border>(Card(number)).Single(border => border.Name == "SeriesHighlight");
    });

    [TestMethod]
    public void LivePageRollsOverAndKeepsManuallySelectedHistory() => InWindow((_, host) =>
    {
        var catalog = SeasonalCatalog.Bundled();
        var weeks = catalog.Series[^1].Seasons;
        var now = weeks[1].End.AddSeconds(-1);
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, english: true);
        host.Children.Add(page);
        PumpUntil(() => Texts(page).Any(t => t.Text == "Red vs. Blue"));
        now = weeks[2].Start;
        var trial = weeks[2].Events.Single(e => e.Type == "Horizon Life - The Trial");
        PumpUntil(() => Texts(page).Any(t => t.Text == (trial.EnglishName ?? trial.Name)));
        Assert.IsFalse(Texts(page).Any(t => t.Text == "Red vs. Blue"));
        page.Select(7, 1);
        PumpUntil(() => Texts(page).Any(t => t.Text == "Red vs. Blue"));
        now = weeks[3].Start;
        // Reload synchronously runs the same clock update as the one-second timer.
        host.Children.Remove(page);
        host.Children.Add(page);
        PumpUntil(() => page.IsLoaded);
        Assert.IsTrue(Texts(page).Any(t => t.Text == "Red vs. Blue"));
    });

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HistoricalDateRangesShowTheYearAndBothYearsWhenTheyDiffer(bool english) => InWindow((_, host) =>
    {
        var start = new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.FromHours(8));
        var weeks = Enumerable.Range(0, 4).Select(i => new
        {
            start = start.AddDays(i * 7), end = start.AddDays((i + 1) * 7),
            events = new[] { new { type = "Daily Challenge", name = $"Challenge {i + 1}", points = 1 } }
        });
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            series = new[] { new { number = 32, name = "Year boundary", seasons = weeks, shared = Array.Empty<object>() } }
        });
        using var stream = new System.IO.MemoryStream(bytes);
        var page = new SeasonalPage(SeasonalCatalog.Read(stream), () => start.AddDays(29), SeasonalUnitSystem.Metric, _ => { }, english);
        page.Select(32, 0);
        host.Children.Add(page);
        PumpUntil(() => Texts(page).Count(t => t.Text == "2026.12.31 — 2027.01.07") == 3);
        Assert.IsTrue(Texts(page).Any(t => t.Text == "2026.12.31 — 2027.01.28"));

        page.Select(32, 1);
        PumpUntil(() => Texts(page).Count(t => t.Text == "2027.01.07 — 01.14") == 3);
    });

    [TestMethod]
    public void DailyOnlyChangesOnSelectionWhileWeeklyStillRotates() => InWindow((_, host) =>
    {
        var page = Mount(host);
        var slots = Descendants<MotionSlot>(page);
        var daily = slots.Single(s => s.Name == "DailyChallenge");
        var weekly = slots.Single(s => s.Name == "WeeklyChapter");
        Assert.IsFalse(daily.AutoRotate); Assert.IsTrue(weekly.AutoRotate);
        Assert.AreEqual(3, daily.Index);
        daily.AdvanceRotation(TimeSpan.FromMinutes(5));
        Assert.AreEqual(3, daily.Index); Assert.AreEqual(0d, daily.Elapsed);
        daily.Select(1); PumpUntil(() => !daily.IsChanging);
        daily.AdvanceRotation(TimeSpan.FromMinutes(5));
        Assert.AreEqual(1, daily.Index); Assert.AreEqual(0d, daily.Elapsed);
        if (SystemParameters.ClientAreaAnimation)
        {
            var next = (weekly.Index + 1) % 4;
            weekly.AdvanceRotation(TimeSpan.FromSeconds(7));
            PumpUntil(() => !weekly.IsChanging);
            Assert.AreEqual(next, weekly.Index);
        }
    });

    [TestMethod]
    public void UnitChangesKeepSelectionsInstancesAndRotationProgress() => InWindow((_, host) =>
    {
        var page = Mount(host);
        var slots = Descendants<MotionSlot>(page);
        var weekly = slots.Single(s => s.Name == "WeeklyChapter");
        var daily = slots.Single(s => s.Name == "DailyChallenge");
        weekly.Select(3); daily.Select(5);
        PumpUntil(() => !weekly.IsChanging && !daily.IsChanging);
        if (SystemParameters.ClientAreaAnimation) PumpUntil(() => slots.Any(s => s.Elapsed > 0));
        var hold = new object(); foreach (var slot in slots) slot.Hold(hold, true);
        var states = slots.Select(s => (s.Index, s.Elapsed)).ToArray();
        var cards = Descendants<PreviewCard>(page); var lights = Descendants<RaceLight>(page);
        var dailyContent = daily.Current;
        if (SystemParameters.ClientAreaAnimation) Assert.IsTrue(states.Any(s => s.Elapsed > 0));

        page.SetUnits(SeasonalUnitSystem.Imperial);
        PumpUntil(() => Texts(page).Any(t => t.Text == "行驶10.0 mi"));
        CollectionAssert.AreEqual(slots, Descendants<MotionSlot>(page));
        CollectionAssert.AreEqual(cards, Descendants<PreviewCard>(page));
        CollectionAssert.AreEqual(lights, Descendants<RaceLight>(page));
        CollectionAssert.AreEqual(states, slots.Select(s => (s.Index, s.Elapsed)).ToArray());
        Assert.AreSame(dailyContent, daily.Current);
        Assert.AreEqual(3, weekly.Index); Assert.AreEqual(5, daily.Index);
        AssertChromeOpaque(page, cards);

        page.SetUnits(SeasonalUnitSystem.Metric); page.SetUnits(SeasonalUnitSystem.Imperial); page.SetUnits(SeasonalUnitSystem.Metric);
        PumpUntil(() => Texts(page).Any(t => t.Text == "行驶16.1 km"));
        CollectionAssert.AreEqual(states, slots.Select(s => (s.Index, s.Elapsed)).ToArray());
        Assert.AreSame(dailyContent, daily.Current);
        foreach (var slot in slots) slot.Hold(hold, false);
    });

    [TestMethod]
    public void SeasonChangesKeepFramesAndUnchangedSharedContentVisible() => InWindow((_, host) =>
    {
        var page = Mount(host);
        var cards = Descendants<PreviewCard>(page);
        var monthlyName = Texts(page).Single(t => t.Text == "霜山环道赛");
        var rewards = cards.Single(card => card.Name == "PlaylistRewards");
        var seriesReward = Texts(rewards).Single(t => t.Text == "2016 Honda S660 Alpha");
        var detailBackground = Descendants<Border>(page).Single(b => Equals(b.Tag, "DailyDetailBackground"));
        var nonOpaqueFrame = false;
        EventHandler inspect = (_, _) => nonOpaqueFrame |= cards.Any(c => !IsOpaqueToPage(c, page)) || !IsOpaqueToPage(detailBackground, page);
        CompositionTarget.Rendering += inspect;
        try
        {
            page.Select(7, 2);
            AssertChromeOpaque(page, cards);
            PumpUntil(() => !Descendants<ContentRegion>(page).Any(r => r.IsChanging));
            CollectionAssert.AreEqual(cards, Descendants<PreviewCard>(page));
            Assert.AreSame(monthlyName, Texts(page).Single(t => t.Text == "霜山环道赛"));
            Assert.AreSame(seriesReward, Texts(rewards).Single(t => t.Text == "2016 Honda S660 Alpha"));
            Assert.IsFalse(nonOpaqueFrame, "A card background faded during a content refresh.");
            Assert.AreEqual(1d, monthlyName.Opacity); Assert.AreEqual(1d, seriesReward.Opacity);
        }
        finally { CompositionTarget.Rendering -= inspect; }
    });

    [TestMethod]
    public void RaceRotationKeepsCardAndLightWhenCategoryIsUnchanged() => InWindow((_, host) =>
    {
        var slot = new MotionSlot(3, i =>
        {
            var card = Visuals.Panel(Visuals.Text($"Race {i}")); card.SetRaceType("公路"); return card;
        });
        host.Children.Add(slot); PumpUntil(() => slot.IsLoaded);
        var original = (PreviewCard)slot.Current!; var light = Descendants<RaceLight>(slot).Single();
        slot.Select(1); slot.Select(2);
        Assert.AreEqual(1d, original.Opacity);
        PumpUntil(() => !slot.IsChanging);
        Assert.AreEqual(2, slot.Index); Assert.AreSame(original, slot.Current);
        Assert.AreSame(light, Descendants<RaceLight>(slot).Single());
        Assert.IsTrue(Texts(slot).Any(t => t.Text == "Race 2"));
    });

    [TestMethod]
    public void ResizingPlaylistReflowsCardsAndKeepsSelection() => InWindow((window, host) =>
    {
        var catalog = SeasonalCatalog.Bundled();
        var now = catalog.Series[^1].Seasons[1].Start.AddDays(3);
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Imperial, _ => { }, english: true);
        var viewport = page.CreateViewport();
        host.Children.Add(viewport);
        window.Width = 1440;
        window.Height = 540;
        var board = (Canvas)page.Content;
        PumpUntil(() => board.ActualWidth > 1000 && viewport.ScrollableHeight > 0);

        var daily = Descendants<MotionSlot>(page).Single(slot => slot.Name == "DailyChallenge");
        var weekly = Descendants<MotionSlot>(page).Single(slot => slot.Name == "WeeklyChapter");
        daily.Select(0);
        weekly.Select(0);
        PumpUntil(() => daily.Index == 0 && weekly.Index == 0);
        var dailyCard = board.Children.Cast<FrameworkElement>()
            .Single(child => Descendants<MotionSlot>(child).Contains(daily));
        var mark = Descendants<Button>(dailyCard).First(button => button.Name == "SeasonalCompletionMark" && button.IsEnabled);
        Assert.IsTrue(Canvas.GetLeft(dailyCard) > 0);
        AssertMarkCaptionFits();

        foreach (var width in new[] { 820, 530 })
        {
            var previousWidth = board.ActualWidth;
            window.Width = width;
            window.Height = width > 700 ? 560 : 760;
            PumpUntil(() => board.ActualWidth < previousWidth && viewport.ViewportWidth <= width);
            Assert.AreEqual(0d, Canvas.GetLeft(dailyCard), .01);
            Assert.AreEqual(0d, viewport.ScrollableWidth, .01);
            Assert.AreSame(daily, Descendants<MotionSlot>(page).Single(slot => slot.Name == "DailyChallenge"));
            Assert.AreSame(weekly, Descendants<MotionSlot>(page).Single(slot => slot.Name == "WeeklyChapter"));
            Assert.AreEqual(0, daily.Index);
            Assert.AreEqual(0, weekly.Index);
            Assert.AreEqual(SeasonalUnitSystem.Imperial, Descendants<SeasonalPicker>(page).Single(picker => picker.Name == "UnitPicker").SelectedValue);
            AssertMarkCaptionFits();
            viewport.ScrollToEnd();
            PumpUntil(() => viewport.VerticalOffset > 0 && viewport.VerticalOffset >= viewport.ScrollableHeight - 1);
            var monthly = Texts(page).Single(text => text.Text == "Monthly rivals");
            var top = monthly.TranslatePoint(new Point(), viewport).Y;
            Assert.IsTrue(top >= 0 && top + monthly.ActualHeight <= viewport.ViewportHeight);
        }

        void AssertMarkCaptionFits()
        {
            var label = Texts(mark).Single();
            Assert.AreEqual("Mark complete", label.Text);
            var right = label.TranslatePoint(new Point(label.ActualWidth, 0), mark).X;
            Assert.IsTrue(right + mark.Padding.Right + mark.BorderThickness.Right <= mark.ActualWidth + .5,
                $"The completion caption is clipped at a viewport width of {viewport.ViewportWidth:0}.");
        }
    });

    private static SeasonalPage Mount(Grid host)
    {
        var page = PreviewWindow.CreatePage(); page.SetUnits(SeasonalUnitSystem.Metric); host.Children.Add(page);
        PumpUntil(() => page.IsLoaded && ((Canvas)page.Content).Children.Cast<UIElement>().All(c => c.Opacity >= .999));
        return page;
    }
    private static T[] Descendants<T>(DependencyObject root) where T : DependencyObject => RoutePreviewButton.Descendants(root).OfType<T>().ToArray();
    private static TextBlock[] Texts(DependencyObject root) => Descendants<TextBlock>(root);
    private static bool IsOpaqueToPage(DependencyObject element, SeasonalPage page)
    {
        for (DependencyObject? current = element; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement visual && visual.Opacity < .999) return false;
            if (ReferenceEquals(current, page)) break;
        }
        return true;
    }
    private static void AssertChromeOpaque(SeasonalPage page, PreviewCard[] cards)
    {
        Assert.AreEqual(1d, page.Opacity); Assert.AreEqual(1d, ((Canvas)page.Content).Opacity);
        Assert.IsTrue(cards.All(c => IsOpaqueToPage(c, page)));
    }
}
