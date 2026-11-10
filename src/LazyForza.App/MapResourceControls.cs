using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LazyForza.App;

internal static class MapResourceControls
{
    internal static string Name(MapResource resource) => resource == MapResourceManager.Full ? MapText.T("完整地图", "Full map") : MapText.T("道路图", "Roads");
    internal static Button DeleteButton(MapResourceManager manager, MapResource resource, Action release, Action refresh, Action<string> error, Func<bool>? available = null)
    {
        var button = new Button { Content = MapText.T("删除", "Delete"), Style = (Style)Application.Current.FindResource("MapButton"), MinHeight = 32, Margin = new(16, 0, 0, 0), Padding = new(12, 4, 12, 4) };
        AutomationProperties.SetName(button, MapText.T("删除", "Delete ") + Name(resource));
        button.Click += (_, _) =>
        {
            if (available?.Invoke() == false) return;
            var prompt = MapText.T($"删除{Name(resource)}（{resource.Bytes / 1048576d:0.00} MiB）？足迹与圈速记录会保留。", $"Delete {Name(resource)} ({resource.Bytes / 1048576d:0.00} MiB)? Footprints and lap records will be kept.");
            if (AppDialog.Show(prompt, MapText.T("删除地图资源", "Delete map resource"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { release(); manager.Delete(resource); refresh(); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { error(exception.Message); }
        };
        return button;
    }
}
