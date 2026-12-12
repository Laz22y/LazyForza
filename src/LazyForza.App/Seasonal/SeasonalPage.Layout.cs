using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LazyForza.Seasonal;

public sealed partial class SeasonalPage
{
    private const double WideWidth = 1297;
    private const double CompactWidth = 826;
    private const double NarrowWidth = 630;
    private const double ActivityGap = 14;
    private readonly Canvas header = new();
    private readonly Canvas heading = new();
    private readonly Grid seasonCountdown = new();
    private readonly UniformGrid rewardCells = new();
    private readonly Grid activityColumns = new();
    private readonly StackPanel eventsColumn = new();
    private readonly StackPanel challengesColumn = new();
    private SeasonSelector tabs = null!;
    private SeasonalSeriesButton history = null!;
    private SeasonalPicker unitPicker = null!;
    private PreviewCard rewards = null!;
    private double boardWidth = WideWidth;

    private void BuildLayout()
    {
        layout.Children.Add(header);
        for (var i = 0; i < 3; i++) activityColumns.ColumnDefinitions.Add(new());
        activityColumns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        activityColumns.RowDefinitions.Add(new() { Height = GridLength.Auto });
        activityColumns.Children.Add(eventsColumn);
        activityColumns.Children.Add(challengesColumn);
        layout.Children.Add(activityColumns);
        AddRegions(eventsColumn, "races", "stunts", "online", "extras");
        AddRegions(challengesColumn, "weekly", "daily");
        AddRegions(layout, "rivals", "badges");
    }

    private void AddRegions(Panel parent, params string[] names)
    {
        foreach (var name in names)
        {
            var region = new ContentRegion { Margin = new(0, 0, 0, ActivityGap) };
            regions.Add(name, region);
            parent.Children.Add(region);
        }
    }

    internal ScrollViewer CreateViewport()
    {
        var view = new Viewbox
        {
            Child = this,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var viewport = new ScrollViewer
        {
            Content = view,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        viewport.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            // Reserve space before choosing a layout so the scrollbar cannot change the breakpoint.
            var available = Math.Max(1, e.NewSize.Width - SystemParameters.VerticalScrollBarWidth);
            var width = available >= 1130 ? WideWidth : available >= 670 ? CompactWidth : NarrowWidth;
            if (width != boardWidth)
            {
                boardWidth = width;
                ArrangeBoard();
            }
            view.Width = Math.Min(width, available);
        };
        return viewport;
    }

    private void ArrangeBoard()
    {
        var wide = boardWidth == WideWidth;
        var narrow = boardWidth == NarrowWidth;
        layout.Width = boardWidth;
        Position(heading, 0, 0, 403, 46);
        if (wide)
        {
            Position(tabs, 400, 0, 370, 42);
            Position(seasonCountdown, 776, 0, 192, 42);
            Position(history, boardWidth - 318, 0, 212, 48);
        }
        else if (narrow)
        {
            Position(tabs, 0, 54, 331, 42);
            Position(seasonCountdown, 340, 54, 187, 42);
            Position(history, boardWidth - 196, 0, 196, 48);
        }
        else
        {
            Position(tabs, 0, 54, 374, 42);
            Position(seasonCountdown, 390, 54, 244, 42);
            Position(history, boardWidth - 306, 0, 200, 48);
        }
        Position(unitPicker, boardWidth - 94, narrow ? 54 : 0, 94, 42);

        rewardCells.Columns = wide ? 4 : 2;
        for (var i = 0; i < rewardCells.Children.Count; i++)
        {
            var cell = (Border)rewardCells.Children[i];
            cell.BorderThickness = new(i % rewardCells.Columns == 0 ? 0 : 1, i < rewardCells.Columns ? 0 : 1, 0, 0);
        }
        var rewardsY = wide ? 63 : 110;
        var rewardsHeight = wide ? 92 : 180;
        Position(rewards, 0, rewardsY, boardWidth, rewardsHeight);
        completionProgressRail.Width = narrow ? 36 : 75;
        Position(completionToolbar, 0, rewardsY + rewardsHeight + 10, boardWidth, 42);

        header.Height = rewardsY + rewardsHeight + 62;
        activityColumns.ColumnDefinitions[0].Width = new(wide ? CompactWidth : boardWidth);
        activityColumns.ColumnDefinitions[1].Width = new(wide ? 20 : 0);
        activityColumns.ColumnDefinitions[2].Width = new(wide ? 1 : 0, GridUnitType.Star);
        Grid.SetRow(challengesColumn, wide ? 0 : 1);
        Grid.SetColumn(challengesColumn, wide ? 2 : 0);
    }

    private static void Position(FrameworkElement element, double x, double y, double width, double height)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        element.Width = width;
        element.Height = height;
    }

    private sealed class ActivityTiles(int maxColumns, double minimumWidth) : UniformGrid
    {
        internal static int ColumnsFor(double width, int count, int maxColumns, double minimumWidth)
        {
            var columns = double.IsPositiveInfinity(width) ? maxColumns : Math.Max(1, (int)(width / minimumWidth));
            return Math.Max(1, Math.Min(count, Math.Min(columns, maxColumns)));
        }

        protected override Size MeasureOverride(Size constraint)
        {
            Columns = ColumnsFor(constraint.Width, Children.Count, maxColumns, minimumWidth);
            return base.MeasureOverride(constraint);
        }
    }
}
