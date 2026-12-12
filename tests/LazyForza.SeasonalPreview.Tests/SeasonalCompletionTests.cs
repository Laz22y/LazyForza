using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LazyForza.Domain;
using LazyForza.Seasonal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static LazyForza.SeasonalPreview.Tests.RefreshTransitionTests;

namespace LazyForza.SeasonalPreview.Tests;

[TestClass]
public sealed class SeasonalCompletionTests
{
    [TestMethod]
    public void LedgerRoundTripsScopedCompletionsAndUndoesOnlyOne()
    {
        var saved = new Dictionary<int, string>();
        var ledger = Create();
        var item = new SeasonalEvent { Type = "Championship", Name = "山道", EnglishName = "Mountain", Points = 5 };
        var weekly = new SeasonalEvent { Type = "Weekly Challenge", Name = "Every week", Points = 5 };
        var date = DateTimeOffset.UtcNow;
        var bound = SeasonalProgress.Bind([item, weekly], 7, SeasonalScope.Summer, date).ToArray();
        var key = bound[0].ProgressKey!.Value;
        Assert.AreEqual(key, bound[0].Localized(true).ProgressKey);
        Assert.IsTrue(ledger.Set(bound.Select(activity => activity.ProgressKey!.Value), true, date));
        ledger = Create();
        Assert.AreEqual(new SeasonalScore(10, 10), SeasonalProgress.Score(bound, ledger));
        Assert.IsFalse(ledger.IsComplete(SeasonalActivityKey.Create(7, SeasonalScope.Autumn, item)));
        Assert.IsFalse(ledger.IsComplete(SeasonalActivityKey.Create(6, SeasonalScope.Summer, item)));
        Assert.IsTrue(ledger.Set([key], false, date));
        Assert.AreEqual(new SeasonalScore(5, 10), SeasonalProgress.Score(bound, Create()));

        SeasonalCompletionLedger Create() => new(n => saved.GetValueOrDefault(n), (n, value) => saved[n] = value);
    }

    [TestMethod]
    public void FailedBatchLeavesLedgerAndNotificationsUntouched()
    {
        var ledger = new SeasonalCompletionLedger(_ => null, (_, _) => throw new InvalidOperationException());
        var changes = 0;
        ledger.Changed += () => changes++;
        var key = new SeasonalActivityKey(7, SeasonalScope.Summer, "test");
        Assert.ThrowsExactly<InvalidOperationException>(() => ledger.Set([key], true, DateTimeOffset.UtcNow));
        Assert.IsFalse(ledger.IsComplete(key));
        Assert.AreEqual(0, changes);
    }

