using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

public sealed partial class SeasonalPage : UserControl
{
    private readonly SeasonalCatalog catalog;
    private readonly SeasonalCoverSource? covers;
    private readonly Func<DateTimeOffset> clock;
    private readonly Action<SeasonalUnitSystem> saveUnits;
    private readonly bool english;
    private string L(string zh, string en) => english ? en : zh;
    private string Points(int? value) => value.HasValue ? value + L("分", " pts") : "";
    private readonly HashSet<string> usedRegions = [];
    private readonly Canvas layout = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };
    private readonly DispatcherTimer seconds = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Action> clockUpdates = [];
    private readonly Dictionary<string, ContentRegion> regions = [];
    private readonly List<Action<bool>> boardUpdates = [];
    private event Action<bool>? unitUpdates;
    private SeasonalUnitSystem units;
    private SeasonalSeries series;
    private int season;
    private SeasonBoard board;
    private bool followCurrent = true;
    private DateTimeOffset Now => clock();

    public SeasonalPage(SeasonalCatalog catalog, Func<DateTimeOffset> clock, SeasonalUnitSystem units,
        Action<SeasonalUnitSystem> saveUnits, bool english = false)
        : this(catalog, clock, units, saveUnits, english, SeasonalCompletionLedger.InMemory()) { }

    internal SeasonalPage(SeasonalCatalog catalog, Func<DateTimeOffset> clock, SeasonalUnitSystem units,
        Action<SeasonalUnitSystem> saveUnits, bool english, SeasonalCompletionLedger completion, SeasonalCoverSource? covers = null)
    {
        this.catalog = catalog;
        this.covers = covers;
        this.clock = clock;
        this.units = units;
        this.saveUnits = saveUnits;
        this.english = english;
        this.completion = completion;
        (series, season) = catalog.SelectAt(Now);
        board = GetBoard();
        Content = layout;
        seconds.Tick += (_, _) => Tick();
        Loaded += (_, _) => { completion.Changed += RefreshProgress; Tick(); RefreshProgress(); seconds.Start(); };
        Unloaded += (_, _) => { completion.Changed -= RefreshProgress; seconds.Stop(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && editMode != CompletionMode.Normal) { SetCompletionMode(CompletionMode.Normal); e.Handled = true; }
            if (editMode == CompletionMode.Undo && e.IsRepeat && e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) e.Handled = true;
        };
        BuildHeader();
        BuildRewards();
        BuildCompletionToolbar();
        BuildMonthlyRivals();
        RenderBoard();
        var delay = 0;
        foreach (UIElement child in layout.Children) { Enter(child, delay); delay += 24; }
    }
    private SeasonBoard GetBoard()
    {
        var week = series.Seasons[season];
        return new(week.Start, week.End, SeasonalProgress.Bind(week.Events, series.Number, (SeasonalScope)season, week.Start).Select(e => e.Localized(english)).ToArray(),
            SeasonalProgress.Bind(series.Shared, series.Number, SeasonalScope.Series, series.Seasons[0].Start).Select(e => e.Localized(english)).ToArray());
    }

    private void Tick()
    {
        if (followCurrent && (Now < board.Start || Now >= board.End))
        {
            var current = catalog.SelectAt(Now);
            ChangeSeason(current.Series, current.Season);
        }
        foreach (var update in clockUpdates.ToArray()) update();
        var available = Activities().Count(IsAvailable);
        if (available != lastAvailable) RefreshProgress();
    }

    public void SetUnits(SeasonalUnitSystem value, bool persist = false)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (persist)
        {
            try { saveUnits(value); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { MessageBox.Show(L("单位已切换，但未能保存设置。\n", "Could not save unit preference.\n") + e.Message, L("季节赛", "Festival Playlist"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        if (units == value) return;
        units = value;
        unitUpdates?.Invoke(true);
    }
    private string Requirement(SeasonalEvent e) => SeasonalUnits.FormatRequirement(e.Requirement, e.SourceRequirement, units);
    public void Select(int seriesNumber, int seasonIndex)
    {
        var selected = catalog.Series.FirstOrDefault(s => s.Number == seriesNumber);
        if (selected is null || (uint)seasonIndex >= selected.Seasons.Length) return;
        var current = catalog.SelectAt(Now);
        followCurrent = selected == current.Series && seasonIndex == current.Season;
        ChangeSeason(selected, seasonIndex);
    }

    private void SelectSeries(int number)
    {
        if (catalog.ActiveAt(Now) is { } current && current.Series.Number == number)
            Select(number, current.Season);
        else if (series.Number != number)
            Select(number, (int)SeasonalScope.Summer);
    }

    internal SeasonalSeriesGallery CreateSeriesGallery(Window owner)
    {
        var gallery = new SeasonalSeriesGallery(owner, catalog.Series, series.Number, catalog.ActiveAt(Now)?.Series.Number,
            english, item => SeasonalProgress.ScoreSeries(item, completion), SelectSeries, covers);
        gallery.Loaded += (_, _) => completion.Changed += gallery.UpdateScores;
        gallery.Closed += (_, _) => completion.Changed -= gallery.UpdateScores;
        return gallery;
    }

    private void ChangeSeason(SeasonalSeries selected, int seasonIndex)
    {
        if (series == selected && season == seasonIndex) return;
        foreach (var route in RoutePreviewButton.Descendants(layout).OfType<RoutePreviewButton>()) route.Close(immediate: true);
        series = selected; season = seasonIndex; board = GetBoard();
        SetCompletionMode(CompletionMode.Normal);
        foreach (var update in boardUpdates) update(true);
        foreach (var update in clockUpdates.ToArray()) update();
        RenderBoard();
    }
    private void Place(string id, object data, Func<FrameworkElement> create)
    {
        usedRegions.Add(id);
        if (!regions.TryGetValue(id, out var region))
        {
            region = new();
            regions.Add(id, region);
            layout.Children.Add(region);
        }
        region.Set(JsonSerializer.Serialize(new { series.Number, season, data }), create);
    }
    private void RenderBoard()
    {
        usedRegions.Clear();
        var trial = board.Events.FirstOrDefault(e => e.Type == "Horizon Life - The Trial");
        var championships = board.Events.Where(e => e.Type == "Championship").OrderBy(e => e.RaceType == "街头" ? 0 : 1).ToArray();
        if (trial is not null) Place("trial", trial, () => RaceCard(trial, true));
        else if (championships.Length > 0)
        {
            var featured = championships[0];
            Place("trial", featured, () => RaceCard(featured, true));
            championships = championships[1..];
        }
        if (championships.Length > 0) Place("championship-1", championships[0], () => RaceCard(championships[0], false));
        if (championships.Length > 1)
        {
            var remaining = championships[1..];
            Place("championship-2", remaining, () => new MotionSlot(remaining.Length, i => RaceCard(remaining[i], false)) { Name = "RaceRotation" });
        }
        if (board.Events.Any(IsStunt)) Place("stunts", board.Events.Where(IsStunt), Stunts);
        if (board.Events.Any(IsOnline)) Place("online", board.Events.Where(IsOnline), Online);
        Extras();
        Place("weekly", new { board.Start, Events = board.Events.Where(e => e.Type == "Weekly Challenge") }, Weekly);
        Place("daily", new { board.Start, Events = board.Events.Where(e => e.Type == "Daily Challenge") }, Daily);
        foreach (var stale in regions.Keys.Where(key => !usedRegions.Contains(key)).ToArray())
        {
            layout.Children.Remove(regions[stale]);
            regions.Remove(stale);
        }
        ArrangeBoard();
    }

    private TextBlock ChangingText(Func<string> read, double size, Brush? ink = null, bool bold = false, bool forUnits = false, bool target = false)
    {
        var desired = read(); var text = target ? TargetText(desired) : Text(desired, size, ink, bold);
        var transition = new RefreshTransition(text);
        void Update(bool animate)
        {
            var value = read(); if (value == desired) return; desired = value;
            transition.Replace(() => { if (target) SetTargetText(text, value); else text.Text = value; text.ToolTip = value; }, animate);
        }
        if (forUnits)
        {
            text.Loaded += (_, _) => { unitUpdates += Update; Update(false); };
            text.Unloaded += (_, _) => unitUpdates -= Update;
        }
        else boardUpdates.Add(Update);
        text.ToolTip = desired; return text;
    }
    private TextBlock RequirementText(SeasonalEvent item, double size, Brush? ink = null) => ChangingText(() => Requirement(item), size, ink, forUnits: true);
    private void BindClock(FrameworkElement owner, Action update)
    {
        update(); owner.Loaded += (_, _) => { clockUpdates.Add(update); update(); };
        owner.Unloaded += (_, _) => clockUpdates.Remove(update);
    }
    private void BuildHeader()
    {
        layout.Children.Add(heading);
        At(heading, Icon("trophy", 31), 0, 3, 32, 32);
        At(heading, Text(L("季节赛", "Playlist"), 28, bold: true), 51, 0, 114, 42);
        At(heading, new Border { Background = Brush("#49616B") }, 170, 9, 1, 25);
        var seriesTime = Text("", 15, Muted); At(heading, seriesTime, 187, 3, 212, 34);
        BindClock(seriesTime, () => seriesTime.Text = Period(series.Seasons[0].Start, series.Seasons[^1].End, L("系列", "Series")));
        tabs = new SeasonSelector(season, index => Select(series.Number, index), english);
        boardUpdates.Add(animate => tabs.Select(season, animate));
        layout.Children.Add(tabs);
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(24) });
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(12) });
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        seasonCountdown.Children.Add(Icon("clock", 24));
        var seasonTime = Text("", 16);
        seasonTime.TextAlignment = TextAlignment.Center; seasonTime.TextTrimming = TextTrimming.None;
        var timeFit = new Viewbox { Child = seasonTime, StretchDirection = StretchDirection.DownOnly };
        Grid.SetColumn(timeFit, 2); seasonCountdown.Children.Add(timeFit);
        layout.Children.Add(seasonCountdown);
        BindClock(seasonTime, () => seasonTime.Text = Period(board.Start, board.End, L("本季", "Season"), precise: true));
        history = new SeasonalSeriesButton(english, covers);
        void UpdateSeriesButton() => history.ShowSeries(series, catalog.ActiveAt(Now)?.Series == series, english);
        BindClock(history, UpdateSeriesButton);
        history.Click += (_, _) =>
        {
            if (Window.GetWindow(this) is not { IsVisible: true } owner) return;
            foreach (var route in RoutePreviewButton.Descendants(layout).OfType<RoutePreviewButton>()) route.Close(immediate: true);
            CreateSeriesGallery(owner).ShowDialog();
            history.RefreshCover(series);
            if (history.IsVisible) history.Focus();
        };
        layout.Children.Add(history);
        var metric = L("公制", "Metric");
        var imperial = L("英制", "Imperial");
        var unitLabel = L("单位", "Units");
        unitPicker = new SeasonalPicker(
        [
            new(SeasonalUnitSystem.Metric, metric, "km/h / m", metric, metric),
            new(SeasonalUnitSystem.Imperial, imperial, "mph / ft", imperial, imperial)
        ], unitLabel, 194)
        {
            Name = "UnitPicker",
            SelectedValue = units,
            ToolTip = unitLabel,
            FontSize = 15
        };
        unitPicker.SelectionChanged += (_, _) =>
        {
            if (unitPicker.SelectedValue is SeasonalUnitSystem selected && selected != units)
                SetUnits(selected, persist: true);
        };
        unitUpdates += _ => unitPicker.SelectedValue = units;
        layout.Children.Add(unitPicker);
    }
    private string Period(DateTimeOffset start, DateTimeOffset end, string label, bool precise = false)
    {
        var now = Now;
        if (now >= end) return DateRange(start, end);
        var remaining = (now < start ? start : end) - now;
        var duration = precise && english ? $"{(int)remaining.TotalDays}d {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}" : precise ? $"{(int)remaining.TotalDays}天 {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}" : Short(remaining);
        return label + (now < start ? L("距开始 ", " starts in ") : L("剩余 ", " left ")) + duration;
    }

    internal static string DateRange(DateTimeOffset start, DateTimeOffset end) =>
        start.Year == end.Year
            ? FormattableString.Invariant($"{start:yyyy.MM.dd} — {end:MM.dd}")
            : FormattableString.Invariant($"{start:yyyy.MM.dd} — {end:yyyy.MM.dd}");

    private string Short(TimeSpan time)
    {
        var hours = Math.Max(0, (int)Math.Ceiling(time.TotalHours));
        if (english) return hours >= 24 ? $"{hours / 24}d {hours % 24}h" : $"{hours}h";
        return hours >= 24 ? $"{hours / 24}天{hours % 24:00}时" : $"{hours:00}小时";
    }
    private void BuildRewards()
    {
        SeasonalEvent? AtIndex(int index) => index < 2
            ? board.Events.Where(e => e.Type == "Season Reward").ElementAtOrDefault(index)
            : board.Shared.Where(e => e.Type == "Series Reward").ElementAtOrDefault(index - 2);
        for (var i = 0; i < 4; i++)
        {
            var index = i; var stack = new StackPanel { Margin = new(17, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var title = ChangingText(() => (index < 2 ? L("本季 ", "Season ") : L("系列 ", "Series ")) + Points(AtIndex(index)?.Threshold), 15, Muted);
            stack.Children.Add(RewardStatus(title, () => AtIndex(index)?.Threshold, index < 2));
            var line = new Grid { Margin = new(0, 4, 0, 0) }; line.ColumnDefinitions.Add(new() { Width = new(34) }); line.ColumnDefinitions.Add(new());
            var icon = new ContentControl { Content = Icon(AtIndex(index)?.RewardKind ?? "info", 24) };
            var kind = AtIndex(index)?.RewardKind;
            boardUpdates.Add(_ => { var next = AtIndex(index)?.RewardKind; if (kind != next) { kind = next; icon.Content = Icon(next ?? "info", 24); } });
            icon.HorizontalAlignment = HorizontalAlignment.Left; line.Children.Add(icon);
            var name = ChangingText(() => AtIndex(index)?.Reward ?? "—", 16);
            name.TextWrapping = TextWrapping.Wrap;
            name.TextTrimming = TextTrimming.None;
            name.MaxHeight = 46;
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
            stack.Children.Add(line);
            stack.Children.Add(RewardRail(() => AtIndex(index)?.Threshold, index < 2));
            rewardCells.Children.Add(new Border { Child = stack, BorderBrush = Brush("#4D6570"), Margin = new(0, 5, 0, 5) });
        }
        rewards = Panel(rewardCells, padding: new(0));
        rewards.Name = "PlaylistRewards";
        layout.Children.Add(rewards);
    }
    private FrameworkElement RaceCard(SeasonalEvent race, bool major)
    {
        var color = Brush(RaceColor(race.RaceType)); var background = new Grid();
        var body = new Grid { Margin = new(major ? 24 : 21, major ? 18 : 9, 20, major ? 17 : 11) };
        body.RowDefinitions.Add(new() { Height = new(30) }); body.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); body.RowDefinitions.Add(new() { Height = new(major ? 51 : 32) });
        var tag = new Border { CornerRadius = new(13), Background = new SolidColorBrush(Color.FromArgb(74, color.Color.R, color.Color.G, color.Color.B)), Padding = new(12, 2, 12, 3), Child = Text((race.Type == "Horizon Life - The Trial" ? L("终极考验", "The Trial") : L("季节锦标赛", "Championship")) + (race.RaceType.Length == 0 ? "" : " · " + L(race.RaceType, RaceCategory(race.RaceType))), 13, White, true) };
        var icon = Icon("trophy", 24, color); icon.Margin = new(0, 0, 12, 0);
        var head = new Grid();
        head.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        head.Children.Add(Row(icon, tag));
        if (race.Routes.Length > 0)
        {
            var routes = new RoutePreviewButton(race, background, english) { Margin = new(8, 0, 14, 0) };
            Grid.SetColumn(routes, 1); head.Children.Add(routes);
        }
        var points = Text(Points(race.Points), 22, color); Grid.SetColumn(points, 2); head.Children.Add(points); body.Children.Add(head);
        var main = new StackPanel { Margin = new(0, major ? 17 : 2, 0, 0) };
        Grid.SetRow(main, 1); body.Children.Add(main);
        var title = Text(race.Name, major ? 26 : 19, bold: true); title.ToolTip = race.Name; main.Children.Add(title);
        var requirements = RequirementText(race, major ? 17 : 15, Muted);
        requirements.Margin = new(0, major ? 4 : 0, 0, 0);
        main.Children.Add(requirements);
        var bottom = new Grid();
        var footer = WithMark(bottom, () => race, new(0, 5, 0, 0), 2);
        footer.Children.Insert(0, new Border { BorderThickness = new(0, 1, 0, 0), BorderBrush = Brush("#38505B") });
        Grid.SetColumnSpan(footer.Children[0], 2);
        body.Children.Add(footer);
        if (major)
        {
            var reward = Reward(RewardIcon(race), race.Reward, 16);
            reward.Margin = new(0, 4, 0, 0);
            reward.Children.OfType<TextBlock>().Single().TextWrapping = TextWrapping.WrapWithOverflow;
            bottom.Children.Add(reward);
        }
        else
        {
            var reward = Reward(RewardIcon(race), race.Reward, 15); reward.Margin = new(0, 4, 0, 0); bottom.Children.Add(reward);
        }
        background.Children.Add(body);
        var card = Panel(background, RaceColor(race.RaceType), new(0)); card.Background = Brush("#081722");
        card.SetRaceType(race.RaceType);
        return card;
    }
    private static Grid Section(string icon, string label, out Grid content, UIElement? trailing = null)
    {
        var grid = new SectionFrame(icon, label, trailing); content = grid.Body;
        return grid;
    }
    private static string RaceCategory(string category) => category switch
    {
        "公路" => "Road", "街头" => "Street", "越野" => "Cross Country", "山道" => "Touge", "直线" => "Drag", "泥地" => "Dirt", _ => category
    };
    private static bool IsStunt(SeasonalEvent e) => e.Type.StartsWith("PR Stunt", StringComparison.Ordinal) ||
        e.Type is "Horizon Life - Time Attack" or "Horizon Life - Drift Attack" or "Horizon Life - Drag Meet";
    private static bool IsOnline(SeasonalEvent e) => e.Type.StartsWith("Horizon Play -", StringComparison.Ordinal) ||
        e.Type is "Hide & Seek" or "Horizon Stunt Party";
    private FrameworkElement Stunts()
    {
        var events = board.Events.Where(IsStunt).ToArray();
        var headerInfo = Row();
        if (events.All(e => e.Restriction == events[0].Restriction) && events[0].Restriction.Length > 0)
            headerInfo.Children.Add(Text(events[0].Restriction + "    ", 15));
        if (events.All(e => e.Reward == events[0].Reward)) headerInfo.Children.Add(Reward(events[0].RewardKind, events[0].Reward, 15));
        var grid = Section("timer", L("特技目标", "PR stunts"), out var content, headerInfo);
        var columns = Math.Min(3, events.Length);
        var tiles = new ActivityTiles(maxColumns: StuntColumns, minimumWidth: StuntTileWidth);
        content.Children.Add(tiles);
        for (var i = 0; i < columns; i++)
        {
            var group = i == columns - 1 ? events[i..] : [events[i]];
            UIElement Frame(int n)
            {
            var item = group[n]; var stack = new StackPanel { Margin = new(16, 0, 10, 0) };
            var symbol = Icon(item.Type == "Horizon Life - Time Attack" ? "timer" : "gauge", 25, Cyan); symbol.Margin = new(0, 0, 16, 0); stack.Children.Add(Row(symbol, Text(item.Name, 18, bold: true)));
            var score = new Border { Child = Text(Points(item.Points), 16, Cyan), CornerRadius = new(14), Background = Brush("#0A3540"), Padding = new(10, 1, 10, 1), Margin = new(12, 0, 0, 0) };
            var detail = new Grid { Margin = new(41, 5, 0, 0), ToolTip = string.Join("\n", new[] { item.Restriction, item.Reward }.Where(v => v.Length != 0)) };
            var targetLabel = item.Target.Replace(" seconds", L(" 秒", " s"), StringComparison.Ordinal)
                .Replace(" points", L(" 分", " pts"), StringComparison.Ordinal);
            if (!english && targetLabel.EndsWith(" pts", StringComparison.Ordinal))
                targetLabel = targetLabel[..^4] + " 分";
            var target = ChangingText(() => SeasonalUnits.FormatTarget(targetLabel, units), 23, forUnits: true, target: true);
            detail.Children.Add(target); stack.Children.Add(detail);
            var footer = WithMark(score, () => item);
            score.HorizontalAlignment = HorizontalAlignment.Left;
            score.Margin = new(0, 0, 0, 0);
            footer.Margin = new(41, 5, 0, 0);
            stack.Children.Add(footer);
            return stack;
            }
            tiles.Children.Add(new Border { BorderBrush = Brush("#36515D"), Child = new MotionSlot(group.Length, Frame) });
        }
        return Panel(grid, padding: new(0));
    }
    private FrameworkElement Online()
    {
        var events = board.Events.Where(IsOnline).ToArray();
        var grid = Section("game", L("线上活动", "Online events"), out var content);
        var tiles = new ActivityTiles(maxColumns: OnlineColumns, minimumWidth: OnlineTileWidth);
        content.Children.Add(tiles);
        for (var i = 0; i < events.Length; i++)
        {
            var e = events[i]; var item = new Grid { Margin = new(12, 0, 8, 0) };
            var symbol = Icon("game", 26, Brush("#DAA9DF")); symbol.HorizontalAlignment = HorizontalAlignment.Left; symbol.VerticalAlignment = VerticalAlignment.Top; symbol.Margin = new(0, 4, 0, 0); item.Children.Add(symbol);
            var lines = new StackPanel { Margin = new(42, 0, 0, 0) };
            var title = Text(e.Name, 18, bold: true);
            title.Margin = new(0, 0, e.Points.HasValue ? 61 : 0, 0);
            title.ToolTip = e.Name;
            lines.Children.Add(title);
            var req = RequirementText(e, 16);
            req.TextWrapping = TextWrapping.Wrap;
            req.MaxHeight = 42;
            req.Margin = new(0, 2, 0, 4);
            lines.Children.Add(req);
            var reward = Reward(RewardIcon(e), e.Reward.Replace("车喇叭：", "", StringComparison.Ordinal).Replace("Car Horn: ", "", StringComparison.Ordinal), 16); reward.ToolTip = e.Reward; lines.Children.Add(reward); item.Children.Add(lines);
            var points = Text(Points(e.Points), 20, Cyan); points.VerticalAlignment = VerticalAlignment.Top; points.HorizontalAlignment = HorizontalAlignment.Right; item.Children.Add(points);
            tiles.Children.Add(new Border { Child = WithFooterMark(item, () => e), BorderBrush = Brush("#36515D") });
        }
        return Panel(grid, padding: new(0));
    }
    private void Extras()
    {
        var items = board.Events.Concat(board.Shared.Where(e => e.Type is not ("Badge" or "Series Reward" or "Monthly Rivals"))).Where(e => !IsOnline(e) && !IsStunt(e) && e.Type is not ("Championship" or "Horizon Life - The Trial" or "Season Reward" or "Weekly Challenge" or "Daily Challenge")).OrderBy(e => e.Type == "Photo Challenge" ? 1 : 0).ToArray();
        var columns = Math.Min(items.Length, 2);
        for (var i = 0; i < columns; i++)
        {
            var group = i == columns - 1 ? items[i..] : [items[i]];
            Place($"extra-{i}", group, () => group.Length == 1 ? ExtraCard(group[0]) :
                new MotionSlot(group.Length, n => ExtraCard(group[n])));
        }
    }
    private FrameworkElement ExtraCard(SeasonalEvent e)
    {
        var body = new Grid(); var green = Brush("#6FE878");
        var icon = Icon(e.Type == "Photo Challenge" ? "camera" : "box", 26, green); icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new(0, 1, 0, 0); icon.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(icon);
        var lines = new StackPanel { Margin = new(46, 0, 34, 0) };
        var tag = new Border { Background = Brush("#123C29"), CornerRadius = new(12), Padding = new(10, 1, 10, 1), Margin = new(0, 0, 10, 0), Child = Text(e.Type switch { "Photo Challenge" => L("拍照", "Photo"), "Treasure Hunt" => L("寻宝", "Treasure"), "Collectibles" => L("收藏品", "Collectibles"), _ => L("活动", "Event") }, 13, green, true) };
        lines.Children.Add(Row(tag, Text(e.Name, 18, bold: true)));
        var req = RequirementText(e, 15, Muted); req.Margin = new(0, 1, 0, 2); lines.Children.Add(req); lines.Children.Add(Reward(RewardIcon(e), e.Reward, 15)); body.Children.Add(lines);
        var points = Text(Points(e.Points), 20, Cyan); points.VerticalAlignment = VerticalAlignment.Top; points.HorizontalAlignment = HorizontalAlignment.Right; body.Children.Add(points);
        return Panel(WithFooterMark(body, () => e), padding: new(20, 6, 18, 6));
    }
    private FrameworkElement Weekly()
    {
        var e = board.Events.FirstOrDefault(e => e.Type == "Weekly Challenge"); if (e is null) return Panel(Text(L("本季无每周挑战", "No weekly challenge"), 17));
        var theme = SeasonTheme.For(season); var accent = Brush(theme.Accent);
        var section = Section("calendar", L("每周挑战", "Weekly challenge"), out var content, Text(Points(e.Points), 19, Cyan));
        content.ColumnDefinitions.Add(new() { Width = new(1.04, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new());
        content.RowDefinitions.Add(new());
        content.RowDefinitions.Add(new() { Height = new(31) });
        var mark = CompletionMark(() => e);
        Grid.SetColumnSpan(mark, 2); Grid.SetRow(mark, 1); content.Children.Add(mark);
        var left = new StackPanel(); var heading = new Grid(); heading.ColumnDefinitions.Add(new() { Width = new(44) }); heading.ColumnDefinitions.Add(new());
        var symbol = Icon(theme.Icon, 28, accent); symbol.HorizontalAlignment = HorizontalAlignment.Left; symbol.ToolTip = SeasonSelector.SeasonName(season, english); heading.Children.Add(symbol);
        var name = Text(e.Name, english ? 15 : e.Name.Length > 12 ? 16 : 18, bold: true); name.ToolTip = e.Name; Grid.SetColumn(name, 1); heading.Children.Add(name); left.Children.Add(heading);
        var requirement = RequirementText(e, 15);
        requirement.TextWrapping = TextWrapping.Wrap;
        requirement.TextTrimming = TextTrimming.None;
        requirement.MaxHeight = 40;
        requirement.Margin = new(44, 3, 5, 3);
        requirement.ToolTip = e.Requirement;
        left.Children.Add(requirement);
        var reward = Reward(e.RewardKind, e.Reward, 16); reward.Margin = new(44, 0, 0, 0); left.Children.Add(reward); content.Children.Add(left);
        string[] chapters = e.Chapters.Length > 0 ? e.Chapters : [e.Requirement];
        var right = new Grid { Margin = new(18, 0, 0, 0) }; right.RowDefinitions.Add(new() { Height = new(34) }); right.RowDefinitions.Add(new());
        var buttons = new UniformGrid { Rows = 1, Columns = chapters.Length };
        var slot = new MotionSlot(chapters.Length, i => { var text = ChangingText(() => SeasonalUnits.FormatRequirement(chapters[i], e.SourceRequirement, units), 17, forUnits: true); text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; text.HorizontalAlignment = HorizontalAlignment.Center; return text; }, chapters.Length > 1 ? 1 : 0) { Name = "WeeklyChapter", PauseAtCard = true }; Grid.SetRow(slot, 1); right.Children.Add(slot);
        var options = new List<Button>();
        for (var i = 0; i < chapters.Length; i++) { var index = i; var b = Button($"{i + 1:00}", () => slot.Select(index)); b.Padding = new(0); b.Margin = new(0, 0, 7, 5); options.Add(b); buttons.Children.Add(b); }
        void Mark(int selected) { for (int i = 0; i < options.Count; i++) { options[i].BorderBrush = i == selected ? accent : Brush("#2D4654"); options[i].Background = Brush(i == selected ? theme.Surface : "#142630"); } }
        Mark(slot.Index); slot.Changed += Mark; right.Children.Add(buttons); Grid.SetColumn(right, 1); content.Children.Add(right);
        return Panel(section, theme.Edge, new(0));
    }
    private FrameworkElement Daily()
    {
        var items = board.Events.Where(e => e.Type == "Daily Challenge").ToArray();
        if (items.Length == 0) return Panel(Text(L("本季无每日挑战", "No daily challenges")));
        var first = items[0];
        var commonReward = items.All(e => e.Points == first.Points && e.RewardKind == first.RewardKind && e.Reward == first.Reward);
        var headerReward = commonReward ? Row(Text(Points(first.Points) + "   ", 15), Reward(first.RewardKind, first.Reward, 15)) : Row();
        var section = Section("target", L("每日挑战", "Daily challenges"), out var content, headerReward);
        ((SectionFrame)section).AddDetailBackground();
        content.Margin = new(20, 4, 14, 18); content.RowDefinitions.Add(new() { Height = new(211) }); content.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var list = new UniformGrid { Rows = items.Length }; content.Children.Add(list);
        var chosen = DefaultDailyIndex(board.Start, Now, items.Length);
        var seasonStart = board.Start; var seriesEnd = series.Seasons[^1].End;
        var detail = new MotionSlot(items.Length, i => DailyDetail(items[i], seasonStart.AddDays(i), seriesEnd, !commonReward), chosen, autoRotate: false) { Name = "DailyChallenge" }; Grid.SetRow(detail, 1); detail.Margin = new(0, 10, 0, 0); content.Children.Add(detail);
        var rows = new List<Button>();
        for (var i = 0; i < items.Length; i++)
        {
            var index = i; var line = new Grid(); line.ColumnDefinitions.Add(new() { Width = new(32) }); line.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var marker = new Grid { Width = 17, HorizontalAlignment = HorizontalAlignment.Left }; var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Muted, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; var locked = Icon("lock", 15, Muted); marker.Children.Add(dot); marker.Children.Add(locked); line.Children.Add(marker); var title = Text(items[i].Name, 16); Grid.SetColumn(title, 1); line.Children.Add(title);
            var timing = Text("", 15, Muted); Grid.SetColumn(timing, 2); line.Children.Add(timing);
            title.Margin = new(0, 0, 8, 0);
            title.ToolTip = items[i].Name;
            BindClock(timing, () => { var start = seasonStart.AddDays(index); var end = start.AddDays(7); timing.Text = Now >= seriesEnd ? DateRange(start, end) : Now < start ? Short(start - Now) + L("后解锁", " to unlock") : Now < end ? Short(end - Now) + L("后失效", " left") : L("已失效", "Expired"); dot.Visibility = Now < start ? Visibility.Collapsed : Visibility.Visible; locked.Visibility = Now < start ? Visibility.Visible : Visibility.Collapsed; });
            var button = Button(line, () => detail.Select(index)); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Padding = new(13, 0, 2, 0); button.Margin = new(0, 2, 0, 2); button.BorderThickness = new(1); button.Background = Brushes.Transparent; button.BorderBrush = Brushes.Transparent; rows.Add(button); list.Children.Add(WithMark(button, () => items[index]));
        }
        void Mark(int selected) { for (int i = 0; i < rows.Count; i++) { rows[i].BorderBrush = i == selected ? Cyan : Brushes.Transparent; rows[i].Background = i == selected ? Brush("#0A3641") : Brushes.Transparent; } }
        detail.Changed += Mark; Mark(chosen);
        return Panel(section, padding: new(0));
    }
    internal static int DefaultDailyIndex(DateTimeOffset start, DateTimeOffset now, int count) => count <= 0 ? -1 : Math.Clamp((int)Math.Floor((now - start).TotalDays), 0, count - 1);
    private UIElement DailyDetail(SeasonalEvent e, DateTimeOffset start, DateTimeOffset seriesEnd, bool showReward)
    {
        var panel = new Grid { Margin = new(19, 15, 19, 16) }; panel.RowDefinitions.Add(new() { Height = new(30) }); panel.RowDefinitions.Add(new()); panel.RowDefinitions.Add(new() { Height = new(43) });
        var icon = Icon("star", 28, Brush("#8BF2AB")); icon.Margin = new(0, 0, 17, 0); panel.Children.Add(Row(icon, Text(e.Name, 19, bold: true)));
        var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var requirement = RequirementText(e, 17); requirement.TextWrapping = TextWrapping.Wrap; requirement.TextTrimming = TextTrimming.None; description.Children.Add(requirement);
        if (showReward) description.Children.Add(Row(Text(Points(e.Points) + "   ", 15), Reward(e.RewardKind, e.Reward, 15)));
        Grid.SetRow(description, 1); panel.Children.Add(description);
        var end = start.AddDays(7); var time = Text("", 22, Brush("#C6DCEE"), true);
        var label = Text("", 16);
        BindClock(panel, () =>
        {
            var now = Now;
            if (now >= seriesEnd)
            {
                label.Text = L("有效期", "Availability");
                time.Text = DateRange(start, end);
                return;
            }
            var remaining = (now < start ? start : end) - now;
            label.Text = now < start ? L("距解锁", "Unlocks in") : now >= end ? L("已结束", "Expired") : L("距失效", "Expires in");
            time.Text = now >= end ? FormattableString.Invariant($"{end:yyyy.MM.dd HH:mm}") : $"{(int)remaining.TotalDays}{L("天", "d")} {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        });
        var line = new Grid();
        line.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new());
        var symbol = Icon("sand", 25); symbol.Margin = new(0, 0, 17, 0);
        line.Children.Add(Row(symbol, label));
        var timeFit = new Viewbox
        {
            Child = time, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new(8, 0, 0, 0)
        };
        Grid.SetColumn(timeFit, 1);
        line.Children.Add(timeFit);
        var footer = new Border { BorderThickness = new(0, 1, 0, 0), BorderBrush = Brush("#3F5967"), Padding = new(0, 12, 0, 0), Child = line }; Grid.SetRow(footer, 2); panel.Children.Add(footer);
        return panel;
    }
    private void BuildMonthlyRivals()
    {
        var grid = monthlyCells;
        var head = Icon("layers", 29); head.Margin = new(0, 0, 20, 0); grid.Children.Add(Row(head, Text(L("每月劲敌", "Monthly rivals"), 20, bold: true)));
        SeasonalEvent? Rival(int index) => board.Shared.Where(e => e.Type == "Monthly Rivals").ElementAtOrDefault(index);
        for (var i = 0; i < 2; i++)
        {
            var index = i;
            var stack = new Grid { Margin = new(25, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            stack.ColumnDefinitions.Add(new() { Width = new(40) }); stack.ColumnDefinitions.Add(new());
            stack.RowDefinitions.Add(new() { Height = GridLength.Auto }); stack.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var symbol = Icon("trophy", 25); symbol.HorizontalAlignment = HorizontalAlignment.Left; stack.Children.Add(symbol);
            var name = ChangingText(() => Rival(index)?.Name ?? "—", 18, bold: true); Grid.SetColumn(name, 1); stack.Children.Add(name);
            var car = ChangingText(() => Rival(index)?.Requirement ?? "—", 16, Muted); car.Margin = new(0, 3, 0, 0); Grid.SetColumn(car, 1); Grid.SetRow(car, 1); stack.Children.Add(car);
            var cell = new Border { BorderBrush = Brush("#496270"), BorderThickness = new(1, 0, 0, 0), Child = WithFooterMark(stack, () => Rival(index)) }; Grid.SetColumn(cell, i + 1); grid.Children.Add(cell);
        }
        var wheel = Row(Icon("wheel", 24), ChangingText(() => "   " + (Rival(0)?.Reward ?? "—"), 17)); wheel.Margin = new(28, 0, 0, 0); Grid.SetColumn(wheel, 3); grid.Children.Add(wheel);
        var badge = new Grid { Margin = new(27, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; badge.ColumnDefinitions.Add(new() { Width = new(34) }); badge.ColumnDefinitions.Add(new());
        var badgeIcon = Icon("badge", 24); badgeIcon.HorizontalAlignment = HorizontalAlignment.Left; badge.Children.Add(badgeIcon);
        var badgeName = ChangingText(() => string.Join(" / ", board.Shared.Where(e => e.Type == "Badge").Select(e => e.Reward)), 17); Grid.SetColumn(badgeName, 1); badge.Children.Add(badgeName); Grid.SetColumn(badge, 4); grid.Children.Add(badge);
        monthlyRivals = Panel(grid, padding: new(24, 8, 14, 8));
        layout.Children.Add(monthlyRivals);
    }
}
