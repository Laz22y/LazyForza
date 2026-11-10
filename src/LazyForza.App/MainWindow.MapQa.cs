using System.IO;
using System.Windows;
using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    // Only called by the explicit map QA command with an isolated data directory and Simulator source.
    internal async Task CaptureMapQaAsync(string directory, IReadOnlyList<string> packages)
    {
        if (sourceKind != TelemetrySourceKind.Simulator) throw new InvalidOperationException("Map QA requires Simulator.");
        Directory.CreateDirectory(directory); Width = 1440; Height = 900; WindowState = WindowState.Normal;
        navigation.SelectedIndex = MapPageId; await Task.Delay(500);
        CaptureVisual(this, Path.Combine(directory, "map-resources-1440x900.png"));
        var manager = new MapResourceManager(directories.MapsPath);
        foreach (var path in packages) await manager.ImportAsync(path, CancellationToken.None);
        var route = store.ListTracks().First(t => t.CatalogKind == TrackCatalogKind.PlaygroundOfficial);
        var track = store.LoadTrack(route.Id)!.Value.Track;
        var start = DateTimeOffset.Now.Date.AddHours(10); var id = Guid.NewGuid();
        var sample = track.Points.Take(1000).Select((p, i) => new FootprintPoint((uint)i * 200, new((float)p.X, (float)p.Y, (float)p.Z), 40)).ToArray();
        var summary = new FootprintSummary(id, "fh6-japan", start, start.AddMilliseconds(sample[^1].ElapsedMilliseconds),
            (int)TimeZoneInfo.Local.GetUtcOffset(start).TotalMinutes, 123, 4, 800, 2, sample.Length, route.Length, sample[^1].ElapsedMilliseconds / 1000d,
            sample[^1].ElapsedMilliseconds / 1000d, 40, $"{start:yyyy-MM-dd}/{id:N}.lfzfoot");
        FootprintFile.Write(directories.FootprintsPath, new(summary, sample)); store.SaveFootprintSummary(summary);
        foreach (var language in new[] { "zh-Hans", "en" })
        {
            AppLocalization.UseLanguage(language); PopulateNavigation(); navigation.SelectedIndex = MapPageId; RenderSelectedPage();
            for (var i = 0; i < 100 && mapWorkspace?.Ready != true; i++) await Task.Delay(100);
            if (mapWorkspace?.Ready != true) throw new InvalidOperationException("Map page did not load.");
            foreach (var size in new[] { (1440d, 900d), (1100d, 760d) })
            {
                Width = size.Item1; Height = size.Item2;
                foreach (var page in new[] { 0, 1, 2 })
                {
                    mapWorkspace.SelectQaTab(page); await Task.Delay(700);
                    CaptureVisual(this, Path.Combine(directory, $"{language}-map-{page}-{size.Item1:0}x{size.Item2:0}.png"));
                }
            }
        }
        AppLocalization.UseLanguage("zh-Hans"); PopulateNavigation(); Width = 1440; Height = 900;
        navigation.SelectedIndex = 6; await Task.Delay(500); CaptureVisual(this, Path.Combine(directory, "tracks-map-shortcuts.png"));
    }
}