    [TestMethod]
    public void BatchAndInlineUndoUpdateRewardsWithoutReplacingTheCard() => InWindow((window, host) =>
    {
        window.Width = 1440;
        window.Height = 900;
        var catalog = SeasonalCatalog.Bundled();
        var series = catalog.Series[^1];
        var week = series.Seasons[3];
        var now = week.Start.AddDays(5);
        var ledger = SeasonalCompletionLedger.InMemory();
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, false, ledger);
        host.Children.Add(page.CreateViewport());
        PumpUntil(() => page.IsLoaded);

        Click(Command("批量标记"));
        Click(Command("全选可标记"));
        Click(Command("标记完成"));
        var events = SeasonalProgress.Bind(week.Events, series.Number, SeasonalScope.Spring, week.Start).ToArray();
        var race = events.First(e => e.Type == "Horizon Life - The Trial");
        Assert.IsTrue(ledger.IsComplete(race.ProgressKey!.Value));
        Assert.IsTrue(Children<TextBlock>(page).Any(text => text.Text == "已达标"));
        var mark = Children<Button>(page).First(button => AutomationProperties.GetName(button) == race.Name + " 已完成");
        var glyph = Children<System.Windows.Shapes.Path>(mark).Single();
        Assert.AreEqual(14, glyph.Width);
        Assert.AreEqual(VerticalAlignment.Center, glyph.VerticalAlignment);

        Click(Command("选择撤销已完成项"));
        Assert.AreEqual(race.Name + " 撤销", AutomationProperties.GetName(mark));
        Click(mark);
        Assert.AreEqual(race.Name + " 确认撤销", AutomationProperties.GetName(mark));
        Click(mark);
        Assert.IsTrue(ledger.IsComplete(race.ProgressKey.Value), "An accidental double click cannot remove a record.");
        var after = DateTime.UtcNow.AddMilliseconds(440);
        PumpUntil(() => DateTime.UtcNow >= after);
        Click(mark);
        Assert.IsFalse(ledger.IsComplete(race.ProgressKey.Value));
        Assert.AreSame(glyph, Children<System.Windows.Shapes.Path>(mark).Single());

        Button Command(string caption) => Children<Button>(page).First(button => button.IsVisible &&
            (button.Content is string text && text == caption || Children<TextBlock>(button).Any(t => t.Text == caption)));
    });

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ProgressIncludesLockedDailyChallengesInBothTotals(bool english) => InWindow((window, host) =>
    {
        window.Width = 660;
        window.Height = 850;
        var start = new DateTimeOffset(2026, 11, 12, 14, 30, 0, TimeSpan.Zero);
        var now = start.AddHours(1);
        var events = new[]
        {
            new { type = "Championship", name = "Spring race", points = 5 },
            new { type = "Daily Challenge", name = "Day one", points = 1 },
            new { type = "Daily Challenge", name = "Day two", points = 1 }
        };
        var seasons = Enumerable.Range(0, 4)
            .Select(i => new { start = start.AddDays(7 * i), end = start.AddDays(7 * (i + 1)), events });
        var shared = new[] { new { type = "Monthly Rivals", name = "Rivals", points = 4 } };
        using var json = new System.IO.MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, series = new[] { new { number = 7, name = "Test", seasons, shared } }
        }));
        var catalog = SeasonalCatalog.Read(json);
        var ledger = SeasonalCompletionLedger.InMemory();
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, english, ledger);
        host.Children.Add(page.CreateViewport());
        PumpUntil(() => page.IsLoaded);

        var toolbar = Children<FrameworkElement>(page).Single(element => element.Name == "SeasonalCompletionToolbar");
        var secondDaily = catalog.Series[0].Seasons[0].Events.Single(item => item.Name == "Day two");
        var lockedKey = SeasonalActivityKey.Create(7, SeasonalScope.Summer, secondDaily);
        var batch = Command(english ? "Mark multiple" : "批量标记");
        AssertProgress(0, 0);
        MarkAllAvailable();
        AssertProgress(3, 7);
        Assert.IsFalse(ledger.IsComplete(lockedKey));
        Assert.IsFalse(batch.IsEnabled);

        now = start.AddDays(1);
        PumpUntil(() => batch.IsEnabled);
        AssertProgress(3, 7);
        MarkAllAvailable();
        AssertProgress(4, 8);
        Assert.IsTrue(ledger.IsComplete(lockedKey));

        void MarkAllAvailable()
        {
            Click(batch);
            Click(Command(english ? "Select eligible" : "全选可标记"));
            Click(Command(english ? "Mark complete" : "标记完成"));
        }

        void AssertProgress(int count, int points)
        {
            var labels = Children<TextBlock>(toolbar).Select(text => text.Text).ToArray();
            CollectionAssert.Contains(labels, english ? $"Completed {count} / 4" : $"已完成 {count} / 4");
            CollectionAssert.Contains(labels, english ? $"{points} / 8 pts" : $"{points} / 8 分");
        }

        Button Command(string caption) => Children<Button>(toolbar).First(button => button.IsVisible &&
            (button.Content is string text && text == caption || Children<TextBlock>(button).Any(t => t.Text == caption)));
    });

    [TestMethod]
    public void MonthlyRivalSharesOneCompletionAcrossAllFourWeeks() => InWindow((window, host) =>
    {
        window.Width = 1440;
        window.Height = 900;
        var catalog = SeasonalCatalog.Bundled();
        var series = catalog.Series[^1];
        var now = series.Seasons[^1].End.AddDays(1);
        var rival = series.Shared.First(e => e.Type == "Monthly Rivals");
        var writes = 0;
        var ledger = new SeasonalCompletionLedger(_ => null, (_, _) => writes++);
        var page = new SeasonalPage(catalog, () => now, SeasonalUnitSystem.Metric, _ => { }, false, ledger);
        host.Children.Add(page.CreateViewport());
        PumpUntil(() => page.IsLoaded);
        page.Select(series.Number, 0);
        Click(FindMark("标记完成"));
        Assert.AreEqual(1, writes);
        CheckEveryWeek(1, 4, "已完成");

        var undo = Children<Button>(page).Single(button => Equals(button.Content, "选择撤销已完成项"));
        Click(undo);
        var mark = FindMark("撤销");
        Click(mark);
        Assert.AreEqual(rival.Name + " 确认撤销", AutomationProperties.GetName(mark));
        var after = DateTime.UtcNow.AddMilliseconds(440);
        PumpUntil(() => DateTime.UtcNow >= after);
        Click(mark);
        Assert.AreEqual(2, writes);
        Click(Children<Button>(page).Single(button => Equals(button.Content, "退出撤销")));
        CheckEveryWeek(0, 0, "标记完成");

        Button FindMark(string status) => Children<Button>(page).Single(button =>
            AutomationProperties.GetName(button) == $"{rival.Name} {status}");

        void CheckEveryWeek(int weeklyPoints, int seriesPoints, string status)
        {
            for (var week = 0; week < series.Seasons.Length; week++)
            {
                page.Select(series.Number, week);
                Assert.AreEqual(status == "标记完成", FindMark(status).IsEnabled);
                var rewards = Children<FrameworkElement>(page).Single(element => element.Name == "PlaylistRewards");
                var labels = Children<TextBlock>(rewards).Select(text => text.Text).ToArray();
                CollectionAssert.Contains(labels, $"{weeklyPoints} / 15");
                CollectionAssert.Contains(labels, $"{weeklyPoints} / 30");
                CollectionAssert.Contains(labels, $"{seriesPoints} / 60");
                CollectionAssert.Contains(labels, $"{seriesPoints} / 120");
            }
        }
    });

    [DataTestMethod]
    [DataRow("Horizon Life - The Trial", false, "01")]
    [DataRow("Horizon Life - The Trial", false, "20")]
    [DataRow("Horizon Life - The Trial", false, "201")]
    [DataRow("Championship", false, "20")]
    [DataRow("Championship", false, "201")]
    [DataRow("Championship", true, "012")]
    [DataRow("Championship", true, "021")]
    [DataRow("Championship", true, "102")]
    [DataRow("Championship", true, "120")]
    [DataRow("Championship", true, "201")]
    [DataRow("Championship", true, "210")]
    public void ChampionshipAsksOnceAfterReturningFromTheLastStage(string type, bool solo, string routeOrder)
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[0];
        var item = week.Events.First(e => e.Type == type && e.Routes.Length == 3);
        var sequence = new SeasonalRaceSequence();
        var start = week.Start.AddHours(1);
        var routes = routeOrder.Select(index => item.Routes[index - '0']).ToArray();
        var sessions = routes.Select(_ => Guid.NewGuid()).ToArray();
        for (var i = 0; i < routes.Length - 1; i++)
            Assert.IsNull(Observe(sequence, catalog, sessions[i], start.AddMinutes(i), routes[i], solo, carOrdinal: solo ? i + 1 : 1));

        var match = Observe(sequence, catalog, sessions[^1], start.AddMinutes(routes.Length - 1), routes[^1], true,
            carOrdinal: solo ? routes.Length : 1);
        Assert.IsNotNull(match);
        Assert.AreEqual(item.Name, match.Activity.Name);
        Assert.AreEqual(routes.Length, match.FinishedStages);
        CollectionAssert.AreEqual(routes, Enumerable.Range(0, routes.Length).Select(i => match.RouteName(i, false)).ToArray());
        Assert.IsNull(Observe(sequence, catalog, sessions[^1], start.AddMinutes(routes.Length), routes[^1], true));
    }

    [DataTestMethod]
    [DataRow("Championship", 2, 2, 800)]
    [DataRow("Championship", 3, 1, 799)]
    [DataRow("Championship", 2, 0, 800)]
    [DataRow("Horizon Life - The Trial", 2, 2, 800)]
    [DataRow("Horizon Life - The Trial", 3, 2, 800)]
    public void ContinuousChampionshipCannotJoinStagesWithDifferentOrUnknownVehicles(
        string type, int stages, int finalCarOrdinal, int finalPerformanceIndex)
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[0];
        var item = week.Events.First(e => e.Type == type && e.Routes.Length == 3);
        var start = week.Start.AddHours(1);
        var sequence = new SeasonalRaceSequence();
        for (var i = 0; i < stages - 1; i++)
            Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(i), item.Routes[i], false));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(stages), item.Routes[stages - 1], true,
            carOrdinal: finalCarOrdinal, performanceIndex: finalPerformanceIndex));
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(3)]
    public void DelayedSeasonFinishCannotPromptAtOrAfterTheRollover(int season)
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[season];
        var item = week.Events.First(e => e.Type == "Championship" && e.Routes.Length == 3);
        var sequence = new SeasonalRaceSequence();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.End.AddMinutes(-8), item.Routes[0], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.End.AddMinutes(-4), item.Routes[1], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.End.AddSeconds(-1), item.Routes[2], true, now: week.End));
    }

    [TestMethod]
    public void AStageThatStartedBeforeTheCurrentWeekCannotSeedItsChampionship()
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[1];
        var item = week.Events.First(e => e.Type == "Championship" && e.Routes.Length == 3);
        var sequence = new SeasonalRaceSequence();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.Start.AddMinutes(1), item.Routes[0], true,
            startedAt: week.Start.AddSeconds(-1)));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.Start.AddMinutes(3), item.Routes[1], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), week.Start.AddMinutes(5), item.Routes[2], true));
        Assert.AreEqual(week.End, Observe(sequence, catalog, Guid.NewGuid(), week.Start.AddMinutes(7), item.Routes[0], true)?.SeasonEndsAt);
    }

    [TestMethod]
    [DataRow(true, "201")]
    [DataRow(false, "20")]
    public void MatchedStagesPreservePlayOrderLocalizedNamesAndMissingTimes(bool solo, string order)
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series.Single(s => s.Number == 8).Seasons[1];
        var race = week.Events.Single(e => e.Name == "运动会");
        var sequence = new SeasonalRaceSequence();
        SeasonalRaceMatch? match = null;
        for (var i = 0; i < order.Length; ++i)
        {
            var at = week.Start.AddMinutes(3 * i + 4);
            var route = order[i] - '0';
            var timing = i == 1 ? null : new RaceStageTiming(route != 1, 80 + i, i == 0);
            match = sequence.Observe(catalog, new(Guid.NewGuid(), at.AddMinutes(-2), at, race.Routes[route],
                solo || i == order.Length - 1, new(solo ? i + 1 : 1, 800), Timing: timing), at);
            if (i < order.Length - 1) Assert.IsNull(match);
        }
        Assert.IsNotNull(match);
        Assert.HasCount(order.Length, match.Stages);
        for (var i = 0; i < order.Length; ++i)
        {
            var route = order[i] - '0';
            Assert.AreEqual(race.Routes[route], match.RouteName(i, false));
            Assert.AreEqual(race.EnglishRoutes![route], match.RouteName(i, true));
        }
        Assert.AreEqual(new RaceStageTiming(true, 80, true), match.Stages[0].Timing);
        Assert.IsNull(match.Stages[1].Timing);
        if (solo) Assert.AreEqual(new RaceStageTiming(false, 82, false), match.Stages[2].Timing);
    }

    [TestMethod]
    public void RepeatedRouteCountsOnceAndRetainsSoloProgress()
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[0];
        var item = week.Events.First(e => e.Type == "Championship" && e.Routes.Length == 3);
        var start = week.Start.AddHours(1);
        var sequence = new SeasonalRaceSequence();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, item.Routes[2], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), item.Routes[0], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(2), item.Routes[2], true));
        var match = Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(3), item.Routes[1], true);
        Assert.IsNotNull(match);
        Assert.AreEqual(item.Name, match.Activity.Name);
        Assert.AreEqual(3, match.FinishedStages);

        sequence.Reset();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, item.Routes[2], false));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), item.Routes[2], true));
    }

    [TestMethod]
    public void StreetsAheadMatchesThreeSeparateFinishesFromTheReportedSession()
    {
        var date = new DateTimeOffset(2026, 11, 28, 22, 40, 1, TimeSpan.FromHours(8));
        var catalog = SeasonalCatalog.Bundled();
        var sequence = new SeasonalRaceSequence();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), date, "南区追逐赛", true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), date.AddMinutes(4), "首都冲锋赛", true));
        var match = Observe(sequence, catalog, Guid.NewGuid(), date.AddMinutes(7), "大黑追逐赛", true);
        Assert.IsNotNull(match);
        Assert.AreEqual("Streets Ahead", match.Activity.EnglishName);
        Assert.AreEqual(5, match.Activity.Points);
        Assert.AreEqual(3, match.FinishedStages);
    }

    [DataTestMethod]
    [DataRow("Championship")]
    [DataRow("EventLab")]
    public void OnlyOfficialChampionshipsCanMakeAnAutomaticMatchAmbiguous(string secondType)
    {
        var start = new DateTimeOffset(2026, 11, 12, 22, 30, 0, TimeSpan.FromHours(8));
        var events = new[]
        {
            new { type = "Championship", name = "First", points = 5, routes = new[] { "Ash", "Birch", "Cedar" } },
            new { type = secondType, name = "Second", points = 5, routes = new[] { "Cedar", "Birch", "Oak" } }
        };
        var seasons = Enumerable.Range(0, 4).Select(i => new { start = start.AddDays(7 * i), end = start.AddDays(7 * (i + 1)), events });
        using var json = new System.IO.MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, series = new[] { new { number = 7, name = "Test", seasons, shared = Array.Empty<object>() } }
        }));
        var catalog = SeasonalCatalog.Read(json);
        var sequence = new SeasonalRaceSequence();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, "Cedar", false));
        var match = Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), "Birch", true);
        Assert.AreEqual(secondType == "EventLab" ? "First" : null, match?.Activity.Name);

        if (secondType == "EventLab")
        {
            sequence.Reset();
            Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, "Cedar", false));
            Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), "Birch", false));
            Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(2), "Oak", true));
        }

        sequence.Reset();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, "Cedar", false));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), "Birch", false));
        Assert.AreEqual("First", Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(2), "Ash", true)?.Activity.Name);
    }

    [TestMethod]
    public void MissingTransitionsInterruptedRacesAndFreeDrivingInsideTrialDoNotFinishEarly()
    {
        var catalog = SeasonalCatalog.Bundled();
        var week = catalog.Series[^1].Seasons[0];
        var championship = week.Events.First(e => e.Type == "Championship" && e.Routes.Length == 3);
        var trial = week.Events.First(e => e.Type == "Horizon Life - The Trial" && e.Routes.Length == 3);
        var start = week.Start.AddHours(1);
        var sequence = new SeasonalRaceSequence();
        Play(championship, null, true);
        Play(championship, true, true, false);
        Play(championship, false, null, null);
        Play(trial, true, true, true);

        sequence.Reset();
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start, championship.Routes[0], false));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddSeconds(40), null, true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(1), championship.Routes[1], true));
        Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(2), championship.Routes[2], true));

        void Play(SeasonalEvent activity, params bool?[] exits)
        {
            sequence.Reset();
            for (var i = 0; i < exits.Length; i++)
                Assert.IsNull(Observe(sequence, catalog, Guid.NewGuid(), start.AddMinutes(i), activity.Routes[i], exits[i]));
        }
    }

    private static SeasonalRaceMatch? Observe(SeasonalRaceSequence sequence, SeasonalCatalog catalog, Guid session,
        DateTimeOffset at, string? route, bool? returnedToFreeDriving, int carOrdinal = 1, int performanceIndex = 800,
        DateTimeOffset? startedAt = null, DateTimeOffset? now = null) =>
        sequence.Observe(catalog, new(session, startedAt ?? at, at, route, returnedToFreeDriving, new(carOrdinal, performanceIndex)), now ?? at);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<T> Children<T>(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T item) yield return item;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }
}
