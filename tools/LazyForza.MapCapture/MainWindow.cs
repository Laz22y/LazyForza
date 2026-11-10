using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using OpenCvSharp;
using WpfPoint = System.Windows.Point;

namespace LazyForza.MapCapture;

public sealed partial class MainWindow : System.Windows.Window
{
    private CaptureProfile profile = new();
    private readonly TextBox mapId = new() { Text = "fh6-japan", Width = 170 };
    private readonly TextBox mapName = new() { Text = "日本", Width = 140 };
    private readonly TextBox season = new() { Text = "春季", Width = 85 };
    private readonly TextBox telemetryPort = new() { Text = "5301", Width = 75 };
    private readonly TextBox output = new() { MinWidth = 120 };
    private readonly TextBlock status = new() { Text = "准备就绪", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock instruction = new() { Text = "进入离线地图并关闭所有图标，再点“登记 / 补充总览”。登记期间保持地图倍率。", TextWrapping = TextWrapping.Wrap };
    private readonly Canvas canvas = new() { Width = 3840, Height = 2160, Background = Brushes.Black };
    private readonly Image image = new() { Width = 3840, Height = 2160 };
    private readonly ZoomablePreview preview;
    private readonly TextBlock zoomLabel = new() { MinWidth = 56, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly List<Button> actions = [];
    private readonly Rectangle selection = new() { Stroke = Brushes.Orange, StrokeThickness = 6, Fill = new SolidColorBrush(Color.FromArgb(25, 255, 180, 0)), IsHitTestVisible = false };
    private readonly Rectangle cropOutline = new() { Stroke = Brushes.Cyan, StrokeThickness = 5, IsHitTestVisible = false };
    private readonly Rectangle arrowOutline = new() { Stroke = Brushes.Orange, StrokeThickness = 5, IsHitTestVisible = false };
    private readonly DispatcherTimer stopTimer;
    private Mat? setup, dialogImage, travelTemplate;
    private Mat? displayedImage;
    private PixelRect? arrow;
    private string selectionMode = "arrow";
    private WpfPoint? dragStart;
    private CancellationTokenSource? cancellation;
    private bool busy;

    public MainWindow()
    {
        Title = "FH6 地图采集"; Width = 1180; Height = 880; MinWidth = 960; MinHeight = 720;
        Style = (Style)FindResource(typeof(System.Windows.Window));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        output.Text = System.IO.Path.Combine(FindRoot(), "artifacts", "map-capture");
        var root = new DockPanel { Margin = new Thickness(22) }; Content = root;
        var title = new StackPanel(); DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);
        title.Children.Add(new TextBlock { Text = "地图采集", FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        title.Children.Add(new TextBlock { Text = "登记总览 → 确认范围 → 定位高清画面 → 自动采集", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 14) });
        var work = new DockPanel();
        var header = new StackPanel();
        var settings = new ScrollViewer { Content = header, Width = 308, Margin = new Thickness(0, 0, 18, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(settings, Dock.Left); work.Children.Add(settings);
        var fields = new WrapPanel(); header.Children.Add(fields);
        AddField(fields, "地图 ID", mapId); AddField(fields, "名称", mapName); AddField(fields, "季节", season);
        fields.Children.Add(Button("载入配置", LoadProfile)); fields.Children.Add(Button("保存配置", SaveProfile));
        var telemetryFields = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; header.Children.Add(telemetryFields);
        AddField(telemetryFields, "UDP 端口", telemetryPort);
        header.Children.Add(new TextBlock { Text = "游戏 Data Out：127.0.0.1，端口与此处一致。", TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 6, 0, 0) });
        var paths = new DockPanel { Margin = new Thickness(0, 8, 0, 8) }; header.Children.Add(paths);
        var choose = Button("输出目录", () => { var picker = new OpenFolderDialog(); if (picker.ShowDialog(this) == true) output.Text = picker.FolderName; });
        DockPanel.SetDock(choose, Dock.Right); paths.Children.Add(choose); paths.Children.Add(output);
        AddOverviewTools(header);
        header.Children.Add(new TextBlock { Text = "2  定位高清画面", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
        var toolbar = new WrapPanel(); header.Children.Add(toolbar);
        toolbar.Children.Add(Button("读取当前画面", () => _ = ReadMapAsync()));
        toolbar.Children.Add(Button("标记车辆箭头", () => SelectMode("arrow", "点击车辆箭头中间，也可粗略框选。")));
        toolbar.Children.Add(Button("自动定位高清图", () => _ = LocateOverviewAsync()));
        toolbar.Children.Add(Button("地标定位", LocateByLandmarks));
        toolbar.Children.Add(Button("调整采集区域", () => SelectMode("crop", "框选纯地图区域，排除顶部状态、底部提示及右侧鼠标和光圈。")));
        toolbar.Children.Add(Button("校准快速移动", () => _ = CalibrateTravelAsync()));
        instruction.Margin = new Thickness(0, 0, 0, 10);
        preview = new ZoomablePreview(canvas);
        var picture = new DockPanel(); work.Children.Add(picture);
        DockPanel.SetDock(instruction, Dock.Top); picture.Children.Add(instruction);
        gapTools.Children.Add(Button("框选排除不需要的红区", () => ShowSessionGaps(exclude: true)));
        gapTools.Children.Add(Button("撤销范围排除", RestoreGapExclusions));
        DockPanel.SetDock(gapTools, Dock.Bottom); picture.Children.Add(gapTools);
        var zoomTools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; DockPanel.SetDock(zoomTools, Dock.Top); picture.Children.Add(zoomTools);
        zoomTools.Children.Add(Button("−", () => preview.SetZoom(preview.Scale / 1.25)));
        zoomTools.Children.Add(zoomLabel);
        zoomTools.Children.Add(Button("+", () => preview.SetZoom(preview.Scale * 1.25)));
        zoomTools.Children.Add(Button("适应窗口", preview.FitImage));
        zoomTools.Children.Add(Button("100%", () => preview.SetZoom(1)));
        zoomTools.Children.Add(new TextBlock { Text = "滚轮缩放 · 右键拖动", Foreground = (Brush)FindResource("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        preview.ZoomChanged += scale =>
        {
            zoomLabel.Text = $"{scale:P0}";
            selection.StrokeThickness = cropOutline.StrokeThickness = arrowOutline.StrokeThickness = 1.5 / scale;
            foreach (var overlay in guideOverlays) overlay.StrokeThickness = 1.5 / scale;
        };

        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        var commands = new WrapPanel { Margin = new Thickness(0, 12, 0, 8) }; bottom.Children.Add(commands);
        var start = Button("开始高清采集", () => _ = StartAsync()); start.Style = (Style)FindResource("PrimaryActionButton"); commands.Children.Add(start);
        var stop = new Button { Content = "停止 · F8" }; stop.Click += (_, _) => cancellation?.Cancel(); commands.Children.Add(stop);
        commands.Children.Add(Button("重新拼接", () => _ = RecoverAsync(false)));
        commands.Children.Add(Button("继续 / 补拍", () => _ = ResumeSurveyUiAsync()));
        commands.Children.Add(Button("载入任务", LoadSurveyTask));
        commands.Children.Add(Button("查看缺口", () => ShowSessionGaps()));
        commands.Children.Add(Button("校验并清理原图", () => _ = RecoverAsync(true)));
        bottom.Children.Add(status);
        bottom.Children.Add(new TextBlock { Text = "采集使用 SDR 和英文输入。运行期间保持游戏前台；停止后保留已采集数据。", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 6, 0, 0) });
        picture.Children.Add(preview); root.Children.Add(work);
        canvas.Children.Add(image); canvas.Children.Add(cropOutline); canvas.Children.Add(arrowOutline); canvas.Children.Add(selection);
        selection.Visibility = Visibility.Collapsed; arrowOutline.Visibility = Visibility.Collapsed; cropOutline.Visibility = Visibility.Collapsed;
        canvas.MouseLeftButtonDown += BeginSelection; canvas.MouseMove += MoveSelection; canvas.MouseLeftButtonUp += EndSelection;
        canvas.LostMouseCapture += (_, _) => { dragStart = null; selection.Visibility = Visibility.Collapsed; };
        stopTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        stopTimer.Tick += (_, _) => { if (busy && NativeGame.StopRequested) cancellation?.Cancel(); }; stopTimer.Start();
        Closing += (_, e) => { if (busy) { e.Cancel = true; cancellation?.Cancel(); status.Text = "正在停止并保留数据…"; } };
        Closed += (_, _) => { stopTimer.Stop(); setup?.Dispose(); dialogImage?.Dispose(); travelTemplate?.Dispose(); cancellation?.Dispose(); overview?.Dispose(); gapImage?.Dispose(); };
    }

    private Button Button(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => { try { action(); } catch (Exception error) { status.Text = error.Message; } };
        actions.Add(button); return button;
    }
    private static void AddField(Panel panel, string label, TextBox box)
    {
        var field = new StackPanel { Margin = new Thickness(0, 0, 12, 8) };
        field.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
        field.Children.Add(box); panel.Children.Add(field);
    }
    private void SelectMode(string mode, string text)
    {
        if (setup is null) throw new InvalidOperationException("请先读取地图。");
        selectionMode = mode; instruction.Text = text; ShowImage(setup);
    }
    private void SetBusy(bool value)
    {
        busy = value; foreach (var button in actions) button.IsEnabled = !value;
        preview.AllowInteraction = !value;
        if (value) preview.EndPan();
        mapId.IsEnabled = mapName.IsEnabled = season.IsEnabled = output.IsEnabled = telemetryPort.IsEnabled = !value;
        if (value) { cancellation?.Dispose(); cancellation = new(); }
    }
    private void Report(string text) => Dispatcher.BeginInvoke(() => status.Text = text);
    private void RevealAction(string text) => actions.FirstOrDefault(b => Equals(b.Content, text))?.BringIntoView();

    private async Task ReadMapAsync()
    {
        SetBusy(true);
        try
        {
            WindowState = WindowState.Minimized;
            await Task.Delay(500, cancellation!.Token);
            using var game = new NativeGame(); game.Activate();
            await game.DelayAsync(600, cancellation!.Token); await game.ParkCursorAsync(cancellation.Token);
            await game.DelayAsync(800, cancellation.Token);
            var captured = game.Capture(cancellation.Token);
            var sx = captured.Width / (double)profile.Width; var sy = captured.Height / (double)profile.Height;
            static PixelRect Scale(PixelRect r, double sx, double sy) => new((int)(r.X * sx), (int)(r.Y * sy), (int)(r.Width * sx), (int)(r.Height * sy));
            if (sx != 1 || sy != 1) { travelTemplate?.Dispose(); travelTemplate = null; }
            profile = profile with { Width = captured.Width, Height = captured.Height, Crop = Scale(profile.Crop, sx, sy), MapGuard = Scale(profile.MapGuard, sx, sy) };
            profile.Validate(); setup?.Dispose(); setup = captured; arrow = null;
            overviewLocation = null;
            selectionMode = "arrow"; ShowImage(setup);
            instruction.Text = "点击车辆箭头中间；青色框内为有效地图区域。";
            status.Text = $"原生截图：{captured.Width} × {captured.Height}";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { WindowState = WindowState.Normal; Activate(); SetBusy(false); }
    }

    private async Task CalibrateTravelAsync()
    {
        if (setup is null) { status.Text = "请先读取地图。"; return; }
        SetBusy(true);
        try
        {
            WindowState = WindowState.Minimized;
            await Task.Delay(500, cancellation!.Token);
            using var game = new NativeGame(); game.Activate(); await game.DelayAsync(500, cancellation!.Token);
            using (var before = game.Capture(cancellation.Token))
            using (var expected = new Mat(setup, profile.MapGuard.Cv))
                if (!Vision.MatchesAt(before, profile.MapGuard, expected)) throw new InvalidDataException("请返回地图后再校准。");
            game.MoveCursor(profile.Crop.X + profile.Crop.Width * 3 / 4, profile.Crop.Y + profile.Crop.Height / 2, cancellation.Token);
            await game.DelayAsync(250, cancellation.Token); await game.HoldAsync(profile.FastTravel, 120, cancellation.Token);
            await game.DelayAsync(900, cancellation.Token);
            dialogImage?.Dispose(); dialogImage = game.Capture(cancellation.Token);
            using (var expected = new Mat(setup, profile.MapGuard.Cv))
                if (Vision.MatchesAt(dialogImage, profile.MapGuard, expected)) throw new InvalidDataException("没有打开快速移动确认窗口。请确认已解锁快速移动。");
            // Calibration only opens/cancels the dialog; it never confirms a travel.
            await game.HoldAsync("Escape", 120, cancellation.Token); await game.ParkCursorAsync(cancellation.Token);
            selectionMode = "travel"; ShowImage(dialogImage);
            instruction.Text = "框选“确认快速移动”的按钮，包含按钮文字及边框。此次校准已取消移动。";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { WindowState = WindowState.Normal; Activate(); SetBusy(false); }
    }

    private async Task StartAsync()
    {
        if (overview is null || !overview.Record.Confirmed || overviewLocation is null)
        { status.Text = "请先确认总览范围，再定位当前高清画面。"; return; }
        if (setup is null || arrow is null)
        { status.Text = "请读取当前地图并点击车辆箭头。"; RevealAction("读取当前画面"); return; }
        if (travelTemplate is null)
        { status.Text = "请先校准快速移动确认按钮。"; RevealAction("校准快速移动"); return; }
        SetBusy(true); CaptureSession? session = null;
        try
        {
            profile = CurrentProfile().WithSafeCaptureArea(arrow); profile.Validate();
            if (overview.Record.MapId != profile.MapId) throw new InvalidDataException("请载入当前地图的总览。");
            using (var selected = new Mat(setup, arrow.Cv))
            using (var marker = new PlayerMarker(selected)) marker.Locate(setup, profile.Crop, cancellation!.Token);
            var area = Vision.PlayerExclusion(arrow, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y);
            area.Validate(profile.Crop.Width, profile.Crop.Height);
            var plan = SurveyPlan.Create(overview.Record.RequiredRegions, overviewLocation, profile, rectangularOutput: true);
            SaveProfileCore(); session = CaptureSession.Create(output.Text, profile, plan);
            SaveSurveyImages(session); lastSessionPath = session.DirectoryPath;
            await using var telemetry = await CalibrationTelemetry.StartAsync(profile, cancellation!.Token);
            WindowState = WindowState.Minimized;
            await Task.Delay(500, cancellation!.Token);
            using var game = new NativeGame(); game.Activate();
            using var guard = new Mat(setup, profile.MapGuard.Cv);
            using var engine = new CaptureEngine(game, session, setup, arrow, guard, travelTemplate, Report, telemetry);
            await Task.Run(() => engine.RunAsync(cancellation!.Token));
            status.Text = $"完成：{System.IO.Path.Combine(session.DirectoryPath, "map.png")}\n标定最大误差 {session.Manifest.WorldCalibration?.MaximumErrorPixels:F1} 像素";
        }
        catch (Exception error)
        {
            status.Text = $"{error.Message}{(session is null ? "" : $"\n采集目录：{session.DirectoryPath}")}";
            if (error is SurveyPendingException && session is not null) ShowSessionGaps(session);
        }
        finally { WindowState = WindowState.Normal; Activate(); SetBusy(false); }
    }

    private async Task RecoverAsync(bool cleanup)
    {
        var picker = new OpenFolderDialog { Title = "选择本工具创建的采集目录" };
        if (picker.ShowDialog(this) != true) return;
        SetBusy(true);
        try
        {
            var session = CaptureSession.Open(picker.FolderName);
            await Task.Run(() => { if (cleanup) session.CleanupRaw(cancellation!.Token); else Mosaic.Build(session, Report, cancellation!.Token); });
            status.Text = "处理完成。";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { SetBusy(false); }
    }

    private async Task ResumeCalibrationAsync()
    {
        if (setup is null || arrow is null || travelTemplate is null) { status.Text = "请载入原地图配置，读取地图并标记当前车辆箭头。"; return; }
        var picker = new OpenFolderDialog { Title = "选择需要继续标定的采集目录" };
        if (picker.ShowDialog(this) != true) return;
        SetBusy(true);
        try
        {
            profile = CurrentProfile(); profile.Validate();
            var session = CaptureSession.Open(picker.FolderName); var saved = session.Manifest.Profile;
            if (saved.MapId != profile.MapId || saved.Width != profile.Width || saved.Height != profile.Height || saved.Crop != profile.Crop || saved.MapGuard != profile.MapGuard)
                throw new InvalidDataException("当前配置与原任务不同，请载入原任务的地图配置。");
            session.Manifest.Profile = saved with { TelemetryPort = profile.TelemetryPort };
            await using var telemetry = await CalibrationTelemetry.StartAsync(session.Manifest.Profile, cancellation!.Token);
            WindowState = WindowState.Minimized;
            await Task.Delay(500, cancellation!.Token);
            using var game = new NativeGame(); game.Activate(); using var guard = new Mat(setup, saved.MapGuard.Cv);
            using var engine = new CaptureEngine(game, session, setup, arrow, guard, travelTemplate, Report, telemetry);
            await Task.Run(() => engine.ContinueCalibrationAsync(cancellation.Token));
            status.Text = $"完成：{session.DirectoryPath}\n标定最大误差 {session.Manifest.WorldCalibration?.MaximumErrorPixels:F1} 像素";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { WindowState = WindowState.Normal; Activate(); SetBusy(false); }
    }

    private CaptureProfile CurrentProfile()
    {
        if (!int.TryParse(telemetryPort.Text.Trim(), out var port)) throw new InvalidDataException("请输入有效的 UDP 端口。");
        return profile with { MapId = mapId.Text.Trim(), MapName = mapName.Text.Trim(), Season = season.Text.Trim(), TelemetryPort = port, CalibrateCoordinates = true };
    }
    private void SaveProfile() { profile = CurrentProfile(); profile.Validate(); SaveProfileCore(); status.Text = "配置已保存。"; }
    private void SaveProfileCore()
    {
        var directory = System.IO.Path.GetFullPath(System.IO.Path.Combine(output.Text, "profiles")); CaptureSession.RejectLinks(directory); Directory.CreateDirectory(directory);
        CaptureSession.WriteJson(System.IO.Path.Combine(directory, profile.MapId + ".json"), profile);
        if (travelTemplate is not null)
        {
            var path = System.IO.Path.Combine(directory, profile.MapId + ".travel.png"); CaptureSession.RejectLinks(path);
            Cv2.ImWrite(path, travelTemplate);
        }
    }
    private void LoadProfile()
    {
        var picker = new OpenFileDialog { Filter = "地图配置|*.json" }; if (picker.ShowDialog(this) != true) return;
        var loaded = JsonSerializer.Deserialize<CaptureProfile>(File.ReadAllText(picker.FileName), CaptureJson.Options) ?? throw new InvalidDataException("配置为空。"); loaded.Validate();
        profile = loaded; mapId.Text = loaded.MapId; mapName.Text = loaded.MapName; season.Text = loaded.Season;
        telemetryPort.Text = loaded.TelemetryPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        setup?.Dispose(); setup = null; arrow = null; image.Source = null; travelTemplate?.Dispose(); travelTemplate = null;
        displayedImage = null; preview.FitImage();
        cropOutline.Visibility = arrowOutline.Visibility = Visibility.Collapsed;
        var path = System.IO.Path.ChangeExtension(picker.FileName, ".travel.png");
        if (File.Exists(path)) { travelTemplate = Cv2.ImRead(path, ImreadModes.Unchanged); if (travelTemplate.Empty()) throw new InvalidDataException("快速移动模板无法读取。"); }
        overviewLocation = null;
        var overviewPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(picker.FileName)!, loaded.MapId + ".overview.json");
        overview?.Dispose(); overview = null;
        if (File.Exists(overviewPath)) overview = OverviewAtlas.Open(overviewPath);
        status.Text = "配置已载入，请读取当前地图。";
    }

    private void ShowImage(Mat source)
    {
        var bytes = new byte[checked(source.Width * source.Height * 4)]; Marshal.Copy(source.Data, bytes, 0, bytes.Length);
        var bitmap = BitmapSource.Create(source.Width, source.Height, 96, 96, PixelFormats.Bgra32, null, bytes, source.Width * 4); bitmap.Freeze();
        var changedImage = !ReferenceEquals(displayedImage, source);
        canvas.Width = image.Width = source.Width; canvas.Height = image.Height = source.Height; image.Source = bitmap;
        displayedImage = source; if (changedImage) preview.ResetImage();
        ClearGuideOverlays();
        gapTools.Visibility = selectionMode is "gaps" or "gaps-exclude" ? Visibility.Visible : Visibility.Collapsed;
        var mapView = selectionMode is not ("overview" or "overview-exclude" or "overview-include" or "gaps" or "gaps-exclude" or "travel");
        if (mapView) Draw(cropOutline, profile.WithSafeCaptureArea(arrow).Crop);
        cropOutline.Visibility = mapView ? Visibility.Visible : Visibility.Collapsed;
        arrowOutline.Visibility = arrow is null || !mapView ? Visibility.Collapsed : Visibility.Visible;
        if (arrow is not null) Draw(arrowOutline, arrow);
    }
    private static void Draw(Rectangle rectangle, PixelRect region)
    { Canvas.SetLeft(rectangle, region.X); Canvas.SetTop(rectangle, region.Y); rectangle.Width = region.Width; rectangle.Height = region.Height; }
    private void BeginSelection(object sender, MouseButtonEventArgs e)
    {
        if (busy || displayedImage is null || selectionMode is "gaps" or "overview" || preview.IsPanning) return;
        var point = e.GetPosition(canvas);
        if (point.X < 0 || point.Y < 0 || point.X >= canvas.Width || point.Y >= canvas.Height) return;
        dragStart = point; Draw(selection, SelectionRect(point, point)); selection.Visibility = Visibility.Visible; canvas.CaptureMouse();
    }
    private void MoveSelection(object sender, MouseEventArgs e)
    {
        if (dragStart is not { } start) return;
        Draw(selection, SelectionRect(start, e.GetPosition(canvas)));
    }
    private PixelRect SelectionRect(WpfPoint start, WpfPoint end)
    {
        var left = Math.Clamp((int)Math.Floor(Math.Min(start.X, end.X)), 0, (int)canvas.Width - 1);
        var top = Math.Clamp((int)Math.Floor(Math.Min(start.Y, end.Y)), 0, (int)canvas.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(Math.Max(start.X, end.X)), left + 1, (int)canvas.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(Math.Max(start.Y, end.Y)), top + 1, (int)canvas.Height);
        return new(left, top, right - left, bottom - top);
    }
    private void EndSelection(object sender, MouseButtonEventArgs e)
    {
        if (dragStart is not { } start) return;
        var rect = SelectionRect(start, e.GetPosition(canvas)); dragStart = null; canvas.ReleaseMouseCapture(); selection.Visibility = Visibility.Collapsed;
        try
        {
            if (selectionMode == "gaps-exclude") { ExcludeSelectedGaps(rect); return; }
            if (selectionMode is "overview-exclude" or "overview-include")
            {
                overview!.Select(rect, selectionMode == "overview-include"); overviewLocation = null; ShowOverview(); return;
            }
            if (selectionMode == "crop") { var updated = profile with { Crop = rect }; updated.Validate(); profile = updated; overviewLocation = null; }
            else if (selectionMode == "travel")
            {
                if (dialogImage is null || rect.Width < 80 || rect.Height < 25) throw new InvalidDataException("请包含整个确认按钮。");
                using var part = new Mat(dialogImage, rect.Cv); using var gray = Vision.Gray(part);
                Cv2.MeanStdDev(gray, out _, out var deviation);
                if (deviation.Val0 < 15) throw new InvalidDataException("选区缺少按钮文字，请重新选择。");
                travelTemplate?.Dispose(); travelTemplate = part.Clone(); selectionMode = "arrow";
                status.Text = "快速移动确认已校准。";
            }
            else
            {
                if (rect.Width < 20 && rect.Height < 20) rect = PlayerMarker.SelectNear(setup!, (int)start.X, (int)start.Y);
                using var selected = new Mat(setup!, rect.Cv); using var marker = new PlayerMarker(selected);
                var found = marker.Locate(setup!, rect, default);
                rect = PlayerMarker.SelectNear(setup!, (int)found.X, (int)found.Y);
                profile.WithSafeCaptureArea(rect);
                arrow = rect; overviewLocation = null; status.Text = "车辆箭头已标记。";
            }
            if (setup is not null) ShowImage(setup);
            instruction.Text = "低倍率画面用于登记总览；高清画面定位后即可开始采集。";
            if (recordAfterArrow && arrow is not null) { recordAfterArrow = false; _ = RecordOverviewAsync(); }
        }
        catch (Exception error) { status.Text = error.Message; }
    }
    private static string FindRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(System.IO.Path.Combine(current.FullName, "global.json"))) return current.FullName;
        return AppContext.BaseDirectory;
    }
}
