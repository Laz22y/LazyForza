using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LazyForza.App;
using LazyForza.Seasonal;
using LazyForza.Storage;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class SeasonalCatalogTests
{
    private static readonly DateTimeOffset Start = SeasonalCatalog.Bundled().Series[^1].Seasons[^1].End.ToUniversalTime();

    private static string CatalogJson(int version = 1)
    {
        var weeks = Enumerable.Range(0, 4).Select(i => new
        {
            start = Start.AddDays(i * 7), end = Start.AddDays((i + 1) * 7),
            events = new[] { new { type = "Weekly Challenge", name = $"Week {i + 1}", points = 5 } }
        });
        return JsonSerializer.Serialize(new
        {
            schemaVersion = version,
            series = new[] { new { number = 32, name = "Future series", seasons = weeks, shared = Array.Empty<object>() } }
        });
    }

    [TestMethod]
    public void NewSeriesUsesSuppliedScheduleAndPoints()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(CatalogJson()));
        var catalog = SeasonalCatalog.Read(input);
        Assert.AreEqual(32, catalog.SelectAt(Start).Series.Number);
        Assert.AreEqual(0, catalog.SelectAt(Start.AddMonths(-2)).Season);
        Assert.AreEqual(0, catalog.SelectAt(Start.AddDays(7).AddTicks(-1)).Season);
        Assert.AreEqual(1, catalog.SelectAt(Start.AddDays(7).ToOffset(TimeSpan.FromHours(8))).Season);
        Assert.AreEqual(3, catalog.SelectAt(Start.AddMonths(2)).Season);
        Assert.AreEqual(5, catalog.Series.Single().Seasons[0].Events.Single().Points);
    }

    [TestMethod]
    public void EnglishStuntRestrictionFallsBackForOlderCatalogs()
    {
        var original = new SeasonalEvent { Type = "PR Stunt - Speed Trap", Name = "Speed trap", Restriction = "Japan - B Class" };
        var translated = original with { Restriction = "日本车辆 · B 级", EnglishRestriction = original.Restriction };

        Assert.AreEqual(translated.Restriction, translated.Localized(false).Restriction);
        Assert.AreEqual(original.Restriction, translated.Localized(true).Restriction);
        Assert.AreEqual(original.Restriction, original.Localized(true).Restriction);
    }

    [TestMethod]
    public void BundledHistoryLocalizesActivityDetailsAndKeepsEnglishAvailable()
    {
        var catalog = SeasonalCatalog.Bundled();
        var recordCount = catalog.Series.Where(series => series.Number <= 6)
            .Sum(series => series.Shared.Length + series.Seasons.Sum(week => week.Events.Length));
        Assert.AreEqual(528, recordCount);

        var winter = catalog.Series.Single(series => series.Number == 4).Seasons[2];
        var championship = winter.Events.Single(item => item.EnglishName == "Modern Marvels");
        Assert.AreEqual("现代拉力赛车 · B 级", championship.Requirement);
        Assert.AreEqual("河津七泷攀爬赛", championship.Routes[1]);
        var english = championship.Localized(true);
        Assert.AreEqual("Modern Marvels", english.Name);
        Assert.AreEqual("Modern Rally - B Class", english.Requirement);
        CollectionAssert.AreEqual(new[] { "Taiyaki Scramble", "Kawazu Nanadaru Scramble", "Kinkaku-ji Trail" }, english.Routes);

        var summer = catalog.Series.Single(series => series.Number == 1).Seasons[0];
        var weekly = summer.Events.Single(item => item.Type == "Weekly Challenge");
        Assert.AreEqual("测速区间", weekly.Chapters[1]);
        var englishWeekly = weekly.Localized(true);
        Assert.AreEqual("2022 Toyota GR86", englishWeekly.Requirement);
        Assert.AreEqual("Speed Zones", englishWeekly.Chapters[1]);
        Assert.AreEqual("2022 Toyota GR86; Speed Zones; Speed Skills; Touge", weekly.SourceRequirement);
    }

    [DataTestMethod]
    [DataRow(1, 45, 45, 45, 45, 180)]
    [DataRow(2, 50, 50, 50, 50, 200)]
    [DataRow(3, 53, 53, 53, 53, 212)]
    [DataRow(4, 53, 52, 53, 53, 211)]
    [DataRow(5, 53, 52, 53, 53, 211)]
    [DataRow(6, 53, 53, 53, 53, 212)]
    [DataRow(7, 54, 54, 54, 54, 216)]
    [DataRow(8, 58, 53, 55, 53, 219)]
    [DataRow(9, 55, 53, 55, 55, 218)]
    public void BundledPointsMatchWeeklyAndSeriesTotals(int number, int summer, int autumn, int winter, int spring, int seriesTotal)
    {
        var series = SeasonalCatalog.Bundled().Series.Single(item => item.Number == number);
        var ledger = SeasonalCompletionLedger.InMemory();
        var shared = SeasonalProgress.Bind(series.Shared, number, SeasonalScope.Series, series.Seasons[0].Start).ToArray();
        var weeks = series.Seasons.Select((week, index) => new SeasonBoard(week.Start, week.End,
            SeasonalProgress.Bind(week.Events, number, (SeasonalScope)index, week.Start).ToArray(), shared)).ToArray();
        var activities = weeks.SelectMany(week => week.Events).Concat(shared).Where(item => item.IsActivity()).ToArray();
        Assert.IsTrue(activities.All(item => item.Points > 0));
        ledger.Set(activities.Select(item => item.ProgressKey!.Value), true, series.Seasons[^1].End);
        CollectionAssert.AreEqual(new long[] { summer, autumn, winter, spring },
            weeks.Select(week => SeasonalProgress.ScoreWeek(week, ledger).Points).ToArray());
        Assert.AreEqual((long)seriesTotal, SeasonalProgress.Score(activities, ledger).Points);
        foreach (var week in weeks)
            Assert.AreEqual(7, week.Events.Count(item => item.Type == "Daily Challenge"));
    }

    [TestMethod]
    public void BundledRoutePreviewsUseOfficialSimplifiedChineseNamesInEnglishRouteOrder()
    {
        var tracks = PlaygroundOfficialTrackCatalog.LoadEmbedded().Tracks.Select(entry => entry.Track).ToArray();
        var officialNames = tracks.Select(track => track.Name).ToHashSet(StringComparer.Ordinal);
        using var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("LazyForza.App.Localization.en.json")!;
        var translations = JsonSerializer.Deserialize<Dictionary<string, string>>(resource)!;
        var officialByEnglish = tracks.ToDictionary(track => translations[$"literal:{track.Name}"], track => track.Name,
            StringComparer.OrdinalIgnoreCase);

        var events = SeasonalCatalog.Bundled().Series.SelectMany(series => series.Seasons.SelectMany(season => season.Events));
        foreach (var race in events.Where(item => item.Routes.Length > 0))
        {
            var english = race.Localized(true).Routes;
            Assert.IsNotNull(race.EnglishRoutes, race.Name);
            for (var i = 0; i < race.Routes.Length; i++)
            {
                Assert.IsTrue(officialNames.Contains(race.Routes[i]), $"{race.Name}: {race.Routes[i]}");
                if (officialByEnglish.TryGetValue(english[i], out var chinese))
                    Assert.AreEqual(chinese, race.Routes[i], $"{race.Name}: {english[i]}");
            }
        }
    }

    [TestMethod]
    public async Task LocalSourceReadsReplacementAndRecoversFromInvalidCatalogs()
    {
        using var scratch = new TemporaryCatalogDirectory();
        var source = new LocalSeasonalCatalogSource(scratch.Root);
        var date = new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
        var bundled = await source.LoadAsync(default);
        Assert.AreEqual(7, bundled.SelectAt(date).Series.Number);
        Assert.AreEqual(3, bundled.SelectAt(date).Season);
        var path = Path.Combine(scratch.Root, "Seasonal", "catalog.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, CatalogJson());
        Assert.AreEqual(32, (await source.LoadAsync(default)).Series.Single().Number);
        foreach (var invalid in new[]
        {
            "{", CatalogJson(2), CatalogJson().Replace("+00:00", ""),
            CatalogJson().Replace(JsonSerializer.Serialize(Start.AddDays(7)), JsonSerializer.Serialize(Start.AddDays(-7))),
            CatalogJson().Replace(",\"points\":5", ""), CatalogJson().Replace("\"points\":5", "\"points\":null"),
            CatalogJson().Replace("\"points\":5", "\"points\":0"),
            CatalogJson().Replace("Weekly Challenge", "Monthly Rivals").Replace("\"points\":5", "\"points\":4")
        })
        {
            await File.WriteAllTextAsync(path, invalid);
            Assert.AreEqual(7, (await source.LoadAsync(default)).SelectAt(date).Series.Number);
            Assert.AreEqual(invalid, await File.ReadAllTextAsync(path));
        }
    }

    [TestMethod]
    public async Task HostedSourceRetainsHistoryAndFallsBackToACachedSnapshotOffline()
    {
        using var scratch = new TemporaryCatalogDirectory();
        using var bundled = typeof(SeasonalCatalog).Assembly.GetManifestResourceStream("LazyForza.Seasonal.Catalog")!;
        var extended = JsonNode.Parse(bundled)!;
        extended["series"]!.AsArray().Add(JsonNode.Parse(CatalogJson())!["series"]![0]!.DeepClone());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(extended);
        var response = JsonSerializer.Serialize(new { encoding = "base64", content = Convert.ToBase64String(bytes), size = bytes.Length });
        var calls = new List<string>();
        var offline = false;
        using var client = new HttpClient(new StubCatalogHandler(uri =>
        {
            calls.Add(uri.Host);
            return offline || uri.Host == "api.gitcode.com"
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }));
        var source = new HostedSeasonalCatalogSource(scratch.Root, client);
        Assert.AreEqual(32, (await source.LoadAsync(default)).SelectAt(Start).Series.Number);
        CollectionAssert.AreEqual(new[] { "api.gitcode.com", "api.github.com" }, calls);
        calls.Clear();
        offline = true;
        Assert.AreEqual(32, (await source.LoadAsync(default)).SelectAt(Start).Series.Number);
        Assert.HasCount(0, calls, "A fresh cache should avoid another download.");
        var cache = Path.Combine(scratch.Root, "Seasonal", "catalog-cache.json");
        File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddDays(-1));
        Assert.AreEqual(32, (await source.LoadAsync(default)).SelectAt(Start).Series.Number);
        Assert.HasCount(2, calls);
    }

    [TestMethod]
    public async Task HostedSourceRejectsIncompleteHistoryAndHonorsTheManualOverride()
    {
        using var scratch = new TemporaryCatalogDirectory();
        var bytes = Encoding.UTF8.GetBytes(CatalogJson());
        var response = JsonSerializer.Serialize(new { encoding = "base64", content = Convert.ToBase64String(bytes), size = bytes.Length });
        var requests = 0;
        using var client = new HttpClient(new StubCatalogHandler(_ =>
        {
            requests++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }));
        var source = new HostedSeasonalCatalogSource(scratch.Root, client);
        Assert.AreEqual(SeasonalCatalog.Bundled().Series[^1].Number, (await source.LoadAsync(default)).Series[^1].Number);
        Assert.AreEqual(2, requests);
        var folder = Path.Combine(scratch.Root, "Seasonal");
        Assert.IsFalse(File.Exists(Path.Combine(folder, "catalog-cache.json")));
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "catalog.json"), bytes);
        Assert.AreEqual(32, (await source.LoadAsync(default)).Series.Single().Number);
        Assert.AreEqual(2, requests);
    }

    [TestMethod]
    public async Task SeasonalCoverFallsBackToSecondMirrorAndIsAvailableOffline()
    {
        using var scratch = new TemporaryCatalogDirectory();
        using var buffer = new MemoryStream();
        var bitmap = BitmapSource.Create(768, 432, 96, 96, PixelFormats.Gray8, null, new byte[768 * 432], 768);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(buffer);
        var cover = buffer.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(cover)).ToLowerInvariant();
        var series = SeasonalCatalog.Bundled().Series[^1] with { CoverSha256 = JsonSerializer.SerializeToElement(digest) };
        var calls = new List<Uri>();
        using var client = new HttpClient(new StubCatalogHandler(uri =>
        {
            calls.Add(uri);
            var bytes = uri.Host == "api.gitcode.com" ? new byte[] { 0, 1, 2 } : cover;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { encoding = "base64", content = Convert.ToBase64String(bytes), size = bytes.Length }))
            };
        }));
        var live = new SeasonalCoverSource(scratch.Root, allowRemote: true, client: client);
        var results = await Task.WhenAll(live.LoadAsync(series), live.LoadAsync(series));
        Assert.IsNotNull(results[0]);
        Assert.AreSame(results[0], results[1]);
        Assert.IsTrue(results[0]!.IsFrozen);
        CollectionAssert.AreEqual(new[] { "api.gitcode.com", "api.github.com" }, calls.Select(uri => uri.Host).ToArray());
        Assert.IsTrue(calls.All(uri => uri.AbsolutePath.EndsWith($"/seasonal/v1/covers/S{series.Number:00}-{digest}.jpg", StringComparison.Ordinal)));

        var cache = Path.Combine(scratch.Root, "Seasonal", "covers", $"S{series.Number:00}.jpg");
        CollectionAssert.AreEqual(cover, await File.ReadAllBytesAsync(cache));
        var offline = new SeasonalCoverSource(scratch.Root, allowRemote: false, client: client);
        var image = await offline.LoadAsync(series);
        Assert.IsNotNull(image);
        Assert.AreEqual(768, image.PixelWidth);
        var changed = series with { CoverSha256 = JsonSerializer.SerializeToElement(new string('0', 64)) };
        Assert.IsNull(await offline.LoadAsync(changed));
        Assert.HasCount(2, calls);
    }

    [DataTestMethod]
    [DataRow("42")]
    [DataRow("{\"sha\":\"invalid\"}")]
    [DataRow("\"not a hash\"")]
    public void MalformedCoverMetadataDoesNotInvalidateTheCatalog(string metadata)
    {
        var document = JsonNode.Parse(CatalogJson())!;
        document["series"]![0]!["coverSha256"] = JsonNode.Parse(metadata);
        using var bytes = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(document));
        var series = SeasonalCatalog.Read(bytes).Series.Single();
        Assert.IsNull(series.CoverHash);
        Assert.AreEqual(5, series.Seasons[0].Events.Single().Points);
    }

    private sealed class StubCatalogHandler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request.RequestUri!));
    }

    private sealed class TemporaryCatalogDirectory : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("lfz-playlist-").FullName;
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
