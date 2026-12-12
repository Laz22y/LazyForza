using LazyForza.Seasonal;
using System.Text.Json;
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
        var illustrated = catalog.Series.Where(s => s.CoverHash is not null).TakeLast(2).ToArray();
        var active = illustrated[^1];
        var previous = illustrated[^2];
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

        string SelectedSeason() => AutomationProperties.GetName(Descendants<Button>(Descendants<SeasonSelector>(page).Single())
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
        var weeks = catalog.Series.Single(series => series.Number == 7).Seasons;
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
        PumpUntil(() => Texts(page).Any(t => t.Text == "Challenge 1"));
        Assert.IsTrue(Texts(page).Any(t => t.Text == "2026.12.31 — 2027.01.07"));
        Assert.IsTrue(Texts(page).Any(t => t.Text == "2026.12.31 — 2027.01.28"));

        page.Select(32, 1);
        PumpUntil(() => Texts(page).Any(t => t.Text == "Challenge 2"));
        Assert.IsTrue(Texts(page).Any(t => t.Text == "2027.01.07 — 01.14"));
    });

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void VersionOneCatalogDisplaysEveryActivityAndUsesTheSameCompletionRecords(bool english) => InWindow((_, host) =>
    {
        var start = new DateTimeOffset(2026, 12, 3, 22, 30, 0, TimeSpan.FromHours(8));
        var blueprint = new SeasonalEvent
        {
            Type = "EventLab", ActivityId = "eventlab-tokyo-tower", Name = "接管东京塔", EnglishName = "Take Over Tokyo Tower",
            Points = 5, Restriction = "个性本土车", EnglishRestriction = "Eclectic Domestics",
            Requirement = "完成玩家自制 EventLab 锦标赛 · 个性本土车 · 作者 GT Deny · 分享代码 210 885 952",
            SourceRequirement = "Complete the community-created EventLab championship. Eclectic Domestics. Created by GT Deny. Share code 210 885 952.",
            Reward = "测试奖励", EnglishReward = "Test reward"
        };
        var routes = new[] { "Route A", "Route B", "Route C" };
        var championships = new[] { "First championship", "Second championship", "Third championship" };
        var chapters = new[] { "Chapter A", "Chapter B", "Chapter C", "Chapter D" };
        var other = new[] { "Photo Challenge", "Collectibles", "Horizon Play - Playground Games",
            "PR Stunt - Danger Sign", "PR Stunt - Speed Trap", "PR Stunt - Speed Zone", "PR Stunt - Drift Zone", "PR Stunt - Trailblazer" };
        SeasonalEvent[] events =
        [
            new() { Type = "Horizon Life - The Trial", Name = "Trial", Points = 10 },
            ..championships.Select(name => new SeasonalEvent { Type = "Championship", Name = name, Points = 5, Routes = routes }),
            blueprint,
            ..other.Select(type => new SeasonalEvent { Type = type, Name = type, Points = 2 }),
            new() { Type = "Weekly Challenge", Name = "Weekly", Points = 5, Chapters = chapters },
            ..Enumerable.Range(1, 7).Select(i => new SeasonalEvent
            {
                Type = "Daily Challenge", Name = $"Daily {i}", Requirement = $"Daily requirement {i}", Points = 1
            })
        ];
        SeasonalEvent[] shared =
        [
            new() { Type = "Monthly Rivals", Name = "Monthly route A", Points = 4 },
            new() { Type = "Monthly Rivals", Name = "Monthly route B", Points = 4 },
            new() { Type = "Badge", Name = "Series badge" },
            new() { Type = "Playlist History", Name = "Historical reward" }
        ];
        var seasons = Enumerable.Range(0, 4).Select(i => new SeasonSchedule(
            start.AddDays(i * 7), start.AddDays((i + 1) * 7), i == 0 ? events : []));
        using var stream = new System.IO.MemoryStream(JsonSerializer.SerializeToUtf8Bytes(
            new { schemaVersion = 1, series = new[] { new { number = 8, name = "Test series", seasons, shared } } },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var catalog = SeasonalCatalog.Read(stream);
        var key = SeasonalActivityKey.Create(8, SeasonalScope.Summer, blueprint);
        var ledger = SeasonalCompletionLedger.InMemory();
        ledger.Set([key], true, start);
        var now = start.AddHours(25);
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, english, ledger);
        host.Children.Add(page);
        PumpUntil(() => page.IsLoaded);

        var cards = Descendants<PreviewCard>(page);
        var races = cards.Where(card => card.Name == "SeasonalRaceCard").ToArray();
        Assert.HasCount(5, races);
        foreach (var name in championships)
        {
            var card = races.Single(candidate => Texts(candidate).Any(t => t.Text == name));
            var routeList = Descendants<FrameworkElement>(card).Single(e => e.Name == "SeasonalRaceRoutes");
            CollectionAssert.IsSubsetOf(routes, Texts(routeList).Select(t => t.Text).ToArray());
        }

        var eventLab = races.Single(card => Texts(card).Any(t => t.Text == "EventLab"));
        var eventLabTexts = Texts(eventLab).Select(t => t.Text).ToArray();
        CollectionAssert.IsSubsetOf(new[] { english ? blueprint.EnglishName : blueprint.Name,
            english ? blueprint.EnglishRestriction : blueprint.Restriction, english ? blueprint.EnglishReward : blueprint.Reward,
            "GT Deny", "210 885 952" }, eventLabTexts);
        Assert.IsFalse(eventLabTexts.Any(t => t.Contains("玩家自制") || t.Contains("手动标记") || t.Contains("community-created")));
        Assert.IsTrue(Texts(eventLab).Any(t => t.Text == (english ? "Completed" : "已完成")));

        var weekly = cards.Single(card => card.Name == "WeeklyChallengeCard");
        var chapterButtons = Descendants<Button>(weekly).Where(button => button.Name == "WeeklyChapter").ToArray();
        var chapterDetail = Descendants<ContentRegion>(weekly).Single(region => region.Name == "WeeklyChapterDetail");
        Assert.HasCount(chapters.Length, chapterButtons);
        Assert.IsTrue(Texts(chapterDetail).Any(t => t.Text == chapters[1]));
        for (var i = 0; i < chapterButtons.Length; i++)
        {
            chapterButtons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => Texts(chapterDetail).Any(t => t.Text == chapters[i]));
            Assert.AreEqual(english ? "Selected" : "已选中", AutomationProperties.GetItemStatus(chapterButtons[i]));
        }

        var daily = cards.Single(card => card.Name == "DailyChallengeCard");
        var rows = Descendants<Border>(daily).Where(border => border.Name == "DailyChallengeRow").ToArray();
        Assert.HasCount(7, rows);
        for (var i = 0; i < rows.Length; i++)
        {
            CollectionAssert.IsSubsetOf(new[] { $"Daily {i + 1}", $"Daily requirement {i + 1}" },
                Texts(rows[i]).Select(t => t.Text).ToArray());
        }
        Assert.AreSame(Visuals.Cyan, rows[1].BorderBrush);
        Assert.AreEqual(2, Descendants<Button>(daily).Count(button => button.Name == "SeasonalCompletionMark" && button.IsEnabled));
        now = start.AddDays(3);
        host.Children.Remove(page);
        host.Children.Add(page);
        PumpUntil(() => ReferenceEquals(Visuals.Cyan, rows[3].BorderBrush));
        Assert.AreNotSame(Visuals.Cyan, rows[1].BorderBrush);
        Assert.IsTrue(Texts(chapterDetail).Any(t => t.Text == chapters[^1]));
        foreach (var name in other.Concat(new[] { "Monthly route A", "Monthly route B", "Series badge" }))
            Assert.AreEqual(1, cards.Count(card => Texts(card).Any(t => t.Text == name)), name);
        Assert.IsFalse(Texts(page).Any(t => t.Text == "Historical reward"));
    });

    [TestMethod]
    public void UnitChangesUpdateExpandedRequirementsInPlace() => InWindow((_, host) =>
    {
        var page = Mount(host);
        var cards = Descendants<PreviewCard>(page); var lights = Descendants<RaceLight>(page);
        var daily = cards.Single(card => card.Name == "DailyChallengeCard");
        var distance = Texts(daily).Single(t => t.Text == "行驶16.1 km");

        page.SetUnits(SeasonalUnitSystem.Imperial);
        PumpUntil(() => distance.Text == "行驶10.0 mi");
        CollectionAssert.AreEqual(cards, Descendants<PreviewCard>(page));
        CollectionAssert.AreEqual(lights, Descendants<RaceLight>(page));
        AssertChromeOpaque(page, cards);

        page.SetUnits(SeasonalUnitSystem.Metric); page.SetUnits(SeasonalUnitSystem.Imperial); page.SetUnits(SeasonalUnitSystem.Metric);
        PumpUntil(() => distance.Text == "行驶16.1 km");
        Assert.AreSame(distance, Texts(daily).Single(t => t.Text == "行驶16.1 km"));
    });

    [TestMethod]
    public void SeasonChangesKeepFramesAndUnchangedSharedContentVisible() => InWindow((_, host) =>
    {
        var page = Mount(host);
        var rewards = Descendants<PreviewCard>(page).Single(card => card.Name == "PlaylistRewards");
        var monthly = Descendants<PreviewCard>(page).Where(card => Texts(card).Any(t => t.Text == "每月劲敌")).ToArray();
        Assert.IsNotEmpty(monthly);
        var shared = monthly.Append(rewards).ToArray();
        var seriesReward = Texts(rewards).Single(t => t.Text == "2016 Honda S660 Alpha");
        var nonOpaqueFrame = false;
        EventHandler inspect = (_, _) => nonOpaqueFrame |= shared.Any(c => !IsOpaqueToPage(c, page));
        CompositionTarget.Rendering += inspect;
        try
        {
            page.Select(7, 2);
            AssertChromeOpaque(page, shared);
            PumpUntil(() => !Descendants<ContentRegion>(page).Any(r => r.IsChanging));
            CollectionAssert.IsSubsetOf(shared, Descendants<PreviewCard>(page));
            Assert.AreSame(seriesReward, Texts(rewards).Single(t => t.Text == "2016 Honda S660 Alpha"));
            Assert.IsFalse(nonOpaqueFrame, "A shared card faded during a content refresh.");
            Assert.AreEqual(1d, seriesReward.Opacity);
        }
        finally { CompositionTarget.Rendering -= inspect; }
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
        var board = (FrameworkElement)page.Content;
        PumpUntil(() => board.ActualWidth > 1000 && viewport.ScrollableHeight > 0);

        var dailyCard = Descendants<PreviewCard>(page).Single(card => card.Name == "DailyChallengeCard");
        var cards = Descendants<PreviewCard>(page);
        var races = cards.Where(card => card.Name == "SeasonalRaceCard").ToArray();
        var mark = Descendants<Button>(dailyCard).First(button => button.Name == "SeasonalCompletionMark" && button.IsEnabled);
        Assert.IsTrue(dailyCard.TranslatePoint(new(), page).X > 0);
        Assert.AreEqual(2, RaceColumns());
        AssertMarkCaptionFits();

        foreach (var width in new[] { 820, 530 })
        {
            var previousWidth = board.ActualWidth;
            window.Width = width;
            window.Height = width > 700 ? 560 : 760;
            PumpUntil(() => board.ActualWidth < previousWidth && viewport.ViewportWidth <= width);
            Assert.AreEqual(0d, dailyCard.TranslatePoint(new(), page).X, .01);
            Assert.AreEqual(0d, viewport.ScrollableWidth, .01);
            CollectionAssert.AreEqual(cards, Descendants<PreviewCard>(page));
            Assert.AreEqual(width > 700 ? 2 : 1, RaceColumns());
            Assert.AreEqual(SeasonalUnitSystem.Imperial, Descendants<SeasonalPicker>(page).Single(picker => picker.Name == "UnitPicker").SelectedValue);
            AssertMarkCaptionFits();
            viewport.ScrollToEnd();
            PumpUntil(() => viewport.VerticalOffset > 0 && viewport.VerticalOffset >= viewport.ScrollableHeight - 1);
            var last = cards[^1];
            var bottom = last.TranslatePoint(new(0, last.ActualHeight), viewport).Y;
            Assert.IsTrue(bottom > 0 && bottom <= viewport.ViewportHeight + 1);
        }

        int RaceColumns() => races.Select(card => Math.Round(card.TranslatePoint(new(), page).X)).Distinct().Count();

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
        var header = ((Panel)page.Content).Children.OfType<Canvas>().Single();
        PumpUntil(() => page.IsLoaded && header.Children.Cast<UIElement>().All(c => c.Opacity >= .999));
        return page;
    }
    private static T[] Descendants<T>(DependencyObject root) where T : DependencyObject => Visuals.Descendants(root).OfType<T>().ToArray();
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
        Assert.AreEqual(1d, page.Opacity); Assert.AreEqual(1d, ((FrameworkElement)page.Content).Opacity);
        Assert.IsTrue(cards.All(c => IsOpaqueToPage(c, page)));
    }
}
