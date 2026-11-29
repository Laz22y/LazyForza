using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.Seasonal;

public sealed partial class SeasonalPage
{
    private enum CompletionMode { Normal, Batch, Undo }
    private readonly SeasonalCompletionLedger completion;
    private readonly HashSet<SeasonalActivityKey> selection = [];
    private event Action? ProgressChanged;
    private CompletionMode editMode;
    private SeasonalActivityKey? armed;
    private long armedAt;
    private int lastAvailable = -1;
    private SeasonalScore weekScore;
    private SeasonalScore seriesScore;
    private PreviewCard completionToolbar = null!;
    private Border completionProgressRail = null!;

    private IEnumerable<SeasonalEvent> Activities() =>
        board.Events.Concat(board.Shared).Where(e => e.ProgressKey.HasValue);

    private bool IsAvailable(SeasonalEvent e) => e.AvailableFrom <= Now;

    private void RefreshProgress()
    {
        lastAvailable = Activities().Count(IsAvailable);
        selection.RemoveWhere(completion.IsComplete);
        weekScore = SeasonalProgress.ScoreWeek(board, completion);
        seriesScore = SeasonalProgress.Score(board.Shared.Concat(
            series.Seasons.SelectMany((week, index) => SeasonalProgress.Bind(week.Events, series.Number, (SeasonalScope)index, week.Start))), completion);
        ProgressChanged?.Invoke();
    }

    private void SetCompletionMode(CompletionMode mode)
    {
        editMode = mode;
        armed = null;
        selection.Clear();
        RefreshProgress();
    }

    private bool SaveCompletion(IEnumerable<SeasonalActivityKey> keys, bool completed)
    {
        try { return completion.Set(keys, completed, Now); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(L("未能保存完成记录。", "Could not save completion records.") + Environment.NewLine + e.Message,
                L("季节赛", "Festival Playlist"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void ObserveProgress(FrameworkElement element, Action update)
    {
        element.Loaded += (_, _) => { ProgressChanged += update; update(); };
        element.Unloaded += (_, _) => ProgressChanged -= update;
        update();
    }

    private void BuildCompletionToolbar()
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var status = Text("", 14, Muted);
        var points = Text("", 14, Cyan);
        points.Margin = new(10, 0, 0, 0);
        var progressScale = new ScaleTransform(0, 1);
        completionProgressRail = new Border
        {
            Width = 75, Height = 4, Background = Brush("#233745"), CornerRadius = new(2),
            VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0),
            Child = new Border { Background = Brush("#69C9D9"), CornerRadius = new(2), RenderTransform = progressScale }
        };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(Row(completionProgressRail, status, points));
        var batch = Add(Row(Icon("layers", 14), Text(L("批量标记", "Mark multiple"), 13, White)),
            () => SetCompletionMode(CompletionMode.Batch));
        var undo = Add(L("选择撤销已完成项", "Choose completed items to undo"), () => SetCompletionMode(CompletionMode.Undo));
        var count = Text("", 14, Cyan); actions.Children.Add(count);
        var all = Add(L("全选可标记", "Select eligible"), () =>
        {
            var available = Pending();
            if (available.All(selection.Contains)) selection.Clear(); else selection.UnionWith(available);
            ProgressChanged?.Invoke();
        });
        var commit = Add(L("标记完成", "Mark complete"), () =>
        {
            if (SaveCompletion(selection.ToArray(), true)) SetCompletionMode(CompletionMode.Normal);
        });
        var cancel = Add(L("取消", "Cancel"), () => SetCompletionMode(CompletionMode.Normal));
        var undoLabel = Text(L("选择撤销已完成项", "Choose completed items to undo"), 13, Brush("#EDABB4"));
        actions.Children.Add(undoLabel);
        var exit = Add(L("退出撤销", "Exit undo"), () => SetCompletionMode(CompletionMode.Normal));
        foreach (var ghost in new[] { undo, all, cancel })
        {
            ghost.Background = Brushes.Transparent;
            ghost.BorderBrush = Brushes.Transparent;
        }
        commit.Background = Brush("#16404D");
        commit.BorderBrush = Brush("#4CABB9");
        ObserveProgress(row, () =>
        {
            var activities = Activities().ToArray();
            var done = activities.Count(e => completion.IsComplete(e.ProgressKey!.Value));
            status.Text = L("已完成 ", "Completed ") + $"{done} / {activities.Length}";
            points.Text = $"{weekScore.Points} / {weekScore.TotalPoints}" + L(" 分", " pts");
            AnimateProgress(progressScale, activities.Length == 0 ? 0 : (double)done / activities.Length);
            count.Text = L($"已选 {selection.Count} 项", $"{selection.Count} selected");
            Show(batch, CompletionMode.Normal); Show(undo, CompletionMode.Normal);
            Show(all, CompletionMode.Batch); Show(commit, CompletionMode.Batch); Show(cancel, CompletionMode.Batch); Show(count, CompletionMode.Batch);
            Show(exit, CompletionMode.Undo); Show(undoLabel, CompletionMode.Undo);
            var available = activities.Where(IsAvailable);
            undo.IsEnabled = available.Any(e => completion.IsComplete(e.ProgressKey!.Value));
            batch.IsEnabled = all.IsEnabled = available.Any(e => !completion.IsComplete(e.ProgressKey!.Value));
            commit.IsEnabled = selection.Count > 0;
        });
        completionToolbar = Panel(row, padding: new(14, 0, 7, 0));
        completionToolbar.Name = "SeasonalCompletionToolbar";
        layout.Children.Add(completionToolbar);

        SeasonalActivityKey[] Pending() => Activities().Where(IsAvailable).Select(e => e.ProgressKey!.Value)
            .Where(k => !completion.IsComplete(k)).ToArray();
        void Show(UIElement control, CompletionMode mode) => control.Visibility = editMode == mode ? Visibility.Visible : Visibility.Collapsed;
        Button Add(object title, Action click)
        {
            var button = Button(title, click);
            button.Height = 29; button.FontSize = 13; button.Margin = new(7, 0, 0, 0); button.Padding = new(9, 0, 9, 0);
            actions.Children.Add(button);
            return button;
        }
    }

    private Grid WithFooterMark(UIElement content, Func<SeasonalEvent?> item)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new());
        grid.RowDefinitions.Add(new() { Height = new(28) });
        grid.Children.Add(content);
        var mark = CompletionMark(item);
        mark.Margin = new(0, 0, 8, 0);
        Grid.SetRow(mark, 1);
        grid.Children.Add(mark);
        return grid;
    }

