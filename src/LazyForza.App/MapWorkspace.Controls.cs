using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LazyForza.Maps;

namespace LazyForza.App;

internal sealed partial class MapWorkspace
{
    private readonly DispatcherTimer routeDwell = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer routeDismiss = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private Point hoverAnchor;

    private ComboBox BaseMapPicker()
    {
        var picker = new ComboBox { MinWidth = 140, MinHeight = 36, Height = 36, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(picker, T("底图", "Base map"));
        foreach (var resource in MapResourceManager.Catalog.Where(resources.Installed))
            picker.Items.Add(new ComboBoxItem { Content = MapResourceControls.Name(resource), Tag = resource });
        picker.SelectedItem = picker.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, activeResource));
        var ownerTab = tab;
        picker.SelectionChanged += async (_, _) =>
        {
            if (picker.SelectedItem is not ComboBoxItem { Tag: MapResource resource }) return;
            preferences.Select(ownerTab, resource);
            if (ownerTab == tab && resource != activeResource) await OpenMapAsync(resource);
        };
        return picker;
    }

    private void ReleaseMaps()
    {
        historyCancellation?.Cancel(); CancelSummary(); HideRouteInfo();
        map.Attach(null); cache?.Dispose(); cache = null; activeResource = null;
    }

    private Button DeleteResourceButton(MapResource resource) => MapResourceControls.DeleteButton(resources, resource,
        ReleaseMaps, () => ShowResources(), message => ShowResources(message), () => !loading && !transferBusy);

    private void InitializeRouteHover()
    {
        map.MouseMove += (_, e) =>
        {
            if (tab != 2 || resourcesVisible || e.LeftButton == MouseButtonState.Pressed) return;
            var point = e.GetPosition(map);
            if (routeInfo?.IsMouseOver == true) return;
            var hit = HitRoute(point);
            map.HighlightRoute(hit);
            if (routeInfo?.Visibility == Visibility.Visible && hit == routeInfo.Tag as Guid?)
            { routeDismiss.Stop(); routeDwell.Stop(); return; }
            if (!routeDwell.IsEnabled || (point - hoverAnchor).Length > 6)
            { hoverAnchor = point; routeDwell.Stop(); routeDwell.Start(); }
            QueueRouteDismiss();
        };
        map.MouseLeave += (_, _) => { routeDwell.Stop(); if (routeInfo?.Visibility != Visibility.Visible) map.HighlightRoute(null); QueueRouteDismiss(); };
        map.PreviewMouseDown += (_, _) => HideRouteInfo();
        map.ViewChanged += HideRouteInfo;
        routeDwell.Tick += (_, _) =>
        {
            routeDwell.Stop();
            if (map.IsMouseOver && tab == 2 && !resourcesVisible) ShowRouteInfo(HitRoute(Mouse.GetPosition(map)), Mouse.GetPosition(map));
        };
        routeDismiss.Tick += (_, _) =>
        {
            routeDismiss.Stop();
            if (routeInfo?.IsMouseOver != true && routeInfo?.IsKeyboardFocusWithin != true) HideRouteInfo();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideRouteInfo(); };
        Unloaded += (_, _) => HideRouteInfo();
    }
    private Guid? HitRoute(Point point) => routes is null ? null : MapRouteSelection.HitTest(routes, map.VisibleRouteIds,
        map.Viewport.ToNative(new(point.X, point.Y), map.ActualWidth, map.ActualHeight), 8 / map.Viewport.Zoom);
    private void QueueRouteDismiss()
    {
        if (routeInfo?.Visibility == Visibility.Visible && !routeDismiss.IsEnabled) routeDismiss.Start();
    }
    private void HideRouteInfo()
    {
        routeDwell.Stop(); routeDismiss.Stop();
        map.HighlightRoute(null);
        if (routeInfo is not null) { routeInfo.Visibility = Visibility.Collapsed; routeInfo.Tag = null; }
    }
    private Border CreateRouteInfo()
    {
        HideRouteInfo();
        var card = new Border { Background = Brush("CardBrush"), BorderBrush = Brush("BorderBrush"), BorderThickness = new(1), CornerRadius = new(7), Padding = new(16), Width = 306,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        card.MouseEnter += (_, _) => { routeDwell.Stop(); routeDismiss.Stop(); map.HighlightRoute(card.Tag as Guid?); };
        card.MouseLeave += (_, _) => QueueRouteDismiss();
        card.GotKeyboardFocus += (_, _) => { routeDwell.Stop(); routeDismiss.Stop(); };
        card.LostKeyboardFocus += (_, _) => QueueRouteDismiss();
        return card;
    }
    private void ShowRouteInfo(Guid? id, Point? pointer = null)
    {
        if (routeInfo is null || tab != 2) return;
        var route = routes?.Routes.FirstOrDefault(r => r.Id == id);
        if (route is null) { QueueRouteDismiss(); return; }
        routeDismiss.Stop(); routeDwell.Stop();
        map.HighlightRoute(route.Id);
        if (Equals(routeInfo.Tag, id) && routeInfo.Visibility == Visibility.Visible) return;
        var panel = new StackPanel();
        var title = Text(AppLocalization.Literal(route.Name), 15, "TextBrush"); title.FontWeight = FontWeights.SemiBold; title.TextWrapping = TextWrapping.Wrap; title.Padding = new(0, 2, 0, 2); panel.Children.Add(title);
        var records = store.CountLaps(route.Id);
        var last = store.LoadLapSummaries(route.Id, 1).LastOrDefault()?.StartedAt.ToLocalTime();
        var countLabel = Text(T($"已有 {records} 条记录", $"{records} records"), 13); countLabel.Margin = new(0, 8, 0, 0); panel.Children.Add(countLabel);
        if (last is { } at)
        {
            var when = Text(T($"上次记录  {at:yyyy.MM.dd HH:mm}", $"Last recorded  {at:yyyy-MM-dd HH:mm}"), 12); when.Margin = new(0, 5, 0, 0); panel.Children.Add(when);
        }
        var open = Button(T("跳转到圈速分析", "Open lap analysis"), () => { HideRouteInfo(); openAnalysis?.Invoke(route.Id); });
        open.IsEnabled = openAnalysis is not null; open.Margin = new(0, 14, 0, 0); panel.Children.Add(open);
        routeInfo.Child = panel; routeInfo.Tag = id; routeInfo.Visibility = Visibility.Visible;
        routeInfo.Measure(new(306, double.PositiveInfinity));
        var point = pointer ?? Mouse.GetPosition(map);
        if (!map.IsMouseOver && pointer is null) point = new(map.ActualWidth / 2, map.ActualHeight / 2);
        var height = routeInfo.DesiredSize.Height;
        var x = point.X + 16; var y = point.Y + 14;
        if (x + routeInfo.Width + 12 > map.ActualWidth) x = point.X - routeInfo.Width - 16;
        if (y + height + 12 > map.ActualHeight) y = point.Y - height - 14;
        routeInfo.Margin = new(Math.Clamp(x, 12, Math.Max(12, map.ActualWidth - routeInfo.Width - 12)), Math.Clamp(y, 12, Math.Max(12, map.ActualHeight - height - 12)), 0, 0);
    }
}
