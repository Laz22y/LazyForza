using System.Windows;
using System.Windows.Controls;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Telemetry;
using Microsoft.Win32;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private Border BuildLapAnalysisToolbar(
        LapAnalysisModule module,
        out Button exportSelected,
        out Button deleteSelected,
        out Button deleteTrack)
    {
        var caption = Label("管理圈速记录", 12, FontWeights.SemiBold, "MutedBrush");
        caption.Margin = new Thickness(0, 0, 0, 6);
        var actions = new WrapPanel { Margin = new Thickness(0, 0, -8, -8) };
        var import = AnalysisButton("导入圈速");
        import.ToolTip = AppLocalization.Literal("导入 .lfzlap 圈速文件，加入本地对比。");
        import.Click += async (_, _) => await ImportLapAnalysisAsync(module, import);
        actions.Children.Add(import);
        var exportButton = AnalysisButton("导出所选");
        exportButton.IsEnabled = false;
        exportButton.ToolTip = AppLocalization.Literal("从圈速表格中勾选 1–4 圈");
        exportButton.Click += async (_, _) =>
            await ExportSelectedLapAnalysisAsync(exportButton);
        exportSelected = exportButton;
        actions.Children.Add(exportButton);
        deleteSelected = AnalysisButton("删除所选圈速");
        deleteSelected.IsEnabled = false;
        deleteSelected.ToolTip = AppLocalization.Literal("删除表格中已勾选的记录");
        deleteTrack = AnalysisButton("删除赛道记录");
        deleteTrack.IsEnabled = false;
        deleteTrack.ToolTip = AppLocalization.Literal("可按筛选等级删除，并选择是否保留历史最快圈");
        actions.Children.Add(deleteSelected);
        actions.Children.Add(deleteTrack);
        var content = new StackPanel();
        content.Children.Add(caption);
        content.Children.Add(actions);
        return AnalysisCard(content);
    }

    private async Task ExportSelectedLapAnalysisAsync(Button button)
    {
        var laps = store.LoadLapsByIds(selectedLapIds)
            .OrderBy(lap => lap.StartedAt)
            .Take(4)
            .ToArray();
        if (laps.Length == 0)
        {
            AppDialog.Show(
                this,
                AppLocalization.Text("lap.exchange.selectFirst", "请先在已保存圈速中勾选 1–4 圈。"),
                AppLocalization.Text("lap.exchange.exportTitle", "导出圈速"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }
        var trackId = laps[0].TrackId;
        if (laps.Any(lap => lap.TrackId != trackId) || store.LoadTrack(trackId) is not { } saved)
        {
            AppDialog.Show(
                this,
                AppLocalization.Text("lap.exchange.incompleteTrack", "所选圈速的赛道数据不完整，无法导出。"),
                AppLocalization.Text("lap.exchange.exportTitle", "导出圈速"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var playerCode = CurrentPlayerCode();
        laps = laps.Select(lap => string.IsNullOrWhiteSpace(lap.PlayerCode)
                ? lap with { PlayerCode = playerCode }
                : lap)
            .ToArray();
        var dialog = new SaveFileDialog
        {
            Title = AppLocalization.Text("lap.exchange.exportDialog", "导出 LazyForza 圈速分析"),
            Filter = AppLocalization.Text("lap.exchange.fileFilter", "LazyForza 圈速分析 (*.lfzlap)|*.lfzlap"),
            DefaultExt = ".lfzlap",
            AddExtension = true,
            FileName =
                $"LazyForza-{AppLocalization.Text("lap.exchange.fileStem", "圈速")}-{SafeFileName(saved.Track.Name)}-" +
                $"{DateTime.Now:yyyyMMdd-HHmm}.lfzlap"
        };
        if (dialog.ShowDialog(this) != true) return;

        button.IsEnabled = false;
        try
        {
            await LapAnalysisExchangeFile.WriteAsync(
                dialog.FileName,
                saved.Track.Id,
                saved.Track.Name,
                saved.Track.Direction,
                laps[0].SectorSchemaVersion,
                playerCode,
                laps,
                lifetimeCancellation.Token,
                saved.Track.CatalogKind == TrackCatalogKind.UserCustom && saved.Track.TimingKind == TrackTimingKind.GameEvent
                    && laps.All(lap => lap.TrackRevision == LapTrackRevision.Create(saved.Track)) ? saved.Track : null,
                saved.Track.CatalogKind == TrackCatalogKind.UserCustom && saved.Track.TimingKind == TrackTimingKind.GameEvent
                    && laps.All(lap => lap.TrackRevision == LapTrackRevision.Create(saved.Track)) ? saved.Sectors : null);
            AppDialog.Show(
                this,
                AppLocalization.Format("lap.exchange.exported", "已导出 {0} 圈：\n{1}", laps.Length, dialog.FileName),
                AppLocalization.Text("common.exportComplete", "导出完成"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            AppDialog.Show(
                this,
                AppLocalization.Format("lap.exchange.exportFailedMessage", "无法导出圈速：{0}", exception.Message),
                AppLocalization.Text("common.exportFailed", "导出失败"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            button.IsEnabled = selectedLapIds.Count > 0;
        }
    }

    private async Task ImportLapAnalysisAsync(
        LapAnalysisModule module,
        Button? button,
        string? sourcePath = null)
    {
        if (sourcePath is null)
        {
            var dialog = new OpenFileDialog
            {
                Title = AppLocalization.Text("lap.exchange.importDialog", "导入 LazyForza 圈速分析"),
                Filter = AppLocalization.Text(
                    "lap.exchange.openFilter",
                    "LazyForza 圈速分析 (*.lfzlap)|*.lfzlap|所有文件 (*.*)|*.*"),
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) return;
            sourcePath = dialog.FileName;
        }

        if (button is not null) button.IsEnabled = false;
        try
        {
            var package = await LapAnalysisExchangeFile.ReadAsync(
                sourcePath,
                lifetimeCancellation.Token);
            var localRoute = store.LoadTrack(package.TrackId);
            var embeddedRoute = package.Route is { } route && package.Sectors is { } embeddedSectors
                ? (Track: route with { IsRecordOnly = true }, Sectors: embeddedSectors)
                : ((TrackTemplate Track, IReadOnlyList<SectorDefinition> Sectors)?)null;
            if ((localRoute ?? embeddedRoute) is not { } saved)
                throw new InvalidOperationException(
                    AppLocalization.Format(
                        "lap.exchange.missingTrack",
                        "本机没有“{0}”的赛道数据。请先导入或录入对应赛道。",
                        package.TrackName));
            if (saved.Track.WorldId != store.DrivingWorldId || embeddedRoute is { } embedded &&
                (embedded.Track.WorldId != store.DrivingWorldId || embedded.Track.Source != CurrentTrackSource || localRoute is { } existing &&
                    LapTrackRevision.Create(existing.Track) != LapTrackRevision.Create(embedded.Track)))
                throw new InvalidOperationException(AppLocalization.Literal("圈速文件的路线来源或版本与本地数据不一致。"));
            if (saved.Track.Direction != package.Direction ||
                saved.Sectors.All(sector => sector.SectorSchemaVersion != package.SectorSchemaVersion))
                throw new InvalidOperationException(AppLocalization.Text(
                    "lap.exchange.trackMismatch",
                    "本机赛道与圈速文件的方向或分段版本不一致。"));

            var players = package.Laps
                .Select(lap => PlayerCodeText(lap.PlayerCode ?? package.ExportedByPlayerCode))
                .Distinct(StringComparer.CurrentCulture)
                .ToArray();
            var playerText = string.Join(AppLocalization.Text("common.listSeparator", "、"), players);
            if (AppDialog.Show(
                    this,
                    AppLocalization.Format(
                        "lap.exchange.importConfirmation",
                        "赛道：{0}\n圈速：{1} 圈\n玩家代号：{2}\n\n导入后将加入本地圈速对比。",
                        saved.Track.Name,
                        package.Laps.Count,
                        playerText),
                    AppLocalization.Text("literal:导入圈速", "导入圈速"),
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Information) != MessageBoxResult.OK) return;

            var existingIds = store.LoadLapsByIds(package.Laps.Select(lap => lap.Id).ToArray())
                .Select(lap => lap.Id)
                .ToHashSet();
            var imported = package.Laps
                .Where(lap => !existingIds.Contains(lap.Id))
                .Select(lap => lap with
                {
                    PlayerCode = NullIfBlank(PlayerIdentitySettings.Normalize(
                        lap.PlayerCode ?? package.ExportedByPlayerCode))
                })
                .ToArray();
            if (localRoute is null) store.SaveTrack(saved.Track, saved.Sectors);
            foreach (var lap in imported) store.SaveLap(lap);

            if (module.Snapshot is not null)
            {
                if (module.CurrentTrack?.Id == package.TrackId)
                    module.RefreshSelectedTrackHistory();
                else if (!module.HasCurrentCompetitionSession)
                    module.SelectTrack(package.TrackId);
            }
            selectedLapIds.Clear();
            selectedLapIds.UnionWith(imported.Select(lap => lap.Id));
            displayedLapIds.Clear();
            RenderSelectedPage(true);
            AppDialog.Show(
                this,
                imported.Length == 0
                    ? AppLocalization.Format(
                        "lap.exchange.alreadyImported",
                        "文件中的圈速已存在。\n玩家代号：{0}",
                        playerText)
                    : AppLocalization.Format(
                        "lap.exchange.imported",
                        "已导入 {0} 圈。\n玩家代号：{1}",
                        imported.Length,
                        playerText),
                AppLocalization.Text("common.importComplete", "导入完成"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppDialog.Show(
                this,
                AppLocalization.Literal(exception.Message),
                AppLocalization.Text("lap.exchange.importFailed", "无法导入圈速"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            if (button is not null) button.IsEnabled = true;
        }
    }

    private string? CurrentPlayerCode()
    {
        var value = PlayerIdentitySettings.Normalize(
            store.GetAppSetting(PlayerIdentitySettings.PlayerCodeSettingKey));
        return NullIfBlank(value);
    }

    private static string PlayerCodeText(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? AppLocalization.Text("common.unlabeled", "未标注")
            : value.Trim();

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
