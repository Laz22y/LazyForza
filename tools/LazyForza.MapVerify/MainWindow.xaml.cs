using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Telemetry;
using Microsoft.Win32;

namespace LazyForza.MapVerify;

public partial class MainWindow : Window
{
    private readonly string outputRoot;
    private readonly string settingsPath;
    private readonly bool offlinePreview;
    private ToolSettings settings;
    private MapMetadata? metadata;
    private CompressionReport? report;
    private string? reportDirectory;
    private RoadMapReport? roads;
    private string? roadsDirectory;
    private MapTileCache? cache;
    private MapPositionTracker? tracker;
    private MapOverlayWindow? overlay;
    private TelemetryHub? hub;
    private ITelemetrySubscription? subscription;
    private readonly DispatcherTimer timer;
    private CancellationTokenSource? buildCancellation;
    private Task<string>? buildTask;
    private bool closing, closed, syncingScroll, initializing = true;

    public MainWindow(bool offlinePreview = false)
    {
        this.offlinePreview = offlinePreview;
        var root = FindRepository();
        outputRoot = root is null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LazyForza.MapVerify")
            : Path.Combine(root, "artifacts", "map-validation");
        settingsPath = Path.Combine(outputRoot, "settings.json");
        settings = ReadSettings();
        InitializeComponent();
        PortBox.Text = settings.Port.ToString(CultureInfo.InvariantCulture);
        SourcePath.Text = settings.SourceMetadata ?? (root is null ? "" : Path.Combine(root, "artifacts", "map-export", "fh6-japan-summer-20261109", "map.json"));
        OfficialTracksCheck.IsChecked = settings.ShowOfficialTracks;
        RegionsCheck.IsChecked = settings.ShowRegions;
        MapSurface.RegionSelected += MapRegion_Selected;
        timer = new(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => RefreshPosition(), Dispatcher);
        timer.Stop();
        Closing += OnClosing;
        DpiChanged += (_, _) => UpdateMagnification();
    }
    public async Task InitializeAsync()
    {
        try
        {
            if (File.Exists(SourcePath.Text)) LoadSource(SourcePath.Text);
            else StatusText.Text = "请选择采集成果中的 map.json。";
            await UpdateOfficialTracksAsync();
            UpdateRegions();
        }
        catch (Exception error) { StatusText.Text = error.Message; }
        initializing = false;
    }
    private void LoadSource(string path)
    {
        if (Path.GetExtension(path).Equals(".lfzmap", StringComparison.OrdinalIgnoreCase)) { LoadStandalone(path); return; }
        var next = MapMetadata.Load(path);
        metadata = next; SourcePath.Text = Path.GetFullPath(path); SourceText.Text = next.Source;
        tracker = new(next); FreezeCheck.IsChecked = false;
        MapSurface.Attach(null); MapSurface.SetPosition(null); overlay?.Map.Attach(null); overlay?.Map.SetPosition(null); cache?.Dispose(); cache = null;
        ProfileBox.ItemsSource = null; SampleBox.ItemsSource = null; report = null; roads = null;
        OriginalImage.Source = CompressedImage.Source = null; BuildButton.IsEnabled = RoadsButton.IsEnabled = true;
        SizeText.Text = ComparisonSummary.Text = MetricText.Text = "";
        var roadMatch = Directory.Exists(outputRoot) ? Directory.EnumerateFiles(outputRoot, "roads.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains(".building-", StringComparison.Ordinal)).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(f =>
            {
                try { return ReadRoadReport(f).SourceSha256.Equals(next.ImageSha256, StringComparison.OrdinalIgnoreCase); }
                catch (Exception error) when (error is IOException or JsonException) { return false; }
            }) : null;
        if (roadMatch is not null) LoadRoadReport(roadMatch);
        var match = Directory.Exists(outputRoot) ? Directory.EnumerateFiles(outputRoot, "comparison.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains(".building-", StringComparison.Ordinal))
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(f =>
            {
                try { return ReadReport(f).SourceSha256.Equals(next.ImageSha256, StringComparison.OrdinalIgnoreCase); }
                catch (Exception error) when (error is IOException or JsonException) { return false; }
            }) : null;
        if (match is not null) LoadReport(match);
        else if (roads is not null) RefreshChoices();
        else StatusText.Text = "在“画质与体积”页制作压缩对比包，完成后即可显示地图和 Overlay。";
    }
    private void LoadStandalone(string path)
    {
        var package = new MapPackage(path);
        metadata = package.Map; tracker = new(metadata); SourcePath.Text = Path.GetFullPath(path); SourceText.Text = metadata.Source;
        report = null; roads = null; ProfileBox.ItemsSource = null; SampleBox.ItemsSource = null;
        OriginalImage.Source = CompressedImage.Source = null; BuildButton.IsEnabled = RoadsButton.IsEnabled = false;
        var old = cache; cache = new(package);
        MapSurface.Attach(cache); MapSurface.SetPosition(null); overlay?.Map.Attach(cache); overlay?.Map.SetPosition(null); old?.Dispose();
        MapSurface.Fit(); FreezeCheck.IsChecked = false;
        ProfileBox.ItemsSource = new[] { new CompressionProfile("standalone", package.Manifest.Profile, package.Manifest.Codec, package.Manifest.Quality, package.Manifest.Levels[0].Downsample) };
        ProfileBox.SelectedIndex = 0; SizeText.Text = MiB(new FileInfo(path).Length);
        ComparisonSummary.Text = "当前载入独立地图包。原图画质对比可通过选择采集成果中的 map.json 打开。";
        MetricText.Text = ""; StatusText.Text = "地图包已就绪，可接收遥测并显示 Overlay。";
    }
    private static CompressionReport ReadReport(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("对比记录过大。");
        return JsonSerializer.Deserialize<CompressionReport>(File.ReadAllBytes(path), MapPackage.JsonOptions) ?? throw new InvalidDataException("对比记录为空。");
    }
    private static RoadMapReport ReadRoadReport(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("道路图层记录过大。");
        return JsonSerializer.Deserialize<RoadMapReport>(File.ReadAllBytes(path), MapPackage.JsonOptions) ?? throw new InvalidDataException("道路图层记录为空。");
    }
    private void LoadRoadReport(string path)
    {
        var loaded = ReadRoadReport(path);
        if (loaded.FormatVersion != 1 || loaded.Samples.Length == 0 || loaded.SourceSha256 != metadata?.ImageSha256 ||
            loaded.Width != metadata.Width || loaded.Height != metadata.Height) throw new InvalidDataException("道路简图与所选地图不匹配。");
        roadsDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        _ = SafePath(roadsDirectory, loaded.PackageFile);
        foreach (var sample in loaded.Samples) _ = SafePath(roadsDirectory, sample.OriginalFile);
        roads = loaded;
    }
    private void LoadReport(string path)
    {
        var loaded = ReadReport(path);
        if (loaded.FormatVersion != 1 || loaded.Results.Length == 0 || loaded.Samples.Length == 0 ||
            loaded.SourceSha256 != metadata?.ImageSha256) throw new InvalidDataException("对比包与所选地图不匹配。");
        reportDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (var result in loaded.Results) _ = ResultPath(result.File);
        foreach (var sample in loaded.Samples) _ = ResultPath(sample.OriginalFile);
        report = loaded;
        RefreshChoices();
    }
    private void RefreshChoices()
    {
        var choices = report?.Results.Select(r => r.Profile).ToList() ?? [];
        if (roads is not null) choices.Add(CompressionProfile.Roads);
        ProfileBox.ItemsSource = choices;
        ProfileBox.SelectedItem = choices.FirstOrDefault(p => p.Id == settings.ProfileId) ?? choices.FirstOrDefault();
        ComparisonSummary.Text = report is null ? "" : $"原图：{report.Width:N0} × {report.Height:N0}   {MiB(report.OriginalBytes)}\n" +
            string.Join("\n", report.Results.Select(r => $"{r.Profile.Name,-24}  {MiB(r.Bytes),10}   减少 {100d * (1 - (double)r.Bytes / report.OriginalBytes):F1}%"));
        if (roads is not null) ComparisonSummary.Text += $"\n道路简图（透明图层、PNG 无损分块）  {MiB(roads.PackageBytes)}";
        StatusText.Text = "地图已就绪。接收遥测后，黄色标记显示当前车辆位置；橙色标记表示保留的位置。";
    }
    private string ResultPath(string relative) => SafePath(reportDirectory ?? throw new InvalidOperationException("尚未载入对比包。"), relative);
    private static string SafePath(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new InvalidDataException("对比包文件不存在或路径无效。");
        return path;
    }
    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "地图文件|*.json;*.lfzmap|采集坐标文件|*.json|独立地图包|*.lfzmap", Title = "选择地图" };
        if (dialog.ShowDialog(this) != true) return;
        try { await StopTelemetryAsync(); LoadSource(dialog.FileName); await UpdateOfficialTracksAsync(); UpdateRegions(); SaveSettings(); }
        catch (Exception error) { StatusText.Text = error.Message; }
    }
    private async void Build_Click(object sender, RoutedEventArgs e) => await BuildAsync(false);
    private async void Roads_Click(object sender, RoutedEventArgs e) => await BuildAsync(true);
    private async Task BuildAsync(bool roadLayer)
    {
        if (metadata is null || buildTask is not null) return;
        buildCancellation = new(); var token = buildCancellation.Token; var sourcePath = SourcePath.Text;
        BuildButton.IsEnabled = RoadsButton.IsEnabled = BrowseButton.IsEnabled = false; CancelButton.Visibility = Visibility.Visible;
        try
        {
            var progress = new Progress<string>(text => StatusText.Text = text);
            buildTask = Task.Run(() => roadLayer ? RoadMapBuilder.Build(sourcePath, outputRoot, progress, token)
                : MapPackBuilder.Build(sourcePath, outputRoot, progress, token), token);
            var result = await buildTask;
            if (roadLayer) { LoadRoadReport(result); settings = settings with { ProfileId = CompressionProfile.Roads.Id }; RefreshChoices(); }
            else LoadReport(result);
            SaveSettings();
        }
        catch (OperationCanceledException) { StatusText.Text = "已取消制作，原图和已完成的地图包均保留。"; }
        catch (Exception error) { StatusText.Text = error.Message; }
        finally { buildTask = null; buildCancellation.Dispose(); buildCancellation = null; BuildButton.IsEnabled = RoadsButton.IsEnabled = BrowseButton.IsEnabled = true; CancelButton.Visibility = Visibility.Collapsed; }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => buildCancellation?.Cancel();
    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not CompressionProfile profile || profile.Id == "standalone") return;
        try
        {
            var roadLayer = profile.Id == CompressionProfile.Roads.Id;
            if (roadLayer ? roads is null : report is null) return;
            var result = roadLayer ? null : report!.Results.Single(r => r.Profile.Id == profile.Id);
            var package = new MapPackage(roadLayer ? SafePath(roadsDirectory!, roads!.PackageFile) : ResultPath(result!.File));
            if (package.Map.WorldToPixel != metadata?.WorldToPixel || package.Map.Width != metadata.Width || package.Map.Height != metadata.Height)
            { package.Dispose(); throw new InvalidDataException("显示地图与原始坐标不一致，请重新制作地图包。"); }
            var next = new MapTileCache(package); var old = cache; cache = next;
            MapSurface.Attach(next); overlay?.Map.Attach(next); old?.Dispose();
            if (old is null) { MapSurface.Fit(); overlay?.Map.Fit(); }
            SizeText.Text = roadLayer ? $"{MiB(roads!.PackageBytes)} · 透明背景 · 原图坐标" :
                $"{MiB(result!.Bytes)} · 比原图减少 {100d * (1 - (double)result.Bytes / report!.OriginalBytes):F1}%";
            var sampleId = (SampleBox.SelectedItem as QualitySample)?.Id;
            var samples = roadLayer ? roads!.Samples : report!.Samples;
            SampleBox.ItemsSource = samples; SampleBox.SelectedItem = samples.FirstOrDefault(s => s.Id == sampleId) ?? samples[0];
            RefreshComparison(); RefreshPosition(); if (!initializing) SaveSettings();
        }
        catch (Exception error) { StatusText.Text = error.Message; }
    }
    private async void Listen_Click(object sender, RoutedEventArgs e)
    {
        ListenButton.IsEnabled = false;
        try
        {
            if (hub is not null) { await StopTelemetryAsync(); return; }
            if (tracker is null || cache is null) throw new InvalidOperationException("请先载入地图包。");
            if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535) throw new InvalidOperationException("UDP 端口需要在 1–65535 之间。");
            var options = new TelemetryOptions("127.0.0.1", port, SubscriberCapacity: 2);
            var source = new UdpTelemetrySource(options);
            hub = new(source, options);
            subscription = await hub.SubscribeAsync("map-validation", CancellationToken.None);
            tracker.RestartStream(); PortBox.IsEnabled = false; ListenButton.Content = "停止接收"; timer.Start(); SaveSettings();
            StatusText.Text = $"正在接收 127.0.0.1:{port}。如同时运行 LazyForza，可将其原始遥测转发到此端口。";
        }
        catch (Exception error)
        {
            await StopTelemetryAsync();
            StatusText.Text = $"无法接收遥测：{error.Message}。端口被占用时，请改用空闲端口，并让游戏或 LazyForza 转发到该端口。";
        }
        finally { ListenButton.IsEnabled = true; }
    }
    private async Task StopTelemetryAsync()
    {
        timer.Stop();
        if (subscription is not null) await subscription.DisposeAsync(); subscription = null;
        if (hub is not null) await hub.DisposeAsync(); hub = null;
        ListenButton.Content = "接收遥测"; PortBox.IsEnabled = true;
        RefreshPosition(); TelemetryText.Text = "已停止接收；最后有效位置已保留。";
    }
    private void RefreshPosition()
    {
        if (tracker is null) return;
        var now = DateTimeOffset.UtcNow;
        // The subscription is bounded; rendering samples the latest frame instead of replaying a backlog.
        if (hub?.Latest is { } frame) tracker.Accept(frame, now);
        while (subscription?.Frames.TryRead(out _) == true) { }
        var p = tracker.Displayed;
        var stale = tracker.IsStale(now) || tracker.IsFrozen || hub is null;
        var status = p is null ? "等待有效驾驶坐标" : tracker.IsFrozen ? "位置已冻结" :
            hub is null ? "位置已保留 · 接收已停止" : stale ? $"位置已保留 · {Math.Max(0, (now - p.ReceivedAt).TotalSeconds):F0} 秒未更新" : "实时位置";
        if (p is not null && !p.InsideMap) status += " · 坐标在本地图范围外";
        if (hub?.Diagnostics.State == TelemetryStreamState.Faulted)
        {
            status = $"遥测接收失败：{hub.Diagnostics.LastError}";
            StatusText.Text = "停止接收后可修改 UDP 端口。端口被占用时，请使用空闲端口，并让游戏或 LazyForza 转发到该端口。";
        }
        if (p is not null && MapSurface.Marker is null)
        { MapSurface.FollowPosition = true; MapSurface.Viewport.SetZoom(.7); }
        if (p is not null && overlay is not null && overlay.Map.Marker is null) overlay.Map.Viewport.SetZoom(.7);
        MapSurface.Stale = stale; MapSurface.SetPosition(p?.Pixel);
        if (overlay is not null)
        {
            overlay.Map.Stale = stale; overlay.Map.SetPosition(p?.Pixel);
            overlay.SetStatus(p is null ? status : $"{status}   X {p.WorldX:F1}  Z {p.WorldZ:F1}");
        }
        TelemetryText.Text = status;
        if (p is not null) PositionText.Text = $"X {p.WorldX,10:F3}   Y {p.Elevation,8:F3}   Z {p.WorldZ,10:F3}   像素 ({p.Pixel.X:F2}, {p.Pixel.Y:F2})";
        if (cache?.Error is { } error) StatusText.Text = $"地图读取失败：{error}";
    }
    private void Overlay_Click(object sender, RoutedEventArgs e)
    {
        if (overlay is not null) { SaveSettings(); overlay.Close(); return; }
        if (cache is null) { StatusText.Text = "请先载入地图包。"; return; }
        overlay = new() { Opacity = OpacitySlider.Value };
        if (settings.OverlayWidth is >= 280 and <= 2000 && settings.OverlayHeight is >= 280 and <= 2000)
        { overlay.Width = settings.OverlayWidth; overlay.Height = settings.OverlayHeight; }
        var bounds = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (double.IsFinite(settings.OverlayLeft) && double.IsFinite(settings.OverlayTop) &&
            bounds.IntersectsWith(new Rect(settings.OverlayLeft, settings.OverlayTop, overlay.Width, overlay.Height)))
        { overlay.Left = settings.OverlayLeft; overlay.Top = settings.OverlayTop; }
        overlay.Map.Attach(cache); overlay.Map.Viewport.SetZoom(.7);
        ApplyOfficialTracks();
        ApplyRegions(); overlay.Map.RegionSelected += MapRegion_Selected;
        overlay.SetClickThrough(ThroughCheck.IsChecked == true);
        overlay.Closed += (_, _) => { overlay = null; OverlayButton.Content = "显示 Overlay"; };
        overlay.Show(); OverlayButton.Content = "隐藏 Overlay";
        if (tracker?.Displayed is null) overlay.Map.Fit();
        overlay.Map.FollowPosition = true; RefreshPosition();
    }
    private void Through_Changed(object sender, RoutedEventArgs e) => overlay?.SetClickThrough(ThroughCheck.IsChecked == true);
    private void Freeze_Changed(object sender, RoutedEventArgs e) { tracker?.Freeze(FreezeCheck.IsChecked == true); RefreshPosition(); }
    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (overlay is not null) overlay.Opacity = e.NewValue; }
    private void Points_Changed(object sender, RoutedEventArgs e)
    { if (MapSurface is not null) { MapSurface.ShowCalibrationPoints = PointsCheck.IsChecked == true; MapSurface.InvalidateVisual(); } }
    private void Fit_Click(object sender, RoutedEventArgs e) { MapSurface.Fit(); overlay?.Map.Fit(); }
    private void Follow_Click(object sender, RoutedEventArgs e)
    {
        MapSurface.FollowPosition = true; if (overlay is not null) overlay.Map.FollowPosition = true;
        MapSurface.Viewport.SetZoom(.7); overlay?.Map.Viewport.SetZoom(.7); RefreshPosition();
    }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) { MapSurface.Zoom(1 / 1.5); overlay?.Map.Zoom(1 / 1.5); }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) { MapSurface.Zoom(1.5); overlay?.Map.Zoom(1.5); }
    private void SavePoint_Click(object sender, RoutedEventArgs e)
    {
        if (tracker?.Displayed is not { } p || metadata is null) { StatusText.Text = "尚无可保存的车辆坐标。"; return; }
        try
        {
            Directory.CreateDirectory(outputRoot);
            var record = new { savedAt = DateTimeOffset.Now, metadata.Id, metadata.ImageSha256, position = p,
                frozen = tracker.IsFrozen, stale = tracker.IsStale(DateTimeOffset.UtcNow), gameComparison = (string?)null };
            File.AppendAllText(Path.Combine(outputRoot, "coordinate-checks.jsonl"), JsonSerializer.Serialize(record) + Environment.NewLine);
            StatusText.Text = "当前位置已保存到 coordinate-checks.jsonl。";
        }
        catch (IOException error) { StatusText.Text = error.Message; }
    }
    private void Sample_Changed(object sender, SelectionChangedEventArgs e) => RefreshComparison();
    private void RefreshComparison()
    {
        if (SampleBox.SelectedItem is not QualitySample sample || ProfileBox.SelectedItem is not CompressionProfile profile || cache is null) return;
        try
        {
            var roadLayer = profile.Id == CompressionProfile.Roads.Id;
            var original = File.ReadAllBytes(roadLayer ? SafePath(roadsDirectory!, sample.OriginalFile) : ResultPath(sample.OriginalFile));
            OriginalImage.Source = TileCodec.Decode(original, sample.Width, sample.Height);
            CompressedImage.Source = QualityComparison.Bitmap(QualityComparison.Pixels(cache.Package, sample), sample.Width, sample.Height);
            CompressedCaption.Text = profile.Name;
            if (roadLayer) MetricText.Text = "保留白色、橙色与青绿色道路线条，背景透明。两侧为同一原图位置，可放大检查道路、隧道和路口。";
            else
            {
                var metric = report!.Results.Single(r => r.Profile.Id == profile.Id).Samples.Single(m => m.SampleId == sample.Id);
                MetricText.Text = $"此处 PSNR {metric.PsnrDb:F2} dB · 平均像素误差 {metric.MeanAbsoluteError:F2}/255 · 白色道路像素误差 {metric.WhiteRoadError:F2}/255。画面同步滚动，可放大检查道路边缘。";
            }
            UpdateMagnification();
        }
        catch (Exception error) { StatusText.Text = error.Message; }
    }
    private void Magnification_Changed(object sender, SelectionChangedEventArgs e) { if (OriginalImage is not null) UpdateMagnification(); }
    private void UpdateMagnification()
    {
        if (SampleBox.SelectedItem is not QualitySample sample || MagnificationBox.SelectedItem is not ComboBoxItem item) return;
        var factor = double.Parse((string)item.Tag, CultureInfo.InvariantCulture);
        var dpi = VisualTreeHelper.GetDpi(this);
        OriginalImage.Width = CompressedImage.Width = sample.Width * factor / dpi.DpiScaleX;
        OriginalImage.Height = CompressedImage.Height = sample.Height * factor / dpi.DpiScaleY;
    }
    private void Comparison_Scroll(object sender, ScrollChangedEventArgs e)
    {
        if (syncingScroll || OriginalScroll is null || CompressedScroll is null) return;
        syncingScroll = true;
        var other = ReferenceEquals(sender, OriginalScroll) ? CompressedScroll : OriginalScroll;
        other.ScrollToHorizontalOffset(e.HorizontalOffset); other.ScrollToVerticalOffset(e.VerticalOffset);
        syncingScroll = false;
    }
    private static string MiB(long bytes) => $"{bytes / 1048576d:F2} MiB";
    private static string? FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "LazyForza.sln"))) return dir.FullName;
        return null;
    }
    private ToolSettings ReadSettings()
    {
        try { return File.Exists(settingsPath) ? JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(settingsPath), MapPackage.JsonOptions) ?? new() : new(); }
        catch (Exception error) when (error is IOException or JsonException) { return new(); }
    }
    private void SaveSettings()
    {
        if (offlinePreview) return;
        settings = settings with { SourceMetadata = SourcePath.Text, Port = int.TryParse(PortBox.Text, out var port) ? port : 2299,
            ProfileId = (ProfileBox.SelectedItem as CompressionProfile)?.Id ?? "webp-85",
            ShowOfficialTracks = OfficialTracksCheck.IsChecked == true,
            OfficialTrackId = TrackBox.SelectedItem is TrackChoice trackChoice ? trackChoice.Id : settings.OfficialTrackId,
            ShowRegions = RegionsCheck.IsChecked == true,
            RegionId = RegionBox.SelectedItem is RegionChoice regionChoice ? regionChoice.Id : settings.RegionId,
            OverlayLeft = overlay?.Left ?? settings.OverlayLeft, OverlayTop = overlay?.Top ?? settings.OverlayTop,
            OverlayWidth = overlay?.Width ?? settings.OverlayWidth, OverlayHeight = overlay?.Height ?? settings.OverlayHeight };
        try
        {
            Directory.CreateDirectory(outputRoot); var temp = settingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, MapPackage.JsonOptions)); File.Move(temp, settingsPath, true);
        }
        catch (IOException error) { StatusText.Text = $"设置未保存：{error.Message}"; }
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closed) return; e.Cancel = true; if (closing) return; closing = true;
        SaveSettings(); timer.Stop(); buildCancellation?.Cancel();
        if (buildTask is not null) { try { await buildTask; } catch (Exception) { /* The active build reports its own error and removes its staging directory. */ } }
        await StopTelemetryAsync(); overlay?.Close(); MapSurface.Attach(null); cache?.Dispose(); closed = true; Close();
    }
    public async Task SnapshotAsync(string path, bool roadLayer = false, bool officialTracks = false, bool regionLayer = false)
    {
        initializing = true; // Offline snapshots must not change the user's selected map or persisted settings.
        if (roadLayer) ProfileBox.SelectedItem = ProfileBox.Items.Cast<CompressionProfile>().First(p => p.Id == CompressionProfile.Roads.Id);
        OfficialTracksCheck.IsChecked = officialTracks;
        if (officialTracks) { await UpdateOfficialTracksAsync(); TrackBox.SelectedIndex = 0; }
        RegionsCheck.IsChecked = regionLayer; UpdateRegions();
        if (regionLayer) RegionBox.SelectedIndex = 0;
        Root.Measure(new(1240, 840)); Root.Arrange(new(0, 0, 1240, 840)); Root.UpdateLayout();
        MapSurface.Fit(); MapSurface.ShowCalibrationPoints = !officialTracks && !regionLayer;
        if (metadata?.CheckPoints.FirstOrDefault() is { } point) MapSurface.SetPosition(point.MeasuredPixel);
        TelemetryText.Text = "标定点预览 · 非实时遥测";
        var bitmap = new RenderTargetBitmap(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
        for (var i = 0; i < 100 && cache is not null && cache.DecodedBytes == 0; i++) await Task.Delay(50);
        await Task.Delay(500);
        Root.UpdateLayout(); bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
        SaveSnapshot(path, bitmap);
        Tabs.SelectedIndex = 1; SampleBox.SelectedIndex = Math.Max(0, SampleBox.Items.Count - 1);
        Root.UpdateLayout(); bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
        SaveSnapshot(Path.ChangeExtension(path, "comparison.png"), bitmap);
        Tabs.SelectedIndex = 0; Root.Measure(new(900, 660)); Root.Arrange(new(0, 0, 900, 660)); Root.UpdateLayout(); MapSurface.Fit();
        bitmap = new(900, 660, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
        await Task.Delay(300); Root.UpdateLayout(); bitmap = new(900, 660, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
        SaveSnapshot(Path.ChangeExtension(path, "compact.png"), bitmap);
        if (regionLayer && regions is not null)
        {
            Root.Measure(new(1240, 840)); Root.Arrange(new(0, 0, 1240, 840)); Root.UpdateLayout();
            RegionBox.SelectedItem = RegionBox.Items.Cast<RegionChoice>().Single(c => c.Id == "tokyo-city"); MapSurface.FitRegions();
            bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
            await Task.Delay(500); Root.UpdateLayout(); bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
            SaveSnapshot(Path.ChangeExtension(path, "region.png"), bitmap);
        }
        if (officialTracks && officialRoutes is not null)
        {
            Root.Measure(new(1240, 840)); Root.Arrange(new(0, 0, 1240, 840)); Root.UpdateLayout();
            var route = officialRoutes.Routes.FirstOrDefault(r => r.Name == "江户环道赛") ?? officialRoutes.Routes[0];
            TrackBox.SelectedItem = TrackBox.Items.Cast<TrackChoice>().Single(c => c.Id == route.Id); MapSurface.FitRoutes();
            bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
            await Task.Delay(700); Root.UpdateLayout(); bitmap = new(1240, 840, 96, 96, PixelFormats.Pbgra32); bitmap.Render(Root);
            SaveSnapshot(Path.ChangeExtension(path, "track.png"), bitmap);
        }
        if (cache is not null && metadata?.CheckPoints.FirstOrDefault() is { } marker)
        {
            var preview = new MapOverlayWindow(); preview.Map.Attach(cache); preview.Map.Viewport.SetZoom(1);
            preview.Map.SetPosition(marker.MeasuredPixel); preview.SetStatus("标定点预览 · 非实时遥测");
            if (officialTracks && officialRoutes is not null)
            {
                preview.Map.SetRouteLayer(officialRoutes);
                preview.Map.SelectRoute((TrackBox.SelectedItem as TrackChoice)?.Id);
                preview.Map.SetPosition(null); preview.SetStatus("PG 赛道覆盖预览 · 非实时遥测");
            }
            if (regionLayer && regions is not null)
            {
                preview.Map.SetRegionLayer(regions); preview.Map.SelectRegion("tokyo-city");
                preview.SetStatus("区域边界预览 · 非实时遥测");
            }
            var content = (FrameworkElement)preview.Content; content.Measure(new(600, 600)); content.Arrange(new(0, 0, 600, 600)); content.UpdateLayout();
            if (officialTracks) preview.Map.FitRoutes();
            if (regionLayer) preview.Map.FitRegions();
            bitmap = new(600, 600, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
            await Task.Delay(500); content.UpdateLayout(); bitmap = new(600, 600, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
            SaveSnapshot(Path.ChangeExtension(path, "overlay.png"), bitmap); preview.Map.Attach(null); preview.Close();
        }
    }
    private static void SaveSnapshot(string path, BitmapSource bitmap)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
    public void ReleasePreview() { MapSurface.Attach(null); cache?.Dispose(); }
    private sealed record ToolSettings(string? SourceMetadata = null, int Port = 2299, string ProfileId = "webp-85",
        double OverlayLeft = -100000, double OverlayTop = -100000, double OverlayWidth = 600, double OverlayHeight = 600,
        bool ShowOfficialTracks = false, Guid? OfficialTrackId = null, bool ShowRegions = true, string? RegionId = null);
}
