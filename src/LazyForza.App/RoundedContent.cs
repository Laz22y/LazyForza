using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LazyForza.App;

/// <summary>Clips a border's content to its inside corners, leaving its stroke untouched.</summary>
public static class RoundedContent
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(RoundedContent), new PropertyMetadata(false, Changed));
    public static bool GetEnabled(DependencyObject value) => (bool)value.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject value, bool enabled) => value.SetValue(EnabledProperty, enabled);
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(RoundedContent));
    private static void Changed(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not Border border) return;
        if (border.GetValue(StateProperty) is State previous)
        {
            previous.Unloaded(border, new()); border.Loaded -= previous.Loaded; border.Unloaded -= previous.Unloaded;
            border.ClearValue(StateProperty);
        }
        if (!(bool)args.NewValue) return;
        var state = new State(border);
        border.SetValue(StateProperty, state);
        border.Loaded += state.Loaded;
        border.Unloaded += state.Unloaded;
        if (border.IsLoaded) state.Loaded(border, new());
    }

    private sealed class State(Border border)
    {
        private static readonly DependencyPropertyDescriptor[] Properties = [
            DependencyPropertyDescriptor.FromProperty(Border.CornerRadiusProperty, typeof(Border)),
            DependencyPropertyDescriptor.FromProperty(Border.BorderThicknessProperty, typeof(Border)),
            DependencyPropertyDescriptor.FromProperty(Border.PaddingProperty, typeof(Border))];
        private UIElement? child;
        private Geometry? original;
        private Geometry? applied;
        private bool listening;
        private Vector offset;
        internal void Loaded(object sender, RoutedEventArgs args)
        {
            if (listening) return;
            listening = true;
            border.SizeChanged += Resized;
            border.LayoutUpdated += Arranged;
            foreach (var property in Properties) property.AddValueChanged(border, Update);
            Update(null, EventArgs.Empty);
        }
        internal void Unloaded(object sender, RoutedEventArgs args)
        {
            if (!listening) return;
            listening = false;
            border.SizeChanged -= Resized;
            border.LayoutUpdated -= Arranged;
            foreach (var property in Properties) property.RemoveValueChanged(border, Update);
            Restore();
        }
        private void Restore()
        {
            if (child is null) return;
            if (child is FrameworkElement element) element.SizeChanged -= Resized;
            if (ReferenceEquals(child.Clip, applied)) child.SetCurrentValue(UIElement.ClipProperty, original);
            child = null;
            applied = null;
        }
        private void Resized(object sender, SizeChangedEventArgs args) => Update(sender, args);
        private void Arranged(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(child, border.Child) || child is not null && VisualTreeHelper.GetOffset(child) != offset)
                Update(sender, args);
        }
        private void Update(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(child, border.Child))
            {
                Restore(); child = border.Child;
                if (child is null) return;
                original = child.Clip;
                if (child is FrameworkElement element) element.SizeChanged += Resized;
            }
            if (child is null || border.ActualWidth <= 0 || border.ActualHeight <= 0) return;
            if (!ReferenceEquals(child.Clip, applied)) original = child.Clip;
            var radius = border.CornerRadius;
            if (radius == new CornerRadius(0)) { child.SetCurrentValue(UIElement.ClipProperty, original); return; }
            var t = border.BorderThickness;
            offset = VisualTreeHelper.GetOffset(child);
            var rect = new Rect(t.Left - offset.X, t.Top - offset.Y,
                Math.Max(0, border.ActualWidth - t.Left - t.Right), Math.Max(0, border.ActualHeight - t.Top - t.Bottom));
            var clip = GeometryFor(rect, radius, t);
            Geometry result = original is null ? clip : new CombinedGeometry(GeometryCombineMode.Intersect, original, clip);
            if (result.CanFreeze) result.Freeze(); applied = result; child.SetCurrentValue(UIElement.ClipProperty, result);
        }
    }

    internal static Geometry GeometryFor(Rect r, CornerRadius c, Thickness t)
    {
        var tl = new Size(Math.Max(0, c.TopLeft - t.Left), Math.Max(0, c.TopLeft - t.Top));
        var tr = new Size(Math.Max(0, c.TopRight - t.Right), Math.Max(0, c.TopRight - t.Top));
        var br = new Size(Math.Max(0, c.BottomRight - t.Right), Math.Max(0, c.BottomRight - t.Bottom));
        var bl = new Size(Math.Max(0, c.BottomLeft - t.Left), Math.Max(0, c.BottomLeft - t.Bottom));
        var scale = Math.Min(1, Math.Min(Math.Min(r.Width / Math.Max(1, tl.Width + tr.Width), r.Width / Math.Max(1, bl.Width + br.Width)),
            Math.Min(r.Height / Math.Max(1, tl.Height + bl.Height), r.Height / Math.Max(1, tr.Height + br.Height))));
        tl = Scale(tl); tr = Scale(tr); br = Scale(br); bl = Scale(bl);
        Size Scale(Size value) => new(value.Width * scale, value.Height * scale);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new(r.Left + tl.Width, r.Top), true, true);
            path.LineTo(new(r.Right - tr.Width, r.Top), true, false); Arc(new(r.Right, r.Top + tr.Height), tr);
            path.LineTo(new(r.Right, r.Bottom - br.Height), true, false); Arc(new(r.Right - br.Width, r.Bottom), br);
            path.LineTo(new(r.Left + bl.Width, r.Bottom), true, false); Arc(new(r.Left, r.Bottom - bl.Height), bl);
            path.LineTo(new(r.Left, r.Top + tl.Height), true, false); Arc(new(r.Left + tl.Width, r.Top), tl);
            void Arc(Point to, Size radius) { if (radius.Width == 0 || radius.Height == 0) path.LineTo(to, true, false); else path.ArcTo(to, radius, 0, false, SweepDirection.Clockwise, true, false); }
        }
        geometry.Freeze(); return geometry;
    }
}
