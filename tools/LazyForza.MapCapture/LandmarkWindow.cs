using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using OpenCvSharp;

namespace LazyForza.MapCapture;

internal sealed class LandmarkWindow : System.Windows.Window
{
    public GuideLocation? Location { get; private set; }
    private readonly List<Point2d> guide = [], detail = [];
    private readonly TextBlock instruction = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) };
    private readonly List<UIElement> guideMarks = [], detailMarks = [];
    private readonly Canvas guideCanvas, detailCanvas;
    private readonly Button accept = new() { Content = "使用这三个路口", IsEnabled = false };

    public LandmarkWindow(Mat overview, Mat current)
    {
        Title = "对应三个路口"; Width = 1200; Height = 780; MinWidth = 960; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)FindResource(typeof(System.Windows.Window));
        var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
        DockPanel.SetDock(instruction, Dock.Top); root.Children.Add(instruction);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
        var undo = new Button { Content = "撤销上一个点" }; actions.Children.Add(undo); actions.Children.Add(accept);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new()); root.Children.Add(grid);
        guideCanvas = ImageCanvas(overview); detailCanvas = ImageCanvas(current);
        var left = new ZoomablePreview(guideCanvas) { Margin = new Thickness(0, 0, 8, 0) };
        var right = new ZoomablePreview(detailCanvas) { Margin = new Thickness(8, 0, 0, 0) }; Grid.SetColumn(right, 1);
        grid.Children.Add(left); grid.Children.Add(right);
        guideCanvas.MouseLeftButtonDown += (_, e) =>
        {
            if (guide.Count != detail.Count || guide.Count == 3) return;
            var p = e.GetPosition(guideCanvas); guide.Add(new(p.X, p.Y));
            guideMarks.Add(Mark(guideCanvas, p, guide.Count, left.Scale)); Refresh();
        };
        detailCanvas.MouseLeftButtonDown += (_, e) =>
        {
            if (guide.Count != detail.Count + 1) return;
            var p = e.GetPosition(detailCanvas); detail.Add(new(p.X, p.Y));
            detailMarks.Add(Mark(detailCanvas, p, detail.Count, right.Scale)); Refresh();
        };
        undo.Click += (_, _) =>
        {
            var points = guide.Count > detail.Count ? guide : detail; var marks = guide.Count > detail.Count ? guideMarks : detailMarks;
            var canvas = guide.Count > detail.Count ? guideCanvas : detailCanvas;
            if (points.Count == 0) return;
            points.RemoveAt(points.Count - 1); canvas.Children.Remove(marks[^1]); marks.RemoveAt(marks.Count - 1); Refresh();
        };
        accept.Click += (_, _) =>
        {
            try { Location = OverviewMatcher.FromLandmarks(guide, detail); DialogResult = true; }
            catch (InvalidDataException error) { instruction.Text = error.Message + " 可撤销后重新点选。"; }
        };
        Refresh();
    }

    private void Refresh()
    {
        accept.IsEnabled = guide.Count == 3 && detail.Count == 3;
        instruction.Text = accept.IsEnabled ? "三组路口已选好。标号相同的位置应为同一个路口；可撤销修改。"
            : guide.Count == detail.Count
                ? $"第 {guide.Count + 1} 处：在左侧总览点一个明显路口。滚轮放大，右键拖动；选择分散一些的位置。"
                : $"第 {guide.Count} 处：在右侧高清画面点击同一个路口。点在路口中间即可。";
    }

    private static UIElement Mark(Canvas canvas, System.Windows.Point p, int number, double zoom)
    {
        var label = new TextBlock { Text = number.ToString(), Foreground = Brushes.Black, Background = Brushes.Cyan,
            FontSize = 16 / zoom, FontWeight = FontWeights.Bold, Padding = new Thickness(3 / zoom), IsHitTestVisible = false };
        Canvas.SetLeft(label, p.X); Canvas.SetTop(label, p.Y); canvas.Children.Add(label); return label;
    }

    private static Canvas ImageCanvas(Mat source)
    {
        var canvas = new Canvas { Width = source.Width, Height = source.Height, Background = Brushes.Black };
        var bytes = new byte[source.Width * source.Height * 4]; Marshal.Copy(source.Data, bytes, 0, bytes.Length);
        var bitmap = BitmapSource.Create(source.Width, source.Height, 96, 96, PixelFormats.Bgra32, null, bytes, source.Width * 4); bitmap.Freeze();
        canvas.Children.Add(new Image { Source = bitmap, Width = source.Width, Height = source.Height }); return canvas;
    }
}
