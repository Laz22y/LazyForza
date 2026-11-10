using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed partial class MainWindow
{
    private OverviewAtlas? overview;
    private GuideLocation? overviewLocation;
    private bool recordAfterArrow;
    private string? lastSessionPath;
    private Mat? gapImage;
    private readonly WrapPanel gapTools = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<Rectangle> guideOverlays = [];

    private void AddOverviewTools(Panel header)
    {
        header.Children.Add(new TextBlock { Text = "1  登记并确认范围", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });
        var row = new WrapPanel(); header.Children.Add(row);
        row.Children.Add(Button("登记 / 补充总览", () => _ = RecordOverviewAsync()));
        row.Children.Add(Button("载入总览", LoadOverview));
        row.Children.Add(Button("查看总览", () => ShowOverview()));
        row.Children.Add(Button("确认范围", ConfirmOverview));
    }

    private async Task RecordOverviewAsync()
    {
        if (setup is null || arrow is null)
        {
            await ReadMapAsync();
            if (setup is null) return;
            recordAfterArrow = true;
            instruction.Text = "点一下车辆箭头开始登记。保持地图倍率，正常移动地图即可；画面上会显示进度。F8 结束登记。";
            return;
        }
        SetBusy(true); string? problem = null;
        try
        {
            profile = CurrentProfile().WithSafeCaptureArea(arrow); profile.Validate();
            SaveProfileCore();
            if (overview is not null && overview.Record.MapId != profile.MapId) { overview.Dispose(); overview = null; }
            overview ??= new(profile.MapId, Math.Min(1, 1280d / profile.Width));
            overviewLocation = null;
            WindowState = WindowState.Minimized; await Task.Delay(500, cancellation!.Token);
            using var game = new NativeGame(); game.Activate();
            var destination = output.Text;
            var notice = new OverviewProgressWindow();
            try
            {
                notice.ShowOutsideMap(game, profile);
                await Task.Run(() => OverviewCapture.RunAsync(game, profile, setup, arrow, overview, destination,
                    progress => Dispatcher.BeginInvoke(() => notice.Update(progress)), cancellation.Token));
            }
            finally { notice.Close(); }
        }
        catch (OperationCanceledException) { }
        catch (CaptureStoppedException error) { if (!NativeGame.StopRequested) problem = error.Message; }
        catch (Exception error) { problem = error.Message; }
        finally
        {
            WindowState = WindowState.Normal; Activate(); SetBusy(false);
            if (overview is not null && !overview.Image.Empty())
            {
                try { ShowOverview(); }
                catch (Exception error) { problem = error.Message; }
            }
            status.Text = problem ?? (overview?.HasExpandedCoverage == true
                ? "登记已保留。确认绿色矩形覆盖需要的地图范围后，可开始高清采集。"
                : "目前只登记到起始画面。请继续登记，画面上会显示已记录数量和范围。");
        }
    }

    private void LoadOverview()
    {
        var picker = new OpenFileDialog { Filter = "地图总览|*.overview.json" };
        if (picker.ShowDialog(this) != true) return;
        var loaded = OverviewAtlas.Open(picker.FileName);
        if (loaded.Record.MapId != mapId.Text.Trim()) { loaded.Dispose(); throw new InvalidDataException("该总览属于其他地图，请先载入对应地图配置。"); }
        overview?.Dispose(); overview = loaded; overviewLocation = null; ShowOverview();
    }

    private void ConfirmOverview()
    {
        if (overview is null) throw new InvalidOperationException("请先登记或载入总览。");
        overview.RequireRectangle(); overview.Confirm(); overview.Save(System.IO.Path.Combine(output.Text, "profiles")); ShowOverview();
        instruction.Text = "范围已确认。将游戏地图调到最高倍率，读取当前画面并点击车辆箭头，再点“自动定位高清图”。";
        RevealAction("读取当前画面");
    }

    private void ShowOverview(string? mode = null)
    {
        if (overview is null || overview.Image.Empty()) throw new InvalidOperationException("请先登记或载入总览。");
        selectionMode = "overview";
        ShowImage(overview.Image);
        AddGuideOverlay(new(0, 0, overview.Image.Width, overview.Image.Height), Brushes.LimeGreen, 25);
        if (overviewLocation is not null)
            AddGuideOverlay(overviewLocation.ToGuide(new(0, 0, profile.Crop.Width, profile.Crop.Height)), Brushes.Cyan, 15);
        else if (overview.Record.LastView is { } last) AddGuideOverlay(last, Brushes.Cyan, 10);
        instruction.Text = "绿色矩形为最终采集范围，内部未拍区域也需要补齐。" +
            (overviewLocation is null ? "青色为上一次登记画面。" : "青色为已定位的高清画面。");
        var confirm = actions.FirstOrDefault(b => Equals(b.Content, "确认范围"));
        if (confirm is not null) confirm.IsEnabled = overview.HasExpandedCoverage && !busy;
        RevealAction("确认范围");
    }

    private void ClearGuideOverlays()
    { foreach (var shape in guideOverlays) canvas.Children.Remove(shape); guideOverlays.Clear(); }

    private void AddGuideOverlay(PixelRect region, SolidColorBrush brush, byte opacity)
    {
        var shape = new Rectangle { Stroke = brush, StrokeThickness = 1.5 / preview.Scale,
            Fill = new SolidColorBrush(Color.FromArgb(opacity, brush.Color.R, brush.Color.G, brush.Color.B)), IsHitTestVisible = false };
        Draw(shape, region); guideOverlays.Add(shape); canvas.Children.Add(shape);
    }

    private Mat DetailForOverview()
    {
        if (overview?.Record.MapId != mapId.Text.Trim()) throw new InvalidOperationException("请载入当前地图的总览。");
        if (setup is null || arrow is null) throw new InvalidOperationException("请读取高清画面并点击车辆箭头。");
        profile = CurrentProfile().WithSafeCaptureArea(arrow);
        return OverviewMatcher.PrepareDetail(setup, profile, arrow);
    }

    private async Task LocateOverviewAsync()
    {
        if (overview is null || !overview.Record.Confirmed) { status.Text = "请先确认总览范围。"; return; }
        SetBusy(true);
        try
        {
            using var detail = DetailForOverview();
            overviewLocation = await Task.Run(() => OverviewMatcher.Match(overview.Image, detail));
            ShowLocationReady();
        }
        catch (Exception error) { overviewLocation = null; status.Text = error.Message; }
        finally { SetBusy(false); }
    }

    private void LocateByLandmarks()
    {
        if (overview is null || !overview.Record.Confirmed) throw new InvalidOperationException("请先确认总览范围。");
        using var detail = DetailForOverview();
        var dialog = new LandmarkWindow(overview.Image, detail) { Owner = this };
        if (dialog.ShowDialog() == true) { overviewLocation = dialog.Location; ShowLocationReady(); }
    }

    private void ShowLocationReady()
    {
        ShowOverview();
        if (travelTemplate is null)
        { status.Text = "已定位。请检查青色框位置，再校准快速移动确认按钮。"; RevealAction("校准快速移动"); }
        else status.Text = "已定位。请检查青色框位置，随后即可开始高清采集。";
    }

    private void SaveSurveyImages(CaptureSession session)
    {
        var path = System.IO.Path.Combine(session.DirectoryPath, "overview.png"); Cv2.ImWrite(path, overview!.Image);
        session.Manifest.SurveyPlan!.OverviewSha256 = CaptureSession.Hash(path);
        using var marker = new Mat(setup!, arrow!.Cv);
        path = System.IO.Path.Combine(session.DirectoryPath, "player-template.png"); Cv2.ImWrite(path, marker);
        session.Manifest.PlayerTemplateSha256 = CaptureSession.Hash(path);
        using var guard = new Mat(setup!, profile.MapGuard.Cv);
        path = System.IO.Path.Combine(session.DirectoryPath, "map-guard.png"); Cv2.ImWrite(path, guard);
        session.Manifest.GuardTemplateSha256 = CaptureSession.Hash(path);
        path = System.IO.Path.Combine(session.DirectoryPath, "travel-template.png"); Cv2.ImWrite(path, travelTemplate!);
        session.Manifest.TravelTemplateSha256 = CaptureSession.Hash(path); session.Save();
    }

    private void ShowSessionGaps(CaptureSession? session = null, bool exclude = false)
    {
        if (session is null)
        {
            if (lastSessionPath is null)
            {
                var picker = new OpenFolderDialog { Title = "选择需要继续的采集任务" };
                if (picker.ShowDialog(this) != true) return; lastSessionPath = picker.FolderName;
            }
            session = CaptureSession.Open(lastSessionPath);
        }
        var plan = session.Manifest.SurveyPlan ?? throw new InvalidDataException("旧任务没有总览范围，可继续标定或重新拼接。");
        if (plan.RectangularOutput) exclude = false;
        var path = System.IO.Path.Combine(session.DirectoryPath, "overview.png"); CaptureSession.RejectLinks(path);
        if (CaptureSession.Hash(path) != plan.OverviewSha256) throw new InvalidDataException("任务总览校验失败。");
        gapImage?.Dispose(); gapImage = Cv2.ImRead(path, ImreadModes.Unchanged);
        selectionMode = exclude ? "gaps-exclude" : "gaps"; ShowImage(gapImage);
        if (plan.RectangularOutput) gapTools.Visibility = Visibility.Collapsed;
        foreach (var region in session.Manifest.Composite is { } composite ? [composite.OutputBounds] : plan.RequiredRegions)
            AddGuideOverlay(plan.Location.ToGuide(region), Brushes.LimeGreen, 15);
        if (session.Manifest.Tiles.LastOrDefault() is { } tile)
            AddGuideOverlay(plan.Location.ToGuide(new((int)Math.Round(tile.X), (int)Math.Round(tile.Y), session.Manifest.Profile.Crop.Width, session.Manifest.Profile.Crop.Height)), Brushes.Cyan, 10);
        var missing = plan.Missing(session, !session.Manifest.RepairComplete);
        foreach (var gap in missing) AddGuideOverlay(plan.Location.ToGuide(gap), Brushes.OrangeRed, 100);
        if (session.Manifest.PendingViewTarget is { } target) AddGuideOverlay(plan.Location.ToGuide(target), Brushes.OrangeRed, 100);
        instruction.Text = session.Manifest.Composite is not null ? "红色为需要高清补拍的区域。其余背景使用总览，补拍后自动采集坐标并导出。"
            : exclude ? "框选不需要的红色区域。只排除框内尚未拍到的部分，已拍内容会保留；可撤销范围排除。"
            : "红色为待补区域，青色为上次画面。保持原高清倍率，让红区和旁边已拍区域一起进入游戏画面，再点“继续 / 补拍”。";
    }

    private void ExcludeSelectedGaps(PixelRect selection)
    {
        if (lastSessionPath is null) return;
        var session = CaptureSession.Open(lastSessionPath);
        var changed = session.Manifest.SurveyPlan!.ExcludeUncaptured(session, selection);
        ShowSessionGaps(session, true); status.Text = changed ? "已排除框内未拍区域。" : "框内没有可排除的红色区域。";
    }

    private void RestoreGapExclusions()
    {
        if (lastSessionPath is null) return;
        var session = CaptureSession.Open(lastSessionPath); session.Manifest.SurveyPlan!.RestoreExclusions(session);
        ShowSessionGaps(session); status.Text = "已恢复本任务中手动排除的范围。";
    }

    private async Task ResumeSurveyUiAsync()
    {
        if (lastSessionPath is null)
        {
            var picker = new OpenFolderDialog { Title = "选择需要继续的采集任务" };
            if (picker.ShowDialog(this) != true) return; lastSessionPath = picker.FolderName;
            var savedProfile = CaptureSession.Open(lastSessionPath).Manifest.Profile;
            telemetryPort.Text = savedProfile.TelemetryPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        CaptureSession session;
        try { session = CaptureSession.Open(lastSessionPath); }
        catch (Exception error) { status.Text = error.Message; return; }
        if (session.Manifest.SurveyPlan is null) { await ResumeCalibrationAsync(); return; }
        SetBusy(true);
        try
        {
            var saved = session.Manifest.Profile;
            if (!int.TryParse(telemetryPort.Text, out var port)) throw new InvalidDataException("请输入有效的 UDP 端口。");
            session.Manifest.Profile = saved with { TelemetryPort = port }; session.Manifest.Profile.Validate();
            var markerPath = System.IO.Path.Combine(session.DirectoryPath, "player-template.png"); CaptureSession.RejectLinks(markerPath);
            if (CaptureSession.Hash(markerPath) != session.Manifest.PlayerTemplateSha256) throw new InvalidDataException("车辆模板校验失败。");
            using var marker = Cv2.ImRead(markerPath, ImreadModes.Unchanged);
            var travelPath = System.IO.Path.Combine(session.DirectoryPath, "travel-template.png"); CaptureSession.RejectLinks(travelPath);
            var guardPath = System.IO.Path.Combine(session.DirectoryPath, "map-guard.png"); CaptureSession.RejectLinks(guardPath);
            if (CaptureSession.Hash(travelPath) != session.Manifest.TravelTemplateSha256 || CaptureSession.Hash(guardPath) != session.Manifest.GuardTemplateSha256)
                throw new InvalidDataException("任务的地图或快速移动模板校验失败。");
            using var travel = Cv2.ImRead(travelPath, ImreadModes.Unchanged);
            using var guard = Cv2.ImRead(guardPath, ImreadModes.Unchanged);
            await using var telemetry = await CalibrationTelemetry.StartAsync(session.Manifest.Profile, cancellation!.Token);
            WindowState = WindowState.Minimized; await Task.Delay(500, cancellation.Token);
            using var game = new NativeGame(); game.Activate(); await game.ParkCursorAsync(cancellation.Token);
            await game.DelayAsync(800, cancellation.Token); using var frame = game.Capture(cancellation.Token);
            if (frame.Size() != new OpenCvSharp.Size(saved.Width, saved.Height)) throw new InvalidDataException("请恢复任务使用的游戏分辨率。");
            if (!Vision.MatchesAt(frame, saved.MapGuard, guard)) throw new InvalidDataException("请先打开任务对应的地图画面。");
            var dummyArrow = new PixelRect(0, 0, marker.Width, marker.Height);
            using var engine = new CaptureEngine(game, session, frame, dummyArrow, guard, travel, Report, telemetry, marker);
            await Task.Run(() => engine.ContinueSurveyAsync(cancellation.Token));
            status.Text = $"完成：{session.DirectoryPath}";
        }
        catch (Exception error)
        {
            status.Text = error.Message;
            try { ShowSessionGaps(session); } catch (Exception displayError) { status.Text += "\n" + displayError.Message; }
        }
        finally { WindowState = WindowState.Normal; Activate(); SetBusy(false); }
    }

    private void LoadSurveyTask()
    {
        var picker = new OpenFolderDialog { Title = "选择采集任务" };
        if (picker.ShowDialog(this) != true) return;
        LoadSurveyTask(picker.FolderName);
    }

    internal void LoadSurveyTask(string path)
    {
        var session = CaptureSession.Open(path); lastSessionPath = session.DirectoryPath;
        setup?.Dispose(); setup = null; arrow = null;
        profile = session.Manifest.Profile; mapId.Text = profile.MapId; mapName.Text = profile.MapName; season.Text = profile.Season;
        telemetryPort.Text = profile.TelemetryPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        overviewLocation = null; ShowSessionGaps(session); status.Text = $"已载入 {session.Manifest.Tiles.Count} 张截图。打开对应游戏地图后，点击“继续 / 补拍”。";
    }
}
