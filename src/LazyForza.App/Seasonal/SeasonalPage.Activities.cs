using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

public sealed partial class SeasonalPage
{
    private static bool IsRace(SeasonalEvent item) =>
        item.Type is "Horizon Life - The Trial" or "Championship" or "EventLab";

    private static bool IsStunt(SeasonalEvent item) =>
        item.Type.StartsWith("PR Stunt", StringComparison.Ordinal) ||
        item.Type is "Horizon Life - Time Attack" or "Horizon Life - Drift Attack" or "Horizon Life - Drag Meet";

    private static bool IsOnline(SeasonalEvent item) =>
        item.Type.StartsWith("Horizon Play -", StringComparison.Ordinal) ||
        item.Type is "Hide & Seek" or "Horizon Stunt Party";

    private static bool IsExtra(SeasonalEvent item) => !IsRace(item) && !IsStunt(item) && !IsOnline(item) &&
        item.Type is not ("Season Reward" or "Series Reward" or "Weekly Challenge" or "Daily Challenge" or
            "Monthly Rivals" or "Badge" or "Playlist History");

    private static FrameworkElement ActivityGroup(string icon, string title, SeasonalEvent[] items,
        Func<SeasonalEvent, FrameworkElement> create, int maxColumns = 2, double minimumWidth = 350)
    {
        var group = new StackPanel();
        var symbol = Icon(icon, 21, Cyan);
        symbol.Margin = new(0, 0, 9, 0);
        var heading = Row(symbol, Text(title, 18, bold: true));
        heading.Margin = new(2, 0, 0, 3);
        group.Children.Add(heading);

        var cards = new ActivityTiles(maxColumns, minimumWidth) { Margin = new(-ActivityGap / 2, 0, -ActivityGap / 2, 0) };
        foreach (var item in items)
        {
            var card = create(item);
            card.Margin = new(ActivityGap / 2, ActivityGap / 2, ActivityGap / 2, ActivityGap / 2);
            cards.Children.Add(card);
        }
        group.Children.Add(cards);
        return group;
    }

    private FrameworkElement RaceCard(SeasonalEvent race)
    {
        var type = race.Type switch
        {
            "Horizon Life - The Trial" => L("终极考验", "The Trial"),
            "EventLab" => "EventLab",
            _ => L("季节锦标赛", "Championship")
        };
        if (race.Type != "EventLab" && race.RaceType.Length > 0)
            type += " · " + L(race.RaceType, RaceCategory(race.RaceType));

        var accent = race.Type == "Horizon Life - The Trial" ? "#EDC179" : RaceColor(race.RaceType);
        var content = new StackPanel();
        if (race.Type == "EventLab")
            AddEventLabDetails(content, race);
        else
            AddRequirement(content, race);
        if (race.Routes.Length > 0)
        {
            var routes = new ActivityTiles(3, 116) { Name = "SeasonalRaceRoutes" };
            for (var i = 0; i < race.Routes.Length; i++)
                routes.Children.Add(DetailCell($"{i + 1:00}", race.Routes[i], Brush(accent)));
            AddDetails(content, L("分站路线", "Routes"), routes);
        }
        return ActivityCard(race, type, "trophy", accent, content, race.RaceType);
    }

