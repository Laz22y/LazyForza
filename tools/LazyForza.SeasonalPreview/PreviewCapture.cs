using LazyForza.Seasonal;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using System.Windows.Controls.Primitives;

namespace LazyForza.SeasonalPreview;

internal static class PreviewCapture
{
    internal static void WriteLayout(FrameworkElement root, string directory)
    {
        var texts = new List<object>();
        var clipped = new List<object>();
        var lights = new List<object>();
        void Visit(DependencyObject node)
        {
            if (node is TextBlock text && text.IsVisible)
            {
                var position = text.TransformToAncestor(root).Transform(new Point());
                texts.Add(new { text.Text, Font = text.FontFamily.Source, Weight = text.FontWeight.ToString(), Size = text.FontSize,
                    X = position.X, Y = position.Y, Width = text.ActualWidth, Height = text.ActualHeight,
                    DesiredWidth = text.DesiredSize.Width, DesiredHeight = text.DesiredSize.Height,
                    Format = TextOptions.GetTextFormattingMode(text).ToString() });
                if (text.ActualWidth > 2 && text.ActualHeight > 2 && !string.IsNullOrEmpty(text.Text))
                {
                    var measure = new FormattedText(text.Text, CultureInfo.CurrentUICulture, text.FlowDirection,
                        new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.White, VisualTreeHelper.GetDpi(text).PixelsPerDip)
                    { MaxTextWidth = Math.Max(1, text.ActualWidth - text.Padding.Left - text.Padding.Right), Trimming = text.TextTrimming, MaxLineCount = text.TextWrapping == TextWrapping.NoWrap ? 1 : int.MaxValue };
                    var ink = text.TransformToAncestor(root).TransformBounds(measure.BuildGeometry(new Point(text.Padding.Left, text.Padding.Top)).Bounds);
                    var visible = ink;
                    for (DependencyObject? ancestor = text; ancestor is FrameworkElement element; ancestor = VisualTreeHelper.GetParent(ancestor))
                    {
                        var clip = LayoutInformation.GetLayoutClip(element);
                        if (clip != null)
                        {
                            var bounds = element.TransformToAncestor(root).TransformBounds(clip.Bounds); visible.Intersect(bounds);
                        }
                        if (ReferenceEquals(element, root)) break;
                    }
                    if (!ink.IsEmpty && (visible.IsEmpty || ink.Height - visible.Height > .5)) clipped.Add(new { text.Text, InkHeight = ink.Height, VisibleHeight = visible.IsEmpty ? 0 : visible.Height });
                }
            }
            if (node is Border { Tag: "CardHoverLight" } light) lights.Add(new { X = light.TransformToAncestor(root).Transform(new Point()).X, Y = light.TransformToAncestor(root).Transform(new Point()).Y, light.ActualWidth, light.ActualHeight });
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
        }
        Visit(root);
        File.WriteAllText(Path.Combine(directory, "layout.json"), JsonSerializer.Serialize(texts, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(directory, "ink-and-lights.json"), JsonSerializer.Serialize(new { clipped, lights }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
