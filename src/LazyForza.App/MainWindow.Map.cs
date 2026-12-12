using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private bool showMapSummary;

    private UIElement MapPage()
    {
        mapWorkspace = new(store, directories, footprints, telemetry, id =>
        {
            var track = store.DrivingTracks().FirstOrDefault(t => t.Id == id);
            var module = moduleManager.Modules.OfType<LazyForza.Modules.LapAnalysis.LapAnalysisModule>().FirstOrDefault();
            if (track is not null && module is not null) OpenTrackAnalysis(track, module);
        }, showSummary: showMapSummary);
        showMapSummary = false;
        if (mapTrackToOpen is { } id) { mapWorkspace.OpenTrack(id); mapTrackToOpen = null; }
        return mapWorkspace;
    }
    private void OpenMapTrack(Guid id)
    {
        mapTrackToOpen = id;
        if (navigation.SelectedIndex == MapPageId) RenderSelectedPage();
        else navigation.SelectedIndex = MapPageId;
    }
    private Button MapTrackShortcut(Guid id)
    {
        var tooltip = MapText.T("在地图中查看", "View on map");
        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(MapIconData), Width = 17, Height = 17,
            Stretch = Stretch.Uniform, Stroke = Brush("MutedBrush"), StrokeThickness = 1.5 };
        var button = new Button { Content = icon, Width = 28, Height = 28, MinWidth = 0, MinHeight = 0,
            Style = (Style)FindResource("MapButton"), Padding = new(5), Background = Brushes.Transparent, BorderThickness = new(0), ToolTip = tooltip,
            Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = id != Guid.Empty };
        AutomationProperties.SetName(button, tooltip);
        button.Click += (_, e) => { e.Handled = true; OpenMapTrack(id); };
        return button;
    }
    private Border BuildMapResourceMaintenanceCard()
    {
        var manager = new MapResourceManager(directories.MapsPath);
        var panel = new StackPanel();
        void Refresh()
        {
            panel.Children.Clear(); panel.Children.Add(Label(MapText.T("地图资源", "Map resources"), 17, FontWeights.SemiBold));
            var installed = MapResourceManager.Catalog.Where(manager.Installed).ToArray();
            if (installed.Length == 0) { panel.Children.Add(Label(MapText.T("未下载地图资源", "No map resources downloaded"), 12, FontWeights.Normal, "MutedBrush")); return; }
            foreach (var resource in installed)
            {
                var row = new DockPanel { Margin = new(0, 12, 0, 0) };
                var delete = MapResourceControls.DeleteButton(manager, resource, () => { mapWorkspace?.Dispose(); mapWorkspace = null; }, Refresh,
                    message => AppDialog.Show(message, MapText.T("无法删除资源", "Could not delete resource"), MessageBoxButton.OK, MessageBoxImage.Error));
                DockPanel.SetDock(delete, Dock.Right); row.Children.Add(delete);
                row.Children.Add(Label($"{MapResourceControls.Name(resource)} · {resource.Bytes / 1048576d:0.00} MiB", 14)); panel.Children.Add(row);
            }
        }
        Refresh(); return Card(panel);
    }
}
