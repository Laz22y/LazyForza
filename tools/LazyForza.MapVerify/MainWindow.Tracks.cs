using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.MapVerify;

public partial class MainWindow
{
    private Task<PlaygroundTrackCatalogDocument>? catalogTask;
    private MapRouteLayer? officialRoutes;
    private bool choosingTrack;
    private sealed record TrackChoice(Guid? Id, string Name);

    private async void OfficialTracks_Changed(object sender, RoutedEventArgs e)
    {
        if (MapSurface is null) return;
        await UpdateOfficialTracksAsync();
        if (!initializing) SaveSettings();
    }
    private async Task UpdateOfficialTracksAsync()
    {
        var supported = metadata?.Id == "fh6-japan";
        OfficialTracksCheck.IsEnabled = supported;
        OfficialTracksCheck.ToolTip = supported ? "LazyForza 内置 PG 官方赛事目录，路线来自玩家实机 UDP 录入。" : "PG 赛事目录对应日本地图。";
        var show = supported && OfficialTracksCheck.IsChecked == true;
        TrackControls.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { MapSurface.SetRouteLayer(null); overlay?.Map.SetRouteLayer(null); return; }
        try
        {
            catalogTask ??= Task.Run(PlaygroundOfficialTrackCatalog.LoadEmbedded);
            var catalog = await catalogTask;
            if (closing || closed || OfficialTracksCheck.IsChecked != true || metadata?.Id != "fh6-japan") return;
            if (officialRoutes?.Matches(metadata) != true)
            {
                officialRoutes = MapRouteLayer.Project(metadata, catalog.Tracks
                    .Where(e => e.Track.CatalogKind == TrackCatalogKind.PlaygroundOfficial).Select(e => e.Track));
            }
            if (TrackBox.Items.Count == 0)
            {
                choosingTrack = true;
                var choices = new[] { new TrackChoice(null, $"全部赛道（{officialRoutes.Routes.Count} 条）") }
                    .Concat(officialRoutes.Routes.OrderBy(r => r.Category, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal)
                        .Select(r => new TrackChoice(r.Id, $"{r.Category} · {r.Name}"))).ToArray();
                TrackBox.ItemsSource = choices;
                TrackBox.SelectedItem = choices.FirstOrDefault(c => c.Id == settings.OfficialTrackId) ?? choices[0];
                choosingTrack = false;
            }
            ApplyOfficialTracks();
        }
        catch (Exception error)
        {
            choosingTrack = false; catalogTask = null;
            StatusText.Text = $"赛道目录读取失败：{error.Message}";
        }
    }
    private void ApplyOfficialTracks()
    {
        var show = OfficialTracksCheck.IsChecked == true && metadata is not null && officialRoutes?.Matches(metadata) == true;
        var layer = show ? officialRoutes : null; var selected = (TrackBox.SelectedItem as TrackChoice)?.Id;
        MapSurface.SetRouteLayer(layer); overlay?.Map.SetRouteLayer(layer);
        if (layer is null) return;
        MapSurface.SelectRoute(selected); overlay?.Map.SelectRoute(selected);
        TrackSummary.Inlines.Clear();
        if (selected is { } id)
        {
            var route = layer.Routes.Single(r => r.Id == id);
            var layout = route.Layout == TrackLayoutKind.Circuit ? "环道" : "定点赛";
            TrackSummary.Inlines.Add(new Run($"{route.Category} · {layout} · {route.LengthMeters / 1000:F2} km")
                { Foreground = new SolidColorBrush(MapView.RouteCategoryColor(route.Category)) });
        }
        else
        {
            foreach (var group in layer.Routes.GroupBy(r => r.Category).OrderBy(g => g.Key, StringComparer.Ordinal))
                TrackSummary.Inlines.Add(new Run($"{group.Key} {group.Count()}   ")
                    { Foreground = new SolidColorBrush(MapView.RouteCategoryColor(group.Key)) });
        }
    }
    private void Track_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (choosingTrack || MapSurface is null) return;
        ApplyOfficialTracks(); if (!initializing) SaveSettings();
    }
    private void FitTracks_Click(object sender, RoutedEventArgs e)
    { MapSurface.FitRoutes(); overlay?.Map.FitRoutes(); }
}
