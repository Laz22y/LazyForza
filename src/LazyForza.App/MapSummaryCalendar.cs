using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using V = LazyForza.App.MapSummaryVisuals;

namespace LazyForza.App;

internal sealed class MapSummaryCalendar : UserControl
{
    private readonly StackPanel root = new();
    private readonly int terminalMode;
    private readonly Action<DateOnly> selected;
    private readonly Func<DateOnly, int, bool>? hasRecords;
    private DateOnly date;
    private int mode;
    private DateOnly? rangeStart, rangeEnd;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    internal MapSummaryCalendar(DateOnly date, int mode, Action<DateOnly> selected, Func<DateOnly, int, bool>? hasRecords = null)
    {
        this.date = date; this.mode = terminalMode = mode; this.selected = selected;
        this.hasRecords = hasRecords;
        Content = root; Render();
    }
    internal void SetDate(DateOnly value) { date = value; mode = terminalMode; Render(); }
    internal void SetRange(DateOnly start, DateOnly end) { rangeStart = start; rangeEnd = end; Render(); }
    private void Render()
    {
        root.Children.Clear();
        var header = new Grid { Margin = new(0, 0, 0, 12) }; header.ColumnDefinitions.Add(new() { Width = new(34) }); header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new() { Width = new(34) });
        void Move(int direction) { date = mode == 0 ? date.AddMonths(direction) : date.AddYears(direction * (mode == 2 ? 12 : 1)); if (date.Year < 1900) date = new(1900, 1, 1); Render(); }
        var firstYear = Math.Max(1900, date.Year - (date.Year - 1900) % 12);
        var previous = V.Action(V.T("上一页日期", "Previous dates"), () => Move(-1), V.Icon("previous", 12), true); previous.Padding = new(8); previous.IsEnabled = mode == 2 ? firstYear > 1900 : date.Year > 1900 || mode == 0 && date.Month > 1; header.Children.Add(previous);
        var caption = mode switch { 0 => V.T($"{date:yyyy年M月}", date.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en"))), 1 => date.Year.ToString(CultureInfo.InvariantCulture), _ => $"{firstYear} — {firstYear + 11}" };
        var title = V.Action(caption, () => { mode = Math.Min(2, mode + 1); Render(); }, plain: true); Grid.SetColumn(title, 1); header.Children.Add(title);
        var next = V.Action(V.T("下一页日期", "Next dates"), () => Move(1), V.Icon("next", 12), true); next.Padding = new(8);
        next.IsEnabled = mode == 0 ? date.Year < Today.Year || date.Month < Today.Month && date.Year == Today.Year : mode == 1 ? date.Year < Today.Year : firstYear + 11 < Today.Year;
        Grid.SetColumn(next, 2); header.Children.Add(next); root.Children.Add(header);
        var choices = new UniformGrid { Columns = mode == 0 ? 7 : 3 };
        if (mode == 0)
        {
            foreach (var weekday in V.T("一 二 三 四 五 六 日", "M T W T F S S").Split(' '))
                choices.Children.Add(new Border { Height = 28, Child = V.Label(weekday, 12, color: V.Muted), HorizontalAlignment = HorizontalAlignment.Center });
            var first = new DateOnly(date.Year, date.Month, 1); var offset = ((int)first.DayOfWeek + 6) % 7;
            for (var i = 0; i < 42; i++)
            {
                var candidate = first.AddDays(i - offset);
                choices.Children.Add(Choice(candidate, candidate.Day.ToString(CultureInfo.InvariantCulture), candidate.Month == date.Month));
            }
        }
        else
            for (var i = 0; i < 12; i++)
            {
                var candidate = mode == 1 ? new DateOnly(date.Year, i + 1, 1) : new DateOnly(firstYear + i, 1, 1);
                var label = mode == 1 ? V.T($"{i + 1}月", candidate.ToString("MMM", CultureInfo.GetCultureInfo("en"))) : candidate.Year.ToString(CultureInfo.InvariantCulture);
                choices.Children.Add(Choice(candidate, label, true));
            }
        root.Children.Add(choices);
    }
    private Button Choice(DateOnly candidate, string label, bool inMonth)
    {
        var available = hasRecords?.Invoke(candidate, mode) ?? true;
        var active = mode == 0 ? rangeStart is { } start && rangeEnd is { } end ? candidate >= start && candidate <= end : candidate == date :
            mode == 1 ? candidate.Year == date.Year && candidate.Month == date.Month : candidate.Year == date.Year;
        var button = V.Action(candidate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), () =>
        {
            date = candidate;
            if (mode == terminalMode) selected(candidate);
            else { mode--; Render(); }
        }, V.Label(label, 13, color: !available ? V.Empty : inMonth ? V.Ink : V.Muted));
        if (!available) button.ToolTip = V.T("无足迹", "No footprints");
        button.Height = mode == 0 ? 32 : 42; button.Padding = new(1); button.Margin = new(2);
        button.BorderThickness = new(active ? 1 : 0);
        button.BorderBrush = V.Accent;
        button.Background = active ? (available ? V.Selection : new SolidColorBrush(Color.FromRgb(24, 35, 43))) : Brushes.Transparent;
        button.IsEnabled = candidate >= new DateOnly(1900, 1, 1) && candidate <= Today;
        return button;
    }
}
