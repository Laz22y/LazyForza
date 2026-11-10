using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LazyForza.MapCapture;

internal sealed class ZoomablePreview : Border
{
    private readonly Canvas surface = new() { Background = Brushes.Black, ClipToBounds = true };
    private readonly Canvas content;
    private readonly PreviewTransform transform = new();
    private Point? panStart;
    private MouseButton? panButton;
    public bool AllowInteraction { get; set; } = true;
    public bool IsPanning => panStart is not null;
    public double Scale => transform.Scale;
    public event Action<double>? ZoomChanged;

    public ZoomablePreview(Canvas content)
    {
        this.content = content;
        BorderThickness = new Thickness(1); SetResourceReference(BorderBrushProperty, "BorderBrush");
        ClipToBounds = true; Child = surface; surface.Children.Add(content);
        surface.SizeChanged += (_, _) => { transform.Resize(surface.ActualWidth, surface.ActualHeight); Apply(); };
        surface.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (!AllowInteraction || IsPanning || Mouse.Captured is not null) return;
            var point = e.GetPosition(surface);
            transform.ZoomAt(Scale * Math.Pow(1.25, e.Delta / 120d), point.X, point.Y); Apply();
        };
        surface.PreviewMouseDown += (_, e) =>
        {
            if (!AllowInteraction || Mouse.Captured is not null || e.ChangedButton is not (MouseButton.Right or MouseButton.Middle)) return;
            panStart = e.GetPosition(surface); panButton = e.ChangedButton;
            surface.CaptureMouse(); surface.Cursor = Cursors.Hand; e.Handled = true;
        };
        surface.PreviewMouseMove += (_, e) =>
        {
            if (panStart is not { } previous) return;
            var point = e.GetPosition(surface); transform.PanBy(point.X - previous.X, point.Y - previous.Y);
            panStart = point; Apply(); e.Handled = true;
        };
        surface.PreviewMouseUp += (_, e) =>
        {
            if (!IsPanning || e.ChangedButton != panButton) return;
            EndPan(); e.Handled = true;
        };
        surface.LostMouseCapture += (_, _) => { panStart = null; panButton = null; surface.Cursor = null; };
        transform.SetImage(content.Width, content.Height);
    }

    public void ResetImage()
    { EndPan(); transform.SetImage(content.Width, content.Height); Apply(); }
    public void FitImage() { transform.Fit(); Apply(); }
    public void SetZoom(double scale)
    { transform.ZoomAt(scale, surface.ActualWidth / 2, surface.ActualHeight / 2); Apply(); }
    public void EndPan()
    {
        panStart = null; panButton = null;
        if (surface.IsMouseCaptured) surface.ReleaseMouseCapture(); surface.Cursor = null;
    }
    private void Apply()
    {
        content.RenderTransform = new MatrixTransform(Scale, 0, 0, Scale, transform.OffsetX, transform.OffsetY);
        ZoomChanged?.Invoke(Scale);
    }
}
