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
    private const int StuntColumns = 3;
    private const int OnlineColumns = 3;
    private const double StuntTileWidth = 234;
    private const double OnlineTileWidth = 300;
    private readonly Canvas heading = new();
    private readonly Grid seasonCountdown = new();
    private readonly UniformGrid rewardCells = new();
    private readonly Grid monthlyCells = new();
    private SeasonSelector tabs = null!;
    private SeasonalSeriesButton history = null!;
    private SeasonalPicker unitPicker = null!;
    private PreviewCard rewards = null!;
    private PreviewCard monthlyRivals = null!;
    private double boardWidth = WideWidth;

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

        var top = rewardsY + rewardsHeight + 60;
        var eventWidth = wide ? CompactWidth : boardWidth;
        var eventBottom = ArrangeEvents(eventWidth, top, narrow);
        var challengeX = wide ? 846 : 0;
        var challengeWidth = wide ? 451 : boardWidth;
        var challengeTop = wide ? top : eventBottom;
        Position(regions["weekly"], challengeX, challengeTop, challengeWidth, 189);
        Position(regions["daily"], challengeX, challengeTop + 201, challengeWidth, 457);

        ArrangeMonthlyRivals(wide);
        var monthlyY = Math.Max(eventBottom, challengeTop + 678);
        var monthlyHeight = wide ? 99 : 184;
        Position(monthlyRivals, 0, monthlyY, boardWidth, monthlyHeight);
        layout.Height = monthlyY + monthlyHeight + 20;
    }

    private double ArrangeEvents(double width, double top, bool narrow)
    {
        var y = top;
        if (regions.TryGetValue("trial", out var feature))
        {
            var featuredWidth = narrow || !regions.ContainsKey("championship-1") ? width : 399;
            Position(feature, 0, y + 9, featuredWidth, 273);
            var championshipX = narrow ? 0 : featuredWidth + 11;
            var championshipY = narrow ? y + 282 + ActivityGap : y + 9;
            var raceGap = narrow ? ActivityGap : 9;
            championshipY = Place("championship-1", championshipX, championshipY, width - championshipX, 132, raceGap);
            championshipY = Place("championship-2", championshipX, championshipY, width - championshipX, 132, raceGap);
            y = Math.Max(y + 282 + ActivityGap, championshipY);
        }
        PlaceSection("stunts", Math.Min(board.Events.Count(IsStunt), StuntColumns), StuntColumns, StuntTileWidth, 98);
        PlaceSection("online", board.Events.Count(IsOnline), OnlineColumns, OnlineTileWidth, 124);

        if (regions.ContainsKey("extra-1") && !narrow)
        {
            var extraWidth = (width - 20) / 2;
            Place("extra-0", 0, y, extraWidth, 116, ActivityGap);
            y = Place("extra-1", extraWidth + 20, y, extraWidth, 116, ActivityGap);
        }
        else
        {
            y = Place("extra-0", 0, y, width, 116, ActivityGap);
            y = Place("extra-1", 0, y, width, 116, ActivityGap);
        }
        return y;

        double Place(string id, double x, double cardY, double cardWidth, double cardHeight, double gap)
        {
            if (!regions.TryGetValue(id, out var region)) return cardY;
            Position(region, x, cardY, cardWidth, cardHeight);
            return cardY + cardHeight + gap;
        }

        void PlaceSection(string id, int tileCount, int maxColumns, double minimumWidth, double rowHeight)
        {
            if (tileCount == 0) return;
            var columns = ActivityTiles.ColumnsFor(width - 42, tileCount, maxColumns, minimumWidth);
            var rows = (tileCount + columns - 1) / columns;
            y = Place(id, 0, y, width, 62 + rows * rowHeight, ActivityGap);
        }
    }

    private void ArrangeMonthlyRivals(bool wide)
    {
        monthlyCells.RowDefinitions.Clear();
        monthlyCells.ColumnDefinitions.Clear();
        if (wide)
        {
            foreach (var width in new[] { english ? 218.0 : 170.0, 290, 290, 240, english ? 219 : 267 })
                monthlyCells.ColumnDefinitions.Add(new() { Width = new(width, GridUnitType.Star) });
        }
        else
        {
            monthlyCells.ColumnDefinitions.Add(new());
            monthlyCells.ColumnDefinitions.Add(new());
            monthlyCells.RowDefinitions.Add(new() { Height = new(36) });
            monthlyCells.RowDefinitions.Add(new());
            monthlyCells.RowDefinitions.Add(new() { Height = new(37) });
        }

        for (var i = 0; i < monthlyCells.Children.Count; i++)
        {
            var child = monthlyCells.Children[i];
            Grid.SetColumnSpan(child, !wide && i == 0 ? 2 : 1);
            Grid.SetColumn(child, wide ? i : i == 0 ? 0 : (i - 1) % 2);
            Grid.SetRow(child, wide ? 0 : (i + 1) / 2);
            if (child is Border rival)
                rival.BorderThickness = new(!wide && i == 1 ? 0 : 1, 0, 0, 0);
        }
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
            for (var i = 0; i < Children.Count; i++)
            {
                var cell = (Border)Children[i];
                cell.BorderThickness = new(i % Columns == 0 ? 0 : 1, i < Columns ? 0 : 1, 0, 0);
                cell.Padding = new(0, i < Columns ? 0 : 6, 0, 0);
            }
            return base.MeasureOverride(constraint);
        }
    }
}
