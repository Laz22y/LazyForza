using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using V = LazyForza.App.MapSummaryVisuals;

namespace LazyForza.App;

internal sealed class MapDateRangePicker : StackPanel
{
    internal MapDateRangePicker(DateOnly from, DateOnly to, Action<DateOnly, DateOnly> apply, Func<DateOnly, int, bool>? hasRecords = null)
    {
        var choosingEnd = false;
        var selectors = new UniformGrid { Columns = 2, Margin = new(0, 0, 0, 14) };
        MapSummaryCalendar? calendar = null;
        var start = V.Action(V.T("开始日期", "Start date"), () => { choosingEnd = false; calendar!.SetDate(from); });
        var end = V.Action(V.T("结束日期", "End date"), () => { choosingEnd = true; calendar!.SetDate(to); });
        start.Margin = new(0, 0, 6, 0); end.Margin = new(6, 0, 0, 0);
        selectors.Children.Add(start); selectors.Children.Add(end); Children.Add(selectors);
        void Refresh()
        {
            start.Content = V.Label($"{from:yyyy.MM.dd}", 13, color: choosingEnd ? V.Muted : V.Accent);
            end.Content = V.Label($"{to:yyyy.MM.dd}", 13, color: choosingEnd ? V.Accent : V.Muted);
            calendar?.SetRange(from, to);
        }
        calendar = new(from, 0, selected =>
        {
            if (choosingEnd) { to = selected; if (from > to) from = to; }
            else { from = selected; if (to < from) to = from; choosingEnd = true; }
            Refresh();
        }, hasRecords);
        start.Click += (_, _) => Refresh(); end.Click += (_, _) => Refresh(); Refresh(); Children.Add(calendar);
        var accept = V.Action(V.T("应用", "Apply"), () => apply(from, to));
        accept.Margin = new(0, 12, 0, 0); Children.Add(accept);
    }
}
