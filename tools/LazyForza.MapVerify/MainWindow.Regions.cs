using System.Windows;
using System.Windows.Controls;

namespace LazyForza.MapVerify;

public partial class MainWindow
{
    private MapRegionLayer? regions;
    private bool choosingRegion;
    private sealed record RegionChoice(string? Id, string Name);

    private void Regions_Changed(object sender, RoutedEventArgs e)
    {
        if (MapSurface is null) return;
        UpdateRegions();
        if (!initializing) SaveSettings();
    }
    private void UpdateRegions()
    {
        var supported = metadata?.Id == "fh6-japan";
        RegionsCheck.IsEnabled = supported;
        RegionsCheck.ToolTip = supported ? "分区线与名称可叠加在所有底图上。" : "当前区域数据对应日本地图。";
        RegionControls.Visibility = supported && RegionsCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (supported && metadata is not null)
        {
            if (regions?.Matches(metadata) != true) regions = MapRegionLayer.Project(metadata, MapRegionCatalog.LoadJapan());
            if (RegionBox.Items.Count == 0)
            {
                choosingRegion = true;
                var choices = new[] { new RegionChoice(null, "全部区域") }
                    .Concat(regions.Regions.Select(r => new RegionChoice(r.Id, $"{r.Name} · {r.EnglishName}"))).ToArray();
                RegionBox.ItemsSource = choices;
                RegionBox.SelectedItem = choices.FirstOrDefault(c => c.Id == settings.RegionId) ?? choices[0];
                choosingRegion = false;
                RegionSource.ToolTip = regions.Source + "。素材来源：Gamereactor、Windows Central 的游戏区域视图；详情见使用说明。";
            }
        }
        ApplyRegions();
    }
    private void ApplyRegions()
    {
        var show = RegionsCheck.IsChecked == true && metadata is not null && regions?.Matches(metadata) == true;
        var layer = show ? regions : null;
        MapSurface.SetRegionLayer(layer); overlay?.Map.SetRegionLayer(layer);
        if (layer is null) return;
        var id = (RegionBox.SelectedItem as RegionChoice)?.Id;
        MapSurface.SelectRegion(id); overlay?.Map.SelectRegion(id);
    }
    private void Region_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (choosingRegion || MapSurface is null) return;
        ApplyRegions(); if (!initializing) SaveSettings();
    }
    private void MapRegion_Selected(string? id)
    {
        RegionBox.SelectedItem = RegionBox.Items.Cast<RegionChoice>().FirstOrDefault(c => c.Id == id);
    }
    private void FitRegions_Click(object sender, RoutedEventArgs e)
    { MapSurface.FitRegions(); overlay?.Map.FitRegions(); }
}
