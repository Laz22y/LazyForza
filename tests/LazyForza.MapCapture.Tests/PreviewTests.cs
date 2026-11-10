using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using LazyForza.MapCapture;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class PreviewTests
{
    [TestMethod]
    public void WheelZoomKeepsImagePointUnderCursorAndPanUsesDisplayDistance()
    {
        var view = new PreviewTransform(); view.SetImage(3840, 2160); view.Resize(960, 540);
        Assert.AreEqual(.25, view.Scale, 1e-9);
        view.ZoomAt(2, 300, 200);
        var point = view.ToImage(300, 200);
        Assert.AreEqual(1200, point.X, 1e-9); Assert.AreEqual(800, point.Y, 1e-9);
        view.PanBy(60, -40); point = view.ToImage(300, 200);
        Assert.AreEqual(1170, point.X, 1e-9); Assert.AreEqual(820, point.Y, 1e-9);
    }

    [TestMethod]
    public void FitResizeAndPanLimitsKeepImageReachable()
    {
        var view = new PreviewTransform(); view.SetImage(3840, 2160); view.Resize(960, 600);
        Assert.AreEqual(30, view.OffsetY, 1e-9);
        view.ZoomAt(20, 480, 300); Assert.AreEqual(8, view.Scale);
        view.PanBy(double.MaxValue, double.MaxValue); Assert.AreEqual(0, view.OffsetX); Assert.AreEqual(0, view.OffsetY);
        view.PanBy(-double.MaxValue, -double.MaxValue);
        var corner = view.ToImage(960, 600);
        Assert.AreEqual(3840, corner.X, 1e-9); Assert.AreEqual(2160, corner.Y, 1e-9);
        view.Fit(); view.Resize(1920, 1200);
        Assert.AreEqual(.5, view.Scale, 1e-9); Assert.AreEqual(60, view.OffsetY, 1e-9);
    }

    [TestMethod]
    public void ResizeAtHighZoomPreservesImageCentre()
    {
        var view = new PreviewTransform(); view.SetImage(3840, 2160); view.Resize(960, 540);
        view.ZoomAt(4, 480, 270); view.PanBy(120, -80);
        var centre = view.ToImage(480, 270); view.Resize(1200, 800);
        var after = view.ToImage(600, 400);
        Assert.AreEqual(centre.X, after.X, 1e-9); Assert.AreEqual(centre.Y, after.Y, 1e-9);
    }

    [TestMethod]
    public void WpfSelectionCoordinatesRemainNativePixelsAfterZoomAndResize() => OnSta(() =>
    {
        var canvas = new Canvas { Width = 3840, Height = 2160 };
        var target = new Rectangle { Width = 80, Height = 60, Fill = Brushes.White, Stroke = Brushes.Cyan, StrokeThickness = .5 };
        Canvas.SetLeft(target, 1880); Canvas.SetTop(target, 1050); canvas.Children.Add(target);
        var preview = new ZoomablePreview(canvas) { BorderBrush = Brushes.Gray };
        preview.Measure(new Size(960, 540)); preview.Arrange(new Rect(0, 0, 960, 540)); preview.UpdateLayout();
        preview.SetZoom(4); preview.UpdateLayout();
        var imagePoint = new Point(1920, 1080);
        var onScreen = canvas.TranslatePoint(imagePoint, preview);
        var adjacent = canvas.TranslatePoint(new Point(1921, 1080), preview);
        Assert.AreEqual(4, adjacent.X - onScreen.X, 1e-9);
        Assert.AreEqual(480, onScreen.X, 1e-9); Assert.AreEqual(270, onScreen.Y, 1e-9);
        var selected = preview.TranslatePoint(new Point(onScreen.X + 40, onScreen.Y + 24), canvas);
        Assert.AreEqual(1930, selected.X, 1e-9); Assert.AreEqual(1086, selected.Y, 1e-9);
        var bitmap = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32); bitmap.Render(preview);
        var pixels = new byte[960 * 540 * 4]; bitmap.CopyPixels(pixels, 960 * 4, 0);
        Assert.AreEqual((byte)255, pixels[(270 * 960 + 600) * 4], "The zoomed selection target must be visible at its transformed position.");
        Assert.AreEqual((byte)0, pixels[(270 * 960 + 660) * 4], "The target must not extend outside its native pixel bounds.");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppContext.BaseDirectory, "preview-zoom-qa.png"))) encoder.Save(file);
        preview.Measure(new Size(1200, 800)); preview.Arrange(new Rect(0, 0, 1200, 800)); preview.UpdateLayout();
        onScreen = canvas.TranslatePoint(imagePoint, preview);
        Assert.AreEqual(600, onScreen.X, 1e-9); Assert.AreEqual(400, onScreen.Y, 1e-9);
    });

    private static void OnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception exception) { error = exception; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    [TestMethod]
    [DoNotParallelize]
    public void MainAndLandmarkLayoutsRenderWithoutOpeningWindows() => OnSta(() =>
    {
        var app = new App(); app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow();
        try
        {
            foreach (var size in new[] { new Size(1180, 880), new Size(960, 720) })
            {
                var content = (FrameworkElement)window.Content;
                content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
                var preview = Descendants(content).OfType<ZoomablePreview>().Single();
                Assert.IsTrue(preview.ActualWidth >= 530, $"Preview width: {preview.ActualWidth}");
                Assert.IsTrue(preview.ActualHeight >= 350, $"Preview height: {preview.ActualHeight}");
                Assert.IsFalse(window.IsVisible);
                SaveRender(content, size, $"capture-layout-{size.Width}.png");
            }
            using var terrain = CaptureTests.Terrain(1280, 720);
            var landmarks = new LandmarkWindow(terrain, terrain);
            try
            {
                var content = (FrameworkElement)landmarks.Content; var size = new Size(960, 600);
                content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
                var previews = Descendants(content).OfType<ZoomablePreview>().ToArray();
                Assert.AreEqual(2, previews.Length);
                Assert.IsTrue(previews.All(p => p.ActualWidth > 400 && p.ActualHeight > 420));
                Assert.IsFalse(landmarks.IsVisible); SaveRender(content, size, "landmark-layout.png");
            }
            finally { landmarks.Close(); }
        }
        finally { window.Close(); app.Shutdown(); }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void SaveRender(FrameworkElement content, Size size, string name)
    {
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name)); encoder.Save(file);
    }
}