    private Grid WithMark(UIElement content, Func<SeasonalEvent?> item, Thickness margin = default, int row = 0)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(content);
        var mark = CompletionMark(item);
        mark.Margin = new(7 + margin.Left, margin.Top, margin.Right, margin.Bottom);
        Grid.SetColumn(mark, 1);
        grid.Children.Add(mark);
        Grid.SetRow(grid, row);
        return grid;
    }

    private Button CompletionMark(Func<SeasonalEvent?> getItem)
    {
        var label = Text("", 12);
        var icon = ProgressGlyph();
        var content = Row(icon, label);
        label.Margin = new(4, 0, 0, 0);
        var button = Button(content, () =>
        {
            if (getItem() is not { ProgressKey: { } key } item || !IsAvailable(item)) return;
            if (editMode == CompletionMode.Undo)
            {
                if (!completion.IsComplete(key)) return;
                if (armed != key) { armed = key; armedAt = Stopwatch.GetTimestamp(); ProgressChanged?.Invoke(); }
                else if (Stopwatch.GetElapsedTime(armedAt).TotalMilliseconds >= 420)
                {
                    armed = null;
                    SaveCompletion([key], false);
                    ProgressChanged?.Invoke();
                }
            }
            else if (!completion.IsComplete(key))
            {
                if (editMode == CompletionMode.Batch)
                {
                    if (!selection.Add(key)) selection.Remove(key);
                    ProgressChanged?.Invoke();
                }
                else SaveCompletion([key], true);
            }
        });
        button.Padding = new(5, 0, 5, 0);
        button.Height = 25;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.Name = "SeasonalCompletionMark";
        string? visual = null;
        ObserveProgress(button, () =>
        {
            var entry = getItem();
            button.Visibility = entry?.ProgressKey is null ? Visibility.Collapsed : Visibility.Visible;
            if (entry is not { ProgressKey: { } key }) return;
            var done = completion.IsComplete(key);
            var reversing = editMode == CompletionMode.Undo && done;
            var confirm = reversing && armed == key;
            var selected = editMode == CompletionMode.Batch && selection.Contains(key);
            var available = IsAvailable(entry);
            var state = confirm ? "confirm" : reversing ? "undo" : done ? "done" : selected ? "selected" : available ? "open" : "locked";
            button.IsEnabled = available && (reversing || !done && editMode != CompletionMode.Undo);
            AutomationProperties.SetName(button, entry.Name + " " + (state switch
            {
                "confirm" => L("确认撤销", "Confirm undo"), "undo" => L("撤销", "Undo"),
                "done" => L("已完成", "Completed"), "selected" => L("已选择", "Selected"),
                "locked" => L("未解锁", "Locked"), _ => L("标记完成", "Mark complete")
            }));
            if (state == visual) return;
            var wasUndo = visual is "undo" or "confirm";
            visual = state;
            label.Text = state switch
            {
                "confirm" => L("确认撤销", "Confirm undo"), "undo" => L("撤销", "Undo"),
                "done" => L("已完成", "Completed"), "selected" => L("已选择", "Selected"),
                "locked" => L("未解锁", "Locked"), _ => L("标记完成", "Mark complete")
            };
            label.Foreground = reversing ? Brush("#FFC3CB") : done ? Brush("#C0F2EA") : White;
            SetProgressGlyph(icon, reversing ? "undo" : done || selected ? "check" : available ? "empty" : "lock",
                reversing ? Brush("#FFC3CB") : done || selected ? Brush("#91EEDE") : Muted);
            button.BorderBrush = Brush(reversing ? "#885461" : done || selected ? "#405F64" : "#334E5C");
            button.Background = Brush(confirm ? "#662F3D" : reversing ? "#472C34" : done || selected ? "#163639" : "#142630");
            var minimumWidth = state switch
            {
                "confirm" => english ? 107d : 94d,
                "undo" => 67d,
                "open" => english ? 108d : 81d,
                _ => english ? 92d : 71d
            };
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var chromeWidth = button.Padding.Left + button.Padding.Right + button.BorderThickness.Left + button.BorderThickness.Right;
            var width = Math.Max(minimumWidth, Math.Ceiling(content.DesiredSize.Width + chromeWidth));
            var previous = button.ActualWidth;
            button.BeginAnimation(WidthProperty, null);
            button.Width = width;
            if (reversing && wasUndo && previous > 0 && SystemParameters.ClientAreaAnimation)
                button.BeginAnimation(WidthProperty, new DoubleAnimation(previous, width, TimeSpan.FromMilliseconds(170))
                { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        });
        return button;
    }

    private static System.Windows.Shapes.Path ProgressGlyph() => new()
    {
        Width = 14, Height = 14, StrokeThickness = 1.55, Stretch = Stretch.None,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static void SetProgressGlyph(System.Windows.Shapes.Path glyph, string kind, Brush ink)
    {
        glyph.Stroke = ink;
        glyph.Data = Geometry.Parse(kind switch
        {
            "check" => "M 2.5,7 L 5.5,10 L 11.5,4",
            "undo" => "M 6,3 L 2.5,6.5 L 6,10 M 2.5,6.5 H 9 C 11,6.5 12,7.5 12,10.5",
            "lock" => "M 4,6 V 5 A 3,3 0 0 1 10,5 V 6 M 3,6 H 11 V 12 H 3 Z",
            _ => "M 3,3 H 11 V 11 H 3 Z"
        });
    }

    private Grid RewardStatus(UIElement title, Func<int?> threshold, bool week)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(title);
        var icon = ProgressGlyph();
        SetProgressGlyph(icon, "check", Brush("#9AEDE2"));
        var text = Text("", 12, Muted);
        var status = Row(icon, text);
        text.Margin = new(4, 0, 0, 0);
        Grid.SetColumn(status, 1); grid.Children.Add(status);
        ObserveProgress(grid, () =>
        {
            var score = week ? weekScore : seriesScore;
            var target = threshold();
            var reached = score.Reaches(target);
            icon.Visibility = reached ? Visibility.Visible : Visibility.Collapsed;
            text.Text = reached ? L("已达标", "Target met") : target is { } value ? $"{score.Points} / {value}" : "";
            text.Foreground = reached ? Brush("#9AEDE2") : Muted;
        });
        return grid;
    }

    private Border RewardRail(Func<int?> threshold, bool week)
    {
        var scale = new ScaleTransform(0, 1);
        var fill = new Border { Background = Brush(week ? "#73D9D5" : "#82A9F5"), CornerRadius = new(2), RenderTransform = scale };
        var track = new Border { Height = 3, Margin = new(0, 6, 0, 0), CornerRadius = new(2), Background = Brush("#233C48"), Child = fill };
        ObserveProgress(track, () =>
        {
            var target = threshold();
            var score = week ? weekScore : seriesScore;
            var value = target is > 0 ? Math.Clamp((double)score.Points / target.Value, 0, 1) : 0;
            AnimateProgress(scale, value);
        });
        return track;
    }

    private static void AnimateProgress(ScaleTransform scale, double value)
    {
        if (Math.Abs(value - (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty)) < .001) return;
        var previous = scale.ScaleX;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.ScaleX = value;
        if (SystemParameters.ClientAreaAnimation)
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(previous, value, TimeSpan.FromMilliseconds(250))
            { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
