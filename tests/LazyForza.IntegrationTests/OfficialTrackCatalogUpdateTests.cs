using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using LazyForza.Storage;
using LazyForza.Telemetry;
using LazyForza.Update;

namespace LazyForza.IntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed class OfficialTrackCatalogUpdateTests
{
    [TestMethod]
    [DataRow("zh-Hans", "下载更新", "立即重启", "稍后重启")]
    [DataRow("en", "Download update", "Restart now", "Restart later")]
    public void CompletedDownloadOffersImmediateRestartOrLater(string language, string download, string restart, string later) => WpfTestHost.Run(() =>
    {
        using var data = new TestData();
        using var overlay = new OverlayCoordinator();
        var root = data.Directories.Root;
        var bundled = PlaygroundOfficialTrackCatalog.LoadEmbedded();
        var document = bundled with { Version = "2099.01.01.1", Tracks = [.. bundled.Tracks, AdditionalRoute(bundled.Tracks[^1])] };
        using var catalog = new OfficialTrackCatalogUpdateManager(data.Store, data.Directories, new(new FakeMirrors(document)));
        catalog.ApplyAtStartup(out _);
        var telemetry = new TelemetryHub(new SimulatorTelemetrySource(60), new TelemetryOptions());
        var modules = new ModuleManager(BuiltInModuleCatalog.Create(data.Store, TelemetrySourceKind.Simulator),
            new ModuleContext(telemetry, overlay, data.Store, data.Store, _ => { }));
        var recorder = new TelemetryRecorderController(telemetry, data.Directories, data.Store, TelemetrySourceKind.Simulator,
            modules.Modules.OfType<LapAnalysisModule>().Single(), _ => { });
        var diagnostics = new DiagnosticCaptureService(telemetry, root, _ => { });
        var profile = Path.Combine(root, "profile.json");
        using var appUpdates = new ApplicationUpdateManager(data.Store, data.Directories,
            new(ApplicationDistributionKind.Development, profile, Path.Combine(root, "initialization.json")), _ => { });
        appUpdates.CheckOnStartup = false;
        var previousLanguage = AppLocalization.CurrentLanguage;
        AppLocalization.UseLanguage(language);
        var window = new MainWindow(modules, telemetry, overlay, data.Store, data.Directories, recorder, TelemetrySourceKind.Live,
            appUpdates, diagnostics, new(modules, data.Store), new(profile), trackCatalogUpdates: catalog)
        { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            var sawRestart = false;
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            Task? pending = null;
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Background, (_, _) =>
            {
                if (Application.Current.Windows.OfType<AppDialogWindow>().FirstOrDefault() is { } dialog)
                {
                    var buttons = Descendants<Button>(dialog).ToArray();
                    if (buttons.FirstOrDefault(button => Equals(button.Content, download)) is { } consent)
                        consent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else if (buttons.FirstOrDefault(button => Equals(button.Content, later)) is { } deferred)
                    {
                        sawRestart = buttons.Any(button => Equals(button.Content, restart));
                        deferred.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    else if (DateTime.UtcNow >= deadline) dialog.Close();
                }
                if (pending?.IsCompleted == true || DateTime.UtcNow >= deadline) frame.Continue = false;
            }, window.Dispatcher);
            try
            {
                pending = window.CheckStartupUpdatesAsync(checkVehicleNames: false);
                Dispatcher.PushFrame(frame);
                Assert.IsTrue(pending.IsCompleted);
                pending.GetAwaiter().GetResult();
                Assert.IsTrue(sawRestart, "A validated download must offer an immediate restart.");
                Assert.AreEqual(bundled.Version, catalog.Active?.Version);
                Assert.AreEqual(document.Version, catalog.Pending?.Version);
            }
            finally { timer.Stop(); }
        }
        finally
        {
            window.Close();
            recorder.DisposeAsync().AsTask().GetAwaiter().GetResult();
            modules.DisposeAsync().AsTask().GetAwaiter().GetResult();
            diagnostics.DisposeAsync().AsTask().GetAwaiter().GetResult();
            telemetry.DisposeAsync().AsTask().GetAwaiter().GetResult();
            AppLocalization.UseLanguage(previousLanguage);
        }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
    }

    private sealed record ModuleContext(ITelemetryFeed Telemetry, IHudHost Hud, IModuleSettingsStore Settings,
        IAnalysisStore AnalysisStore, Action<string> Log) : IModuleContext;

    [TestMethod]
    public async Task ConsentStagesValidatedMirrorFallbackAndRestartInstallsWithoutReplacingExistingGeometry()
    {
        using var data = new TestData();
        var bundled = PlaygroundOfficialTrackCatalog.LoadEmbedded();
        var newEntry = AdditionalRoute(bundled.Tracks[^1]);
        var newer = bundled with { Version = "2099.01.01.1", Tracks = [.. bundled.Tracks, newEntry] };
        using var mirror = new FakeMirrors(newer) { CorruptGitCode = true };
        using var manager = new OfficialTrackCatalogUpdateManager(data.Store, data.Directories, new(mirror));
        Assert.AreEqual(bundled.Version, manager.ApplyAtStartup(out var initialError).Version);
        Assert.IsNull(initialError);
        data.Store.SaveTrack(newEntry.Track with { CatalogKind = TrackCatalogKind.UserCustom, Name = "公路 | 测试新赛道" }, newEntry.Sectors);
        var originalRevision = LapTrackRevision.Create(data.Store.LoadTrack(newEntry.Track.Id)!.Value.Track);
        var lap = new LapRecord(Guid.NewGuid(), newEntry.Track.Id, newEntry.Track.Direction, newEntry.Sectors[0].SectorSchemaVersion,
            Guid.NewGuid(), new(1, 4, 800, 1, 6, 8000, "", ""), DateTimeOffset.UtcNow, 55, true, null, [], [])
            { TrackRevision = originalRevision };
        data.Store.SaveLap(lap);

        var offer = await manager.CheckAsync(default);
        Assert.IsNotNull(offer);
        Assert.AreEqual(newer.Version, offer.Version);
        Assert.AreEqual(0, mirror.AssetRequests);
        var older = offer with { Version = "2098.12.31.1" };
        manager.Ignore(older);
        Assert.IsTrue(manager.IsIgnored(older));
        Assert.IsFalse(manager.IsIgnored(offer));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => manager.StageAsync(older, default));

        await manager.StageAsync(offer, default);
        Assert.AreEqual(2, mirror.AssetRequests, "Try the other mirror after a checksum mismatch.");
        Assert.IsTrue(File.Exists(data.CachePath));
        Assert.AreEqual(bundled.Version, manager.Active?.Version);
        Assert.AreEqual(TrackCatalogKind.UserCustom, data.Store.LoadTrack(newEntry.Track.Id)!.Value.Track.CatalogKind);
        Assert.IsNull(await manager.CheckAsync(default), "A staged revision should not prompt again.");

        using var nextLaunch = new OfficialTrackCatalogUpdateManager(data.Store, data.Directories);
        Assert.AreEqual(newer.Version, nextLaunch.ApplyAtStartup(out var restartError).Version);
        Assert.IsNull(restartError);
        var installed = data.Store.LoadTrack(newEntry.Track.Id);
        Assert.IsNotNull(installed);
        Assert.AreEqual(TrackCatalogKind.PlaygroundOfficial, installed.Value.Track.CatalogKind);
        Assert.AreEqual("测试新赛道", installed.Value.Track.Name);
        Assert.AreEqual(originalRevision, LapTrackRevision.Create(installed.Value.Track));
        CollectionAssert.AreEqual(newEntry.Sectors.ToArray(), installed.Value.Sectors.ToArray());
        Assert.AreEqual("Test New Circuit", PlaygroundOfficialTrackCatalog.GetEnglishNames(data.Store)["测试新赛道"]);
        Assert.AreEqual(lap.Id, data.Store.LoadLaps(newEntry.Track.Id, 10).Single().Id);
        Assert.IsNull(nextLaunch.Pending);
        Assert.IsTrue(File.Exists(data.CachePath));
        Assert.AreEqual(newer.Version, nextLaunch.ApplyAtStartup(out var offlineError).Version);
        Assert.IsNull(offlineError);
    }

