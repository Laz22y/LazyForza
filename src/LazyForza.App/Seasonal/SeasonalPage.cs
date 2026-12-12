using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
    private readonly StackPanel layout = new()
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
        BuildLayout();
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
        RenderBoard();
        ArrangeBoard();
        var delay = 0;
        foreach (UIElement child in header.Children) { Enter(child, delay); delay += 24; }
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
        series = selected; season = seasonIndex; board = GetBoard();
        SetCompletionMode(CompletionMode.Normal);
        foreach (var update in boardUpdates) update(true);
        foreach (var update in clockUpdates.ToArray()) update();
        RenderBoard();
    }
    private void Place(string id, SeasonalEvent[] items, Func<SeasonalEvent[], FrameworkElement> create, bool shared = false)
    {
        var region = regions[id];
        if (items.Length == 0)
        {
            region.Clear();
            region.Visibility = Visibility.Collapsed;
            return;
        }
        region.Visibility = Visibility.Visible;
        region.Set(JsonSerializer.Serialize(new { series.Number, Season = shared ? -1 : season, items }), () => create(items));
    }
    private void RenderBoard()
    {
        var races = board.Events.Where(IsRace).OrderBy(e => e.Type switch
        {
            "Horizon Life - The Trial" => 0,
            "Championship" when e.RaceType == "街头" => 1,
            "Championship" => 2,
            _ => 3
        }).ToArray();
        Place("races", races, items => ActivityGroup("flag", L("季节赛事", "Seasonal races"), items, RaceCard));
        Place("stunts", board.Events.Where(IsStunt).ToArray(),
            items => ActivityGroup("gauge", L("特技目标", "PR stunts"), items, StuntCard, maxColumns: 3, minimumWidth: 240));
        Place("online", board.Events.Where(IsOnline).ToArray(),
            items => ActivityGroup("game", L("线上活动", "Online events"), items, ExtraCard));
        Place("extras", board.Events.Concat(board.Shared).Where(IsExtra).ToArray(),
            items => ActivityGroup("box", L("其他活动", "Other events"), items, ExtraCard));
        Place("weekly", board.Events.Where(e => e.Type == "Weekly Challenge").ToArray(), Weekly);
        Place("daily", board.Events.Where(e => e.Type == "Daily Challenge").ToArray(), Daily);
        Place("rivals", board.Shared.Where(e => e.Type == "Monthly Rivals").ToArray(),
            items => ActivityGroup("layers", L("每月劲敌", "Monthly rivals"), items, ExtraCard), shared: true);
        Place("badges", board.Shared.Where(e => e.Type == "Badge").ToArray(),
            items => ActivityGroup("badge", L("徽章", "Badges"), items, ExtraCard), shared: true);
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
        header.Children.Add(heading);
        At(heading, Icon("trophy", 31), 0, 3, 32, 32);
        At(heading, Text(L("季节赛", "Playlist"), 28, bold: true), 51, 0, 114, 42);
        At(heading, new Border { Background = Brush("#49616B") }, 170, 9, 1, 25);
        var seriesTime = Text("", 15, Muted); At(heading, seriesTime, 187, 3, 212, 34);
        BindClock(seriesTime, () => seriesTime.Text = Period(series.Seasons[0].Start, series.Seasons[^1].End, L("系列", "Series")));
        tabs = new SeasonSelector(season, index => Select(series.Number, index), english);
        boardUpdates.Add(animate => tabs.Select(season, animate));
        header.Children.Add(tabs);
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(24) });
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(12) });
        seasonCountdown.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        seasonCountdown.Children.Add(Icon("clock", 24));
        var seasonTime = Text("", 16);
        seasonTime.TextAlignment = TextAlignment.Center; seasonTime.TextTrimming = TextTrimming.None;
        var timeFit = new Viewbox { Child = seasonTime, StretchDirection = StretchDirection.DownOnly };
        Grid.SetColumn(timeFit, 2); seasonCountdown.Children.Add(timeFit);
        header.Children.Add(seasonCountdown);
        BindClock(seasonTime, () => seasonTime.Text = Period(board.Start, board.End, L("本季", "Season"), precise: true));
        history = new SeasonalSeriesButton(english, covers);
        void UpdateSeriesButton() => history.ShowSeries(series, catalog.ActiveAt(Now)?.Series == series, english);
        BindClock(history, UpdateSeriesButton);
        history.Click += (_, _) =>
        {
            if (Window.GetWindow(this) is not { IsVisible: true } owner) return;
            CreateSeriesGallery(owner).ShowDialog();
            history.RefreshCover(series);
            if (history.IsVisible) history.Focus();
        };
        header.Children.Add(history);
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
        header.Children.Add(unitPicker);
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
        header.Children.Add(rewards);
    }
}
