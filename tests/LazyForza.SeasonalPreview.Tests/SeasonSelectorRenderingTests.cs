using LazyForza.Seasonal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static LazyForza.SeasonalPreview.Tests.RefreshTransitionTests;

namespace LazyForza.SeasonalPreview.Tests;

[TestClass]
public sealed class SeasonSelectorRenderingTests
{
    [DataTestMethod]
    [DataRow(374)]
    [DataRow(250)]
    public void SelectedOutlineShowsOnAllFourEdges(int width) => InWindow((_, host) =>
    {
        var selector = new SeasonSelector(0, _ => { }, english: false) { Width = 374, Height = 42, UseLayoutRounding = true };
        var view = new Viewbox
        {
            Width = width, Height = width * 42d / 374, Child = selector,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        host.Children.Add(view);
        PumpUntil(() => selector.IsLoaded && selector.Child is Grid { Clip: not null });
        var cells = ((Grid)selector.Child).Children.OfType<Grid>().ToArray();
        selector.Select(-1, animate: false);
        var inactive = Render(view);

        for (var season = 0; season < cells.Length; season++)
        {
            selector.Select(season, animate: false);
            var active = Render(view);
            var cell = cells[season];
            var bounds = cell.TransformToAncestor(view).TransformBounds(new Rect(cell.RenderSize));
            var middleX = (int)(bounds.Left + bounds.Width / 2);
            var middleY = (int)(bounds.Top + bounds.Height / 2);
            var left = (int)Math.Floor(bounds.Left);
            var right = (int)Math.Ceiling(bounds.Right) - 1;
            var top = (int)Math.Floor(bounds.Top);
            var bottom = (int)Math.Ceiling(bounds.Bottom) - 1;

            // Sample across the stroke to tolerate a fractional pixel at the scaled width.
            for (var offset = -2; offset <= 2; offset++)
            {
                AssertStroke(season, "left", active, inactive, left, middleY + offset, 1, 0);
                AssertStroke(season, "right", active, inactive, right, middleY + offset, -1, 0);
                AssertStroke(season, "top", active, inactive, middleX + offset, top, 0, 1);
                AssertStroke(season, "bottom", active, inactive, middleX + offset, bottom, 0, -1);
            }
        }
    });

    private static RenderTargetBitmap Render(FrameworkElement visual)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    private static void AssertStroke(int season, string edge, BitmapSource active, BitmapSource inactive, int x, int y, int dx, int dy)
    {
        var selected = new byte[4];
        var background = new byte[4];
        for (var i = 0; i < 3; i++)
        {
            var pixel = new Int32Rect(x + i * dx, y + i * dy, 1, 1);
            active.CopyPixels(pixel, selected, 4, 0);
            inactive.CopyPixels(pixel, background, 4, 0);
            if (selected[1] - background[1] > 28) return;
        }
        Assert.Fail($"Season {season} has no visible {edge} highlight at ({x}, {y}).");
    }
}