    private void AddEventLabDetails(StackPanel content, SeasonalEvent item)
    {
        var fields = new ActivityTiles(2, 125);
        var notes = new List<string>();
        var sourceInEnglish = english && item.SourceRequirement.Length > 0;
        var author = sourceInEnglish ? "Created by " : "作者 ";
        var shareCode = sourceInEnglish ? "Share code " : "分享代码 ";
        var intro = sourceInEnglish ? "Complete the community-created EventLab championship" : "完成玩家自制 EventLab 锦标赛";

        // Existing v1 catalogs carry optional blueprint information in the activity description.
        foreach (var segment in item.Requirement.Split(sourceInEnglish ? ". " : " · ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var value = segment.TrimEnd('.', '。');
            if (value == intro || value == item.Restriction) continue;
            if (value.StartsWith(author, StringComparison.Ordinal) && value.Length > author.Length)
                fields.Children.Add(DetailCell(L("作者", "Creator"), value[author.Length..], Muted));
            else if (value.StartsWith(shareCode, StringComparison.Ordinal) && value.Length > shareCode.Length)
                fields.Children.Add(DetailCell(L("分享代码", "Share code"), value[shareCode.Length..], Muted));
            else
                notes.Add(value);
        }
        if (item.Restriction.Length > 0) notes.Insert(0, item.Restriction);
        if (notes.Count > 0) content.Children.Add(Wrap(Text(string.Join(L(" · ", ". "), notes), 15, Muted)));
        if (fields.Children.Count > 0)
        {
            fields.Margin = new(0, 7, 0, 0);
            content.Children.Add(fields);
        }
    }

    private static string RaceCategory(string category) => category switch
    {
        "公路" => "Road", "街头" => "Street", "越野" => "Cross Country", "山道" => "Touge",
        "直线" => "Drag", "泥地" => "Dirt", _ => category
    };

    private FrameworkElement StuntCard(SeasonalEvent item)
    {
        var content = new StackPanel();
        if (item.Target.Length > 0)
        {
            var targetLabel = item.Target.Replace(" seconds", L(" 秒", " s"), StringComparison.Ordinal)
                .Replace(" points", L(" 分", " pts"), StringComparison.Ordinal);
            if (!english && targetLabel.EndsWith(" pts", StringComparison.Ordinal))
                targetLabel = targetLabel[..^4] + " 分";
            content.Children.Add(Wrap(ChangingText(() => SeasonalUnits.FormatTarget(targetLabel, units), 23, forUnits: true, target: true)));
        }

        if (item.Target.Length > 0 && item.Restriction.Length > 0)
            content.Children.Add(Wrap(Text(item.Restriction, 15, Muted)));
        else
            AddRequirement(content, item);

        var label = item.Type switch
        {
            "Horizon Life - Time Attack" => L("计时赛", "Time Attack"),
            "Horizon Life - Drift Attack" => L("漂移冲分赛", "Drift Attack"),
            "Horizon Life - Drag Meet" => L("直线加速聚会", "Drag Meet"),
            "PR Stunt - Danger Sign" => L("危险标志", "Danger Sign"),
            "PR Stunt - Speed Trap" => L("测速照相", "Speed Trap"),
            "PR Stunt - Speed Zone" => L("测速区间", "Speed Zone"),
            "PR Stunt - Drift Zone" => L("漂移区域", "Drift Zone"),
            "PR Stunt - Trailblazer" => L("拓荒者", "Trailblazer"),
            _ => L("特技目标", "PR stunt")
        };
        return ActivityCard(item, label, "gauge", "#61DCE3", content);
    }

    private FrameworkElement ExtraCard(SeasonalEvent item)
    {
        var content = new StackPanel();
        AddRequirement(content, item);
        var (label, icon, accent) = item.Type switch
        {
            "Photo Challenge" => (L("相片挑战", "Photo challenge"), "camera", "#8AD9A7"),
            "Treasure Hunt" => (L("寻宝", "Treasure hunt"), "box", "#8AD9A7"),
            "Collectibles" => (L("收藏品", "Collectibles"), "box", "#8AD9A7"),
            "Monthly Rivals" => (L("每月劲敌", "Monthly rivals"), "trophy", "#61DCE3"),
            "Badge" => (L("徽章", "Badge"), "badge", "#8AD9A7"),
            _ when IsOnline(item) => (L("线上活动", "Online event"), "game", "#D7AEDF"),
            _ => (L("活动", "Event"), "box", "#8AD9A7")
        };
        return ActivityCard(item, label, icon, accent, content);
    }

    private PreviewCard ActivityCard(SeasonalEvent item, string label, string icon, string accent, StackPanel content, string? raceType = null)
    {
        var color = Brush(accent);
        var body = new Grid { Margin = new(15, 12, 15, 11) };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new());
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var head = new DockPanel { LastChildFill = true };
        if (item.Points.HasValue)
        {
            var points = Text(Points(item.Points), 19, color, bold: true);
            points.Margin = new(7, 0, 0, 0);
            DockPanel.SetDock(points, Dock.Right);
            head.Children.Add(points);
        }
        var symbol = Icon(icon, 18, color);
        symbol.Margin = new(0, 0, 7, 0);
        DockPanel.SetDock(symbol, Dock.Left);
        head.Children.Add(symbol);
        head.Children.Add(Wrap(Text(label, 13, color, bold: true)));
        body.Children.Add(head);

        var main = new StackPanel { Margin = new(0, 7, 0, 9) };
        main.Children.Add(Wrap(Text(item.Name, 21, bold: true)));
        if (content.Children.Count > 0)
        {
            content.Margin = new(0, 3, 0, 0);
            main.Children.Add(content);
        }
        Grid.SetRow(main, 1);
        body.Children.Add(main);

        var reward = new StackPanel();
        if (item.Reward.Length > 0)
        {
            reward.Children.Add(Text(L("奖励", "Reward"), 12, Muted));
            reward.Children.Add(ActivityReward(item));
        }
        if (reward.Children.Count > 0 || item.ProgressKey.HasValue)
        {
            var line = new Border
            {
                BorderBrush = Brush("#314854"), BorderThickness = new(0, 1, 0, 0),
                Padding = new(0, 6, 0, 0), Child = WithMark(reward, () => item)
            };
            Grid.SetRow(line, 2);
            body.Children.Add(line);
        }

        var card = Panel(body, raceType is null ? null : accent, new(0));
        if (raceType is not null)
        {
            card.Name = "SeasonalRaceCard";
            card.Background = Brush("#0C1924");
            card.SetRaceType(raceType);
        }
        return card;
    }

