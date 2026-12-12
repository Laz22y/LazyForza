using System.Windows;
using LazyForza.Domain;
using LazyForza.Update;
using System.Windows.Controls;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private readonly OfficialTrackCatalogUpdateManager trackCatalogUpdates;
    private bool checkingOfficialTracks;
    private bool revealOfficialTrackSettings;
    private string? officialTrackStatus;
    private Action? refreshOfficialTrackSettings;

    private Border BuildOfficialTrackSettingsCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(OfficialTrackCatalogTitle(), 17, FontWeights.SemiBold));
        var summary = Label(string.Empty, 12, FontWeights.Normal, "MutedBrush");
        summary.Margin = new Thickness(0, 8, 0, 8);
        panel.Children.Add(summary);
        panel.Children.Add(Label(TrackText("启动时检查新赛道。确认后下载，重启后生效。",
            "Checks for new tracks at startup. Confirm to download, then restart to apply."), 12, FontWeights.Normal, "MutedBrush"));
        var status = Label(string.Empty, 12, FontWeights.Normal, "MutedBrush");
        status.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(status);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var check = new Button { Content = TrackText("检查赛道库更新", "Check for track catalog updates") };
        var restart = new Button { Content = AppLocalization.Text("settings.app.restartNow", "立即重启") };
        check.Click += async (_, _) => await CheckOfficialTracksAsync(manual: true);
        restart.Click += (_, _) => AppRestartPrompt.Show(this, RestartForTracksMessage());
        actions.Children.Add(check);
        actions.Children.Add(restart);
        panel.Children.Add(actions);
        refreshOfficialTrackSettings = () =>
        {
            summary.Text = CurrentOfficialTrackSummary();
            status.Text = officialTrackStatus ?? (trackCatalogUpdates.Pending is null ? string.Empty : RestartForTracksMessage());
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            check.IsEnabled = !checkingOfficialTracks;
            restart.Visibility = trackCatalogUpdates.Pending is null ? Visibility.Collapsed : Visibility.Visible;
            restart.IsEnabled = !checkingOfficialTracks;
        };
        refreshOfficialTrackSettings();
        if (revealOfficialTrackSettings)
        {
            revealOfficialTrackSettings = false;
            _ = Dispatcher.BeginInvoke(() => { check.BringIntoView(); check.Focus(); },
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        return Card(panel);
    }

    private async Task CheckOfficialTracksAsync(bool manual)
    {
        if (checkingOfficialTracks || lifetimeCancellation.IsCancellationRequested) return;
        checkingOfficialTracks = true;
        var downloading = false;
        SetStatus(TrackText("正在检查官方赛道库…", "Checking the official track catalog…"));
        try
        {
            var token = lifetimeCancellation.Token;
            var offers = new List<OfficialTrackCatalogManifest>();
            var ignored = false;
            var failures = new List<Exception>();
            foreach (var id in store.Worlds.EnabledWorlds())
            {
                try
                {
                    var offer = await trackCatalogUpdates.CheckAsync(token, id);
                    if (offer is null) continue;
                    if (trackCatalogUpdates.IsIgnored(offer)) ignored = true;
                    else offers.Add(offer);
                }
                catch (Exception error) when (!token.IsCancellationRequested) { failures.Add(error); }
            }
            token.ThrowIfCancellationRequested();
            if (offers.Count == 0)
            {
                if (failures.Count != 0) throw new AggregateException(failures);
                SetStatus(trackCatalogUpdates.Pending is not null ? RestartForTracksMessage() : !ignored
                    ? TrackText("暂无新的赛道库更新。", "No new track catalog update is available.")
                    : TrackText("已忽略此版本，出现新版时会再次提醒。", "This revision is ignored. A newer revision will be offered."));
                return;
            }

            var available = offers.Select(offer =>
            {
                var size = $"{offer.Bytes / (1024.0 * 1024.0):0.0} MiB";
                return WorldLabel(offer.WorldId) + TrackText(
                    $"可用版本 {offer.Version} · {offer.TrackCount} 条赛道 · {size}",
                    $"Available {offer.Version} · {offer.TrackCount} tracks · {size}");
            });
            var details = CurrentOfficialTrackSummary() + "\n" + string.Join("\n", available) + "\n\n" + TrackText(
                "确认后下载并校验。完成后可立即重启，或等下次启动再应用。",
                "Confirm to download and verify. Restart when it finishes, or apply at the next launch.");
            var choice = AppDialog.ShowChoice(this, details, OfficialTrackCatalogTitle(),
                TrackText("下载更新", "Download update"), TrackText("稍后更新", "Later"), MessageBoxImage.Information,
                ignoreText: TrackText("忽略本次更新", "Ignore this revision"));
            token.ThrowIfCancellationRequested();
            if (choice == MessageBoxResult.Cancel)
            {
                foreach (var offer in offers) trackCatalogUpdates.Ignore(offer);
                SetStatus(TrackText("已忽略此版本，出现新版时会再次提醒。", "This revision is ignored. A newer revision will be offered."));
                return;
            }
            if (choice != MessageBoxResult.Yes)
            {
                SetStatus(TrackText("已暂缓更新，下次启动会再次提醒。", "Update deferred. You will be reminded on the next launch."));
                return;
            }

            downloading = true;
            var description = TrackText("正在下载并校验赛道库…", "Downloading and validating the track catalog…");
            SetStatus(description);
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var progress = new CatalogDownloadWindow(this, cancellation, OfficialTrackCatalogTitle(), description);
            progress.Show();
            try
            {
                foreach (var offer in offers)
                {
                    try { await trackCatalogUpdates.StageAsync(offer, cancellation.Token); }
                    catch (Exception error) when (!cancellation.IsCancellationRequested) { failures.Add(error); }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !token.IsCancellationRequested)
            {
                SetStatus(TrackText("已取消下载。", "Download cancelled."));
                return;
            }
            finally { progress.Close(); }
            token.ThrowIfCancellationRequested();
            if (trackCatalogUpdates.Pending is null && failures.Count != 0) throw new AggregateException(failures);
            foreach (var failure in failures) updateManager.ReportFailure("Track world update failed", failure);
            var message = RestartForTracksMessage();
            if (failures.Count != 0) message += "\n" + TrackText("部分赛道库更新失败，已保留原版本。", "Some catalogs could not be updated. Their previous versions were kept.");
            SetStatus(message);
            AppRestartPrompt.Show(this, message);
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            updateManager.ReportFailure("Official track catalog update failed", error);
            SetStatus(TrackText("赛道库检查或下载失败，当前赛道库仍可使用。", "The track catalog check or download failed. The current catalog is available."));
            if ((manual || downloading) && !lifetimeCancellation.IsCancellationRequested)
                AppDialog.Show(this, officialTrackStatus!, OfficialTrackCatalogTitle(), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally
        {
            checkingOfficialTracks = false;
            refreshOfficialTrackSettings?.Invoke();
        }

        void SetStatus(string value)
        {
            officialTrackStatus = value;
            refreshOfficialTrackSettings?.Invoke();
        }
    }

    private string WorldLabel(string id) => id switch
    {
        TrackWorld.Dlc1 => "DLC 1 · ",
        TrackWorld.Dlc2 => "DLC 2 · ",
        _ => store.Worlds.EnableDlc1 || store.Worlds.EnableDlc2 ? TrackText("日本 · ", "Japan · ") : ""
    };

    private string CurrentOfficialTrackSummary() => string.Join("\n", trackCatalogUpdates.Installed.Values.Select(active =>
        WorldLabel(active.WorldId) + TrackText($"当前版本 {active.Version} · {active.TotalTracks} 条赛道", $"Installed {active.Version} · {active.TotalTracks} tracks")));

    private string RestartForTracksMessage()
    {
        var versions = string.Join(", ", trackCatalogUpdates.Staged.Select(c => WorldLabel(c.WorldId) + c.Version));
        return TrackText(
            $"官方赛道库 {versions} 已下载并校验。重启 LazyForza 后生效。",
            $"Official track catalog {versions} is downloaded and verified. Restart LazyForza to apply it.");
    }

    private static string OfficialTrackCatalogTitle() => TrackText("官方赛道库", "Official track catalog");

    private static string TrackText(string chinese, string english) => AppLocalization.CurrentLanguage == "en" ? english : chinese;
}
