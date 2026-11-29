using System.Windows;
using LazyForza.Domain;
using LazyForza.Overlay;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private OverlayLayout PositionNewFormulaLap(OverlayLayout layout)
    {
        var monitor = ForzaHorizonWindow.CreatePreviewTarget(this);
        var area = new Rect(monitor.PixelLeft / monitor.DpiScale, monitor.PixelTop / monitor.DpiScale,
            monitor.PixelWidth / monitor.DpiScale, monitor.PixelHeight / monitor.DpiScale);
        var baseSize = OverlayLayoutGeometry.BaseSize(layout, OverlayHudKind.FormulaLap);
        var scale = Math.Min(layout.FormulaLapHudScale ?? layout.Scale,
            Math.Min((area.Width - 48) / baseSize.Width, (area.Height - 80) / baseSize.Height));
        layout = OverlayLayoutGeometry.ScaleAroundCenter(layout, OverlayHudKind.FormulaLap, scale);
        var size = OverlayLayoutGeometry.Bounds(layout, OverlayHudKind.FormulaLap);
        var occupied = new[] { OverlayHudKind.Dashboard, OverlayHudKind.Lap }
            .Where(kind => OverlayLayoutGeometry.IsEnabled(layout, kind))
            .Select(kind => OverlayLayoutGeometry.Bounds(layout, kind)).ToArray();
        var candidates = new[]
        {
            new Point(area.Right - size.Width - 24, area.Top + 48),
            new Point(area.Left + 24, area.Top + 48),
            new Point(area.Right - size.Width - 24, area.Bottom - size.Height - 24),
            new Point(area.Left + 24, area.Bottom - size.Height - 24)
        };
        var location = candidates.FirstOrDefault(point =>
            occupied.All(item => !new Rect(item.Left, item.Top, item.Width, item.Height)
                .IntersectsWith(new Rect(point.X, point.Y, size.Width, size.Height))), candidates[0]);
        return OverlayLayoutGeometry.Move(layout, OverlayHudKind.FormulaLap, location.X, location.Y);
    }
}