    private static Border DetailCell(string label, string value, Brush ink)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new());
        var key = Text(label, 12, ink, bold: true);
        key.Margin = new(0, 0, 6, 0);
        line.Children.Add(key);
        var text = Wrap(Text(value, 13));
        Grid.SetColumn(text, 1);
        line.Children.Add(text);
        return new Border
        {
            CornerRadius = new(5), BorderBrush = Brush("#374E5C"), BorderThickness = new(1),
            Background = Brush("#142630"), Padding = new(6, 3, 6, 3), Margin = new(0, 0, 5, 4),
            Child = line
        };
    }

    private static void AddDetails(StackPanel content, string label, FrameworkElement data)
    {
        var title = Text(label, 12, Muted);
        title.Margin = new(0, 7, 0, 3);
        content.Children.Add(title);
        content.Children.Add(data);
    }

    private void AddRequirement(StackPanel content, SeasonalEvent item)
    {
        if (item.Requirement.Length > 0)
            content.Children.Add(Wrap(RequirementText(item, 15, Muted)));
    }

    private static Grid ActivityReward(SeasonalEvent item, double size = 14)
    {
        var reward = Reward(RewardIcon(item), item.Reward, size);
        Wrap(reward.Children.OfType<TextBlock>().Single());
        return reward;
    }

    private static TextBlock Wrap(TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        return text;
    }

    private FrameworkElement Weekly(SeasonalEvent[] items)
    {
        var theme = SeasonTheme.For(season);
        var accent = Brush(theme.Accent);
        var section = new SectionFrame("calendar", L("每周挑战", "Weekly challenge"),
            items.Length == 1 ? Text(Points(items[0].Points), 19, Cyan) : null);
        var list = new StackPanel();
        section.Body.Children.Add(list);
        foreach (var item in items)
        {
            var challenge = new Grid { Margin = new(0, 2, 0, 3) };
            challenge.ColumnDefinitions.Add(new() { Width = new(1.04, GridUnitType.Star) });
            challenge.ColumnDefinitions.Add(new());
            var summary = new DockPanel { LastChildFill = true };
            var symbol = Icon(theme.Icon, 28, accent);
            symbol.ToolTip = SeasonSelector.SeasonName(season, english);
            symbol.VerticalAlignment = VerticalAlignment.Top;
            symbol.Margin = new(0, 0, 13, 0);
            DockPanel.SetDock(symbol, Dock.Left);
            summary.Children.Add(symbol);
            var identity = new StackPanel();
            identity.Children.Add(Wrap(Text(item.Name, english ? 16 : 18, bold: true)));
            if (items.Length > 1) identity.Children.Add(Text(Points(item.Points), 15, Cyan));
            AddRequirement(identity, item);
            if (item.Reward.Length > 0) identity.Children.Add(ActivityReward(item, 16));
            summary.Children.Add(identity);
            challenge.Children.Add(summary);

            if (item.Chapters.Length == 0) Grid.SetColumnSpan(summary, 2);
            else
            {
                var chapters = WeeklyChapters(item, theme, accent);
                Grid.SetColumn(chapters, 1);
                challenge.Children.Add(chapters);
            }

            list.Children.Add(challenge);
            list.Children.Add(CompletionMark(() => item));
        }
        var card = Panel(section, theme.Edge, new(0));
        card.Name = "WeeklyChallengeCard";
        return card;
    }

    private StackPanel WeeklyChapters(SeasonalEvent item, SeasonTheme theme, Brush accent)
    {
        var chapters = new StackPanel { Margin = new(14, 0, 0, 0) };
        var buttons = new ActivityTiles(item.Chapters.Length, 42);
        var detail = new ContentRegion { Name = "WeeklyChapterDetail", MinHeight = 42, Margin = new(0, 3, 0, 0) };
        chapters.Children.Add(buttons);
        chapters.Children.Add(detail);
        var selected = -1;
        var selectedBackground = Brush(theme.Surface);
        var background = Brush("#142630");
        var edge = Brush("#2D4654");
        for (var i = 0; i < item.Chapters.Length; i++)
        {
            var index = i;
            var button = Button($"{index + 1:00}", () => SelectChapter(index));
            button.Name = "WeeklyChapter";
            button.Padding = new(0);
            button.MinHeight = 27;
            button.Margin = new(0, 0, 5, 4);
            AutomationProperties.SetName(button, L($"章节 {index + 1}", $"Chapter {index + 1}"));
            buttons.Children.Add(button);
        }
        SelectChapter(item.Chapters.Length > 1 ? 1 : 0);
        return chapters;

        void SelectChapter(int index)
        {
            if (selected == index) return;
            selected = index;
            for (var i = 0; i < buttons.Children.Count; i++)
            {
                var button = (Button)buttons.Children[i];
                button.BorderBrush = i == index ? accent : edge;
                button.Background = i == index ? selectedBackground : background;
                AutomationProperties.SetItemStatus(button, i == index ? L("已选中", "Selected") : "");
            }
            var chapter = item.Chapters[index];
            var description = Wrap(ChangingText(() => SeasonalUnits.FormatRequirement(chapter, item.SourceRequirement, units), 17, forUnits: true));
            description.TextAlignment = TextAlignment.Center;
            detail.Show(description);
        }
    }

    private FrameworkElement Daily(SeasonalEvent[] items)
    {
        var first = items[0];
        var commonReward = items.All(e => e.Points == first.Points && e.RewardKind == first.RewardKind && e.Reward == first.Reward);
        var headerReward = commonReward ? Row(Text(Points(first.Points) + "   ", 15), ActivityReward(first, 15)) : null;
        var section = new SectionFrame("target", L("每日挑战", "Daily challenges"), headerReward);
        var list = new StackPanel();
        section.Body.Children.Add(list);
        var seriesEnd = series.Seasons[^1].End;
        var seasonEnd = board.End;
        var currentBackground = Brush("#0A3641");
        var separator = Brush("#294651");

        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var start = item.AvailableFrom;
            var end = start.AddDays(7);
            var nextStart = index + 1 < items.Length ? items[index + 1].AvailableFrom : seasonEnd;
            var line = new DockPanel { LastChildFill = true };
            var marker = new Grid { Width = 16, HorizontalAlignment = HorizontalAlignment.Left };
            var dot = new Ellipse { Width = 7, Height = 7, Fill = Muted, VerticalAlignment = VerticalAlignment.Center };
            var locked = Icon("lock", 15, Muted);
            marker.Children.Add(dot);
            marker.Children.Add(locked);
            marker.Margin = new(0, 8, 10, 0);
            marker.Height = 15;
            marker.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(marker, Dock.Left);
            line.Children.Add(marker);
            var details = new StackPanel();
            var title = Wrap(Text(item.Name, 16, bold: true));
            details.Children.Add(title);
            if (item.Requirement.Length > 0)
            {
                var description = Wrap(RequirementText(item, 15, Muted));
                description.Margin = new(0, 0, 0, 2);
                details.Children.Add(description);
            }
            if (!commonReward)
            {
                details.Children.Add(Text(Points(item.Points), 13, Cyan));
                if (item.Reward.Length > 0) details.Children.Add(ActivityReward(item, 13));
            }
            line.Children.Add(details);

            var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(10, 0, 0, 0) };
            var mark = CompletionMark(() => item);
            controls.Children.Add(mark);
            var dates = DateRange(start, end);
            var timing = Text("", 13, Muted);
            timing.HorizontalAlignment = HorizontalAlignment.Right;
            timing.Margin = new(0, 2, 0, 0);
            timing.ToolTip = dates;
            controls.Children.Add(timing);
            DockPanel.SetDock(controls, Dock.Right);
            line.Children.Insert(0, controls);
            var row = new Border
            {
                Name = "DailyChallengeRow", CornerRadius = new(6),
                Margin = new(0, 0, 0, 4), Padding = new(10, 4, 7, 4),
                BorderThickness = new(1), Child = line
            };
            BindClock(row, () =>
            {
                var now = Now;
                var remaining = (now < start ? start : end) - now;
                var duration = $"{(int)remaining.TotalDays}{L("天", "d")} {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
                timing.Text = now >= seriesEnd ? dates
                    : now < start ? L(duration + " 后解锁", "Unlocks in " + duration)
                    : now < end ? L(duration + " 后失效", duration + " left")
                    : L("已失效", "Expired");
                dot.Visibility = now < start ? Visibility.Collapsed : Visibility.Visible;
                locked.Visibility = now < start ? Visibility.Visible : Visibility.Collapsed;
                var current = now >= start && now < end && now < nextStart && now < seasonEnd;
                row.Background = current ? currentBackground : Brushes.Transparent;
                row.BorderBrush = current ? Cyan : separator;
            });
            list.Children.Add(row);
        }

        var card = Panel(section, padding: new(0));
        card.Name = "DailyChallengeCard";
        return card;
    }
}