    [TestMethod]
    public async Task FailedDownloadsAndIncompleteCatalogsKeepInstalledTracks()
    {
        using var data = new TestData();
        var bundled = PlaygroundOfficialTrackCatalog.LoadEmbedded();
        var incomplete = bundled with { Version = "2099.01.01.1", Tracks = bundled.Tracks.Skip(1).ToArray() };
        using var mirror = new FakeMirrors(incomplete) { CorruptGitCode = true, CorruptGitHub = true };
        using var manager = new OfficialTrackCatalogUpdateManager(data.Store, data.Directories, new(mirror));
        var current = manager.ApplyAtStartup(out _);
        var offer = await manager.CheckAsync(default);
        Assert.IsNotNull(offer);
        await Assert.ThrowsExactlyAsync<IOException>(() => manager.StageAsync(offer, default));
        mirror.CorruptGitHub = false;
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => manager.StageAsync(offer, default));
        Assert.IsFalse(File.Exists(data.CachePath));
        Assert.AreEqual(current.Version, manager.ApplyAtStartup(out _).Version);
        Assert.AreEqual(bundled.Tracks.Count, data.Store.CountTracks(TrackCatalogKind.PlaygroundOfficial));
    }

    private static PlaygroundTrackCatalogEntry AdditionalRoute(PlaygroundTrackCatalogEntry fixture)
    {
        var id = Guid.NewGuid();
        return new(fixture.Track with { Id = id, Name = "测试新赛道" },
            fixture.Sectors.Select(sector => sector with { TrackId = id }).ToArray()) { EnglishName = "Test New Circuit" };
    }

    private sealed class FakeMirrors : HttpMessageHandler
    {
        private readonly byte[] asset;
        private readonly byte[] manifest;
        internal bool CorruptGitCode { get; set; }
        internal bool CorruptGitHub { get; set; }
        internal int AssetRequests { get; private set; }

        internal FakeMirrors(PlaygroundTrackCatalogDocument document)
        {
            using var stream = new MemoryStream();
            using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(gzip, document);
            asset = stream.ToArray();
            manifest = JsonSerializer.SerializeToUtf8Bytes(new OfficialTrackCatalogManifest(1, document.Version, document.Tracks.Count,
                asset.Length, Convert.ToHexString(SHA256.HashData(asset))), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var gitCode = uri.Host == "api.gitcode.com";
            if (uri.AbsolutePath.EndsWith("manifest.json", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(gitCode
                    ? JsonSerializer.SerializeToUtf8Bytes(new { content = Convert.ToBase64String(manifest) }) : manifest) });

            AssetRequests++;
            var bytes = (gitCode ? CorruptGitCode : CorruptGitHub) ? new byte[asset.Length] : asset;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    private sealed class TestData : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("lfz-online-tracks-");
        internal TestData()
        {
            Directories = new DataDirectoryService(directory.FullName);
            Store = new LazyForzaStore(Directories.DatabasePath);
        }

        internal DataDirectoryService Directories { get; }
        internal LazyForzaStore Store { get; }
        internal string CachePath => Path.Combine(directory.FullName, "Cache", "official-tracks.zip");

        public void Dispose()
        {
            Store.Dispose();
            directory.Delete(recursive: true);
        }
    }
}
