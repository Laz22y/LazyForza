using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.App;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class RoundedContentTests
{
    [TestMethod]
    public void RoundedBorderClipsOpaqueContentAndRetainsItsStrokeAfterResizeAndReplacement() => WpfTestHost.Run(() =>
    {
        var border = new Border { Width = 100, Height = 80, CornerRadius = new(16), BorderBrush = Brushes.Blue, BorderThickness = new(2), Child = new Grid { Background = Brushes.Lime } };
        Layout(); border.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)); Layout();
        Assert.IsTrue(RoundedContent.GetEnabled(border), "The shared theme must cover every Border, including template content.");
        Assert.AreEqual(0, Pixel(1, 1)[3]); Assert.IsTrue(Pixel(50, 0)[0] > 200); Assert.IsTrue(Pixel(50, 10)[1] > 200);
        border.Width = 160; border.CornerRadius = new(24, 8, 16, 0); border.Child = new Grid { Background = Brushes.Red }; Layout();
        Assert.AreEqual(0, Pixel(1, 1)[3]); Assert.IsTrue(Pixel(80, 12)[2] > 200); Assert.IsNotNull(border.Child.Clip);
        border.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); Assert.IsNull(border.Child.Clip);
        void Layout() { border.Measure(new(border.Width, border.Height)); border.Arrange(new(0, 0, border.Width, border.Height)); border.UpdateLayout(); }
        byte[] Pixel(int x, int y)
        {
            var image = new RenderTargetBitmap((int)border.Width, (int)border.Height, 96, 96, PixelFormats.Pbgra32); image.Render(border);
            var value = new byte[4]; image.CopyPixels(new Int32Rect(x, y, 1, 1), value, 4, 0); return value;
        }
    });
    [TestMethod]
    public void InnerCornerGeometrySupportsUnequalRadiiPaddingAndThinControls()
    {
        var geometry = RoundedContent.GeometryFor(new(5, 8, 100, 50), new(20, 8, 0, 12), new(2));
        Assert.IsFalse(geometry.FillContains(new Point(5, 8))); Assert.IsTrue(geometry.FillContains(new Point(55, 9))); Assert.IsTrue(geometry.FillContains(new Point(104, 57)));
        var thin = RoundedContent.GeometryFor(new(0, 0, 10, 3), new(9), new(0));
        Assert.IsTrue(thin.FillContains(new Point(5, 1.5)));
    }
}
