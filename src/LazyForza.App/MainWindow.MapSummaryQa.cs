using System.IO;
using System.Windows;
using System.Windows.Media;
using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Storage;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    // Explicit QA only: fixtures live in the caller's isolated --data-dir, never in normal startup.
    internal async Task CaptureMapSummaryQaAsync(string directory)
    {
        if (sourceKind != TelemetrySourceKind.Simulator) throw new InvalidOperationException("Summary QA requires Simulator.");
        Directory.CreateDirectory(directory);
        var durations = new Dictionary<string, double>();
        if (store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).Count == 0)
        {
            VehicleNameCatalog.Activate(new(VehicleNameCatalog.Info, new Dictionary<int, string>
            {
                [3558] = "Toyota GR Supra", [231] = "Nissan Skyline GT-R", [423] = "Mazda RX-7",
                [6001] = "Honda NSX", [6002] = "Nissan Silvia", [6003] = "Mitsubishi Lancer"
            }));
            SeedSummaryQa();
        }
        foreach (var language in new[] { "zh-Hans", "en" })
        {
            AppLocalization.UseLanguage(language); PopulateNavigation(); navigation.SelectedIndex = MapPageId; RenderSelectedPage();
            for (var i = 0; i < 200 && mapWorkspace?.Ready != true; i++) await Task.Delay(100);
            if (mapWorkspace?.Ready != true) throw new InvalidOperationException("Summary map did not load.");
            foreach (var size in new[] { (1440d, 900d), (1100d, 760d) })
            {
                Width = size.Item1; Height = size.Item2; WindowState = WindowState.Normal;
                foreach (var period in new[] { FootprintPeriod.Month, FootprintPeriod.Day, FootprintPeriod.Year, FootprintPeriod.Week, FootprintPeriod.Custom })
                {
                    var date = period == FootprintPeriod.Month ? new DateOnly(2026, 10, 18) : new DateOnly(2026, 11, 10);
                    mapWorkspace.SelectQaSummary(period, date, period == FootprintPeriod.Custom ? new(2026, 11, 10) : null);
                    for (var i = 0; i < 400 && !mapWorkspace.SummaryReady; i++) await Task.Delay(50);
                    if (!mapWorkspace.SummaryReady) throw new InvalidOperationException("Summary did not finish.");
                    durations[$"{language}-{period}-{size.Item1:0}"] = mapWorkspace.SummaryPlaybackDuration.TotalSeconds;
                    await Task.Delay(700);
                    if (mapWorkspace.SummaryReport?.Records.Count > 0 && !mapWorkspace.SummaryPlaying) throw new InvalidOperationException("Summary did not automatically play after switching.");
                    CaptureVisual(this, Path.Combine(directory, $"{language}-summary-{period}-{size.Item1:0}x{size.Item2:0}.png"));
                    if (language == "zh-Hans" && size.Item1 == 1440 && period != FootprintPeriod.Custom)
                    {
                        foreach (var seconds in new[] { 0d, .3, .75, 1.2 })
                        {
                            mapWorkspace.SeekQaSummary(seconds / mapWorkspace.SummaryPlaybackDuration.TotalSeconds); await Task.Delay(350);
                            CaptureVisual(this, Path.Combine(directory, $"{language}-summary-{period}-camera-{seconds * 1000:0}ms.png"));
                        }
                        mapWorkspace.SeekQaSummary(1);
                    }
                    if (period == FootprintPeriod.Year && size.Item1 == 1440)
                    {
                        mapWorkspace.HoverQaSummary(7); await Task.Delay(80);
                        CaptureVisual(this, Path.Combine(directory, $"{language}-summary-Year-hover-1440x900.png"));
                        mapWorkspace.HoverQaSummary(-1);
                        mapWorkspace.SeekQaSummary(.31);
                        CaptureVisual(this, Path.Combine(directory, $"{language}-summary-Year-motion-1440x900.png"));
                        mapWorkspace.PlayQaSummary(); await Task.Delay(600); mapWorkspace.PlayQaSummary();
                        if (mapWorkspace.SummaryPlaying) throw new InvalidOperationException("Summary playback did not pause.");
                        if (language == "zh-Hans")
                        {
                            mapWorkspace.SeekQaSummary(0);
                            var frames = new List<double>(); var renderTimes = new List<double>(); TimeSpan? last = null; long observed = -1;
                            void Observe(object? sender, EventArgs args)
                            {
                                if (args is not RenderingEventArgs rendering || !mapWorkspace.SummaryPlaying) return;
                                if (observed == mapWorkspace.SummaryRenderRevision) return;
                                observed = mapWorkspace.SummaryRenderRevision;
                                if (last is { } before && rendering.RenderingTime > before) frames.Add((rendering.RenderingTime - before).TotalMilliseconds);
                                renderTimes.Add(mapWorkspace.SummaryRenderMilliseconds);
                                last = rendering.RenderingTime;
                            }
                            CompositionTarget.Rendering += Observe;
                            try { mapWorkspace.PlayQaSummary(); await Task.Delay(mapWorkspace.SummaryPlaybackDuration + TimeSpan.FromMilliseconds(600)); }
                            finally { CompositionTarget.Rendering -= Observe; }
                            if (mapWorkspace.SummaryPlaying || frames.Count == 0) throw new InvalidOperationException("Summary animation did not complete.");
                            frames.Sort(); renderTimes.Sort();
                            File.WriteAllText(Path.Combine(directory, "summary-motion-timing.json"), System.Text.Json.JsonSerializer.Serialize(new
                            { source = "isolated Simulator QA", tier = RenderCapability.Tier >> 16, vertices = mapWorkspace.SummaryRenderVertices, renderP95 = renderTimes[(int)(renderTimes.Count * .95)], frames = frames.Count, medianMilliseconds = frames[frames.Count / 2], p95Milliseconds = frames[(int)(frames.Count * .95)], maximumMilliseconds = frames[^1] }));
                        }
                    }
                    if (mapWorkspace.SummaryScrollableHeight > 0)
                    {
                        mapWorkspace.SeekQaSummary(1);
                        mapWorkspace.ScrollQaSummary(620); await Task.Delay(120);
                        CaptureVisual(this, Path.Combine(directory, $"{language}-summary-{period}-details-{size.Item1:0}x{size.Item2:0}.png"));
                        if (period == FootprintPeriod.Year)
                        {
                            mapWorkspace.ScrollQaSummary(mapWorkspace.SummaryScrollableHeight); await Task.Delay(120);
                            CaptureVisual(this, Path.Combine(directory, $"{language}-summary-Year-details-bottom-{size.Item1:0}x{size.Item2:0}.png"));
                        }
                        mapWorkspace.ScrollQaSummary(0);
                    }
                }
            }
            mapWorkspace.SelectQaSummary(FootprintPeriod.Month, new(2025, 1, 1));
            for (var i = 0; i < 100 && !mapWorkspace.SummaryReady; i++) await Task.Delay(50);
            CaptureVisual(this, Path.Combine(directory, $"{language}-summary-empty.png"));
        }
        AppLocalization.UseLanguage("zh-Hans"); PopulateNavigation(); navigation.SelectedIndex = MapPageId; RenderSelectedPage();
        Width = 1440; Height = 900;
        for (var i = 0; i < 200 && mapWorkspace?.Ready != true; i++) await Task.Delay(100);
        mapWorkspace!.SelectQaSummary(FootprintPeriod.Year, new(2026, 11, 10));
        for (var i = 0; i < 400 && !mapWorkspace.SummaryReady; i++) await Task.Delay(50);
        mapWorkspace.SeekQaSummary(1);
        foreach (var accent in AppAccentColors.Definitions)
        {
            AppAccentColors.Apply(accent.Value); mapWorkspace.ScrollQaSummary(0); await Task.Delay(120);
            CaptureVisual(this, Path.Combine(directory, $"summary-accent-{accent.Value}.png"));
            mapWorkspace.ScrollQaSummary(620); await Task.Delay(120);
            CaptureVisual(this, Path.Combine(directory, $"summary-accent-{accent.Value}-details.png"));
            mapWorkspace.SelectQaTab(0); await Task.Delay(200);
            CaptureVisual(this, Path.Combine(directory, $"footprints-accent-{accent.Value}.png"));
            mapWorkspace.SelectQaTab(2); await Task.Delay(120);
            CaptureVisual(this, Path.Combine(directory, $"tracks-accent-{accent.Value}.png"));
            mapWorkspace.SelectQaSummary(FootprintPeriod.Year, new(2026, 11, 10));
            for (var i = 0; i < 400 && !mapWorkspace.SummaryReady; i++) await Task.Delay(50);
            mapWorkspace.SeekQaSummary(1);
        }
        AppAccentColors.Apply(AppAccentColor.DefaultBlue);
        File.WriteAllText(Path.Combine(directory, "summary-durations.json"), System.Text.Json.JsonSerializer.Serialize(durations));
    }
    private void SeedSummaryQa()
    {
        var tracks = store.ListTracks().Where(t => t.CatalogKind == TrackCatalogKind.PlaygroundOfficial).Take(24)
            .Select(t => store.LoadTrack(t.Id)!.Value.Track).Where(t => t.Points.Count > 20).ToArray();
        if (tracks.Length == 0) throw new InvalidOperationException("Summary QA requires catalog geometry.");
        var knownCars = new[] { 3558, 231, 423, 6001, 6002, 6003 };
        // Synthetic metadata exercises report totals independently of map display sampling.
        void Session(DateTime local, int minutes, double kilometers, int car, int route)
        {
            for (var elapsed = 0; elapsed < minutes; elapsed += 5)
            {
                var countMinutes = Math.Min(5, minutes - elapsed); var start = new DateTimeOffset(local.AddMinutes(elapsed), TimeZoneInfo.Local.GetUtcOffset(local));
                var geometry = tracks[route % tracks.Length].Points; var count = Math.Min(160, geometry.Count);
                var points = Enumerable.Range(0, count).Select(i => { var p = geometry[i * (geometry.Count - 1) / (count - 1)]; return new FootprintPoint((uint)(i * countMinutes * 60_000 / (count - 1)), new((float)p.X, (float)p.Y, (float)p.Z), 40); }).ToArray();
                var id = Guid.NewGuid(); var summary = new FootprintSummary(id, "fh6-japan", start, start.AddMinutes(countMinutes), (int)start.Offset.TotalMinutes,
                    car, 4, 800, 2, count, kilometers * 1000 * countMinutes / minutes, countMinutes * 60, countMinutes * 60, 40, $"{local:yyyy-MM-dd}/{id:N}.lfzfoot");
                FootprintFile.Write(directories.FootprintsPath, new(summary, points)); store.SaveFootprintSummary(summary);
            }
        }
        var days = new[] { 1, 2, 4, 5, 8, 10, 11, 13, 15, 17, 18, 20, 21, 23, 25, 27, 29, 31 };
        var distances = new[] { 42d, 65, 40, 84, 32, 80, 124, 54, 54, 50, 146.8, 88, 72, 86, 32, 54, 52, 123.2 };
        var total = distances.Sum();
        for (var i = 0; i < days.Length; i++)
            Session(new(2026, 10, days[i], 10, 0, 0), 42, distances[i] * 1284 / total, knownCars[i % knownCars.Length], i);
        foreach (var (month, distance) in new[] { (6, 1540d), (7, 2280d), (8, 3140d), (9, 1860d) })
            for (var i = 0; i < 16; i++) Session(new(2026, month, i + 1, 10, 0, 0), 75, distance / 16, knownCars[i % 3], i + month);
        Session(new(2026, 11, 9, 9, 20, 0), 28, 41.7, knownCars[0], 4);
        Session(new(2026, 11, 9, 13, 8, 0), 30, 44.7, knownCars[0], 5);
    }
}
