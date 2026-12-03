using System.Windows;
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
            var offer = await trackCatalogUpdates.CheckAsync(token);
            token.ThrowIfCancellationRequested();
            if (offer is null || trackCatalogUpdates.IsIgnored(offer))
            {
                SetStatus(trackCatalogUpdates.Pending is not null ? RestartForTracksMessage() : offer is null
                    ? TrackText("暂无新的赛道库更新。", "No new track catalog update is available.")
                    : TrackText("已忽略此版本，出现新版时会再次提醒。", "This revision is ignored. A newer revision will be offered."));
                return;
            }

            var size = $"{offer.Bytes / (1024.0 * 1024.0):0.0} MiB";
            var details = CurrentOfficialTrackSummary() + "\n" + TrackText(
                $"可用版本 {offer.Version} · {offer.TrackCount} 条赛道 · {size}",
                $"Available {offer.Version} · {offer.TrackCount} tracks · {size}") + "\n\n" + TrackText(
                "确认后下载并校验。完成后可立即重启，或等下次启动再应用。",
                "Confirm to download and verify. Restart when it finishes, or apply at the next launch.");
            var choice = AppDialog.ShowChoice(this, details, OfficialTrackCatalogTitle(),
                TrackText("下载更新", "Download update"), TrackText("稍后更新", "Later"), MessageBoxImage.Information,
                ignoreText: TrackText("忽略本次更新", "Ignore this revision"));
            token.ThrowIfCancellationRequested();
            if (choice == MessageBoxResult.Cancel)
            {
                trackCatalogUpdates.Ignore(offer);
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
            try { await trackCatalogUpdates.StageAsync(offer, cancellation.Token); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !token.IsCancellationRequested)
            {
                SetStatus(TrackText("已取消下载。", "Download cancelled."));
                return;
            }
            finally { progress.Close(); }
            token.ThrowIfCancellationRequested();
            SetStatus(RestartForTracksMessage());
            AppRestartPrompt.Show(this, RestartForTracksMessage());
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

    private string CurrentOfficialTrackSummary() => trackCatalogUpdates.Active is { } active
        ? TrackText($"当前版本 {active.Version} · {active.TotalTracks} 条赛道", $"Installed {active.Version} · {active.TotalTracks} tracks")
        : string.Empty;

    private string RestartForTracksMessage() => TrackText(
        $"官方赛道库 {trackCatalogUpdates.Pending?.Version} 已下载并校验。重启 LazyForza 后生效。",
        $"Official track catalog {trackCatalogUpdates.Pending?.Version} is downloaded and verified. Restart LazyForza to apply it.");

    private static string OfficialTrackCatalogTitle() => TrackText("官方赛道库", "Official track catalog");

    private static string TrackText(string chinese, string english) => AppLocalization.CurrentLanguage == "en" ? english : chinese;
}
