using System.Text.Json;
using System.Windows;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Update;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private static readonly UpdateSemanticVersion WhatsNewVersion = ApplicationVersionInfo.UpdateVersion;
    private WhatsNewStartupState? whatsNewStartup;
    private bool whatsNewStartupChecksFinished;
    private bool whatsNewOpen;
    private WhatsNewAction? hudSettingsToReveal;
    private bool? whatsNewAutoShow;

    private bool WhatsNewAutoShow
    {
        get => (whatsNewAutoShow ??=
            !bool.TryParse(store.GetAppSetting(WhatsNewStartupState.AutoShowKey), out var enabled) || enabled) == true;
        set
        {
            store.SetAppSetting(WhatsNewStartupState.AutoShowKey, value.ToString());
            whatsNewAutoShow = value;
        }
    }

    internal void ObserveWhatsNewStartup(bool existingInstallation)
    {
        var shownIds = store.GetAppSetting(WhatsNewStartupState.ShownIdsKey);
        var historyStart = store.GetAppSetting(WhatsNewStartupState.HistoryStartVersionKey);
        var previous = WhatsNewStartupState.Restore(
            store.GetAppSetting(WhatsNewStartupState.HighestVersionKey),
            store.GetAppSetting(WhatsNewStartupState.PendingVersionKey), shownIds, historyStart);
        whatsNewStartup = shownIds is null || historyStart is null ? null : previous;
        SaveWhatsNewStartup(previous.Observe(WhatsNewVersion, existingInstallation));
    }

    private void SaveWhatsNewStartup(WhatsNewStartupState next)
    {
        if (next == whatsNewStartup) return;
        store.SetAppSettings(new Dictionary<string, string>
        {
            [WhatsNewStartupState.HighestVersionKey] = next.HighestVersion,
            [WhatsNewStartupState.PendingVersionKey] = next.PendingVersion,
            [WhatsNewStartupState.ShownIdsKey] = JsonSerializer.Serialize(next.ShownIds.Order(StringComparer.Ordinal)),
            [WhatsNewStartupState.HistoryStartVersionKey] = next.HistoryStartVersion
        });
        whatsNewStartup = next;
    }

    private IReadOnlyList<WhatsNewPage> WhatsNewPages(bool unseenOnly = false)
    {
        var notifications = SeasonalFinishHudSettings.Normalize(overlay.CurrentLayout.SeasonalFinishHud);
        return whatsNewStartup?.Pages(WhatsNewVersion, notifications, unseenOnly) ??
            WhatsNewCatalog.PagesThrough(WhatsNewVersion, notifications, firstVersion: WhatsNewVersion);
    }

    private bool CanShowPendingWhatsNew()
    {
        if (!whatsNewStartupChecksFinished || checkingApplicationUpdateManually || checkingVehicleNames ||
            !IsActive || !IsVisible || !IsEnabled ||
            WindowState == WindowState.Minimized ||
            whatsNewStartup?.IsPending(WhatsNewVersion) != true ||
            OwnedWindows.Cast<Window>().Any(window => window.IsVisible) || !WhatsNewAutoShow)
            return false;
        if (telemetry.Diagnostics.State != TelemetryStreamState.Live) return true;

        return (telemetry.Latest is not { } latest || !TelemetryContextClassifier.IsDriving(latest.Raw)) &&
            moduleManager.Modules.OfType<LapAnalysisModule>().FirstOrDefault()?.HasCurrentCompetitionSession != true;
    }

    private void TryShowPendingWhatsNew()
    {
        if (!whatsNewOpen && CanShowPendingWhatsNew())
            _ = ShowWhatsNewAsync(automatic: true);
    }

    private async Task ShowWhatsNewAsync(bool automatic = false)
    {
        if (whatsNewOpen || !IsVisible || !IsEnabled) return;
        whatsNewOpen = true;
        try
        {
            await FlushSettingsAsync();
            if (lifetimeCancellation.IsCancellationRequested || !IsVisible || !IsEnabled ||
                (automatic && !CanShowPendingWhatsNew())) return;
            var pages = WhatsNewPages(unseenOnly: automatic);
            if (pages.Count == 0) return;
            var window = new WhatsNewWindow(this, pages, overlay.TimingLayout.ReduceMotion);
            window.ShowDialog();
            if (lifetimeCancellation.IsCancellationRequested) return;
            if (whatsNewStartup is { } state)
                SaveWhatsNewStartup(state.RecordShown(WhatsNewVersion, window.ShownIds));

            switch (window.SelectedAction)
            {
                case WhatsNewAction.ConfigureSeasonalFinish:
                case WhatsNewAction.ConfigureRaceSummary:
                case WhatsNewAction.ConfigureEnrollment:
                case WhatsNewAction.ConfigureFormulaHud:
                case WhatsNewAction.OpenHudSettings:
                    selectedSettingsCategory = SettingsCategory.Hud;
                    hudSettingsToReveal = window.SelectedAction;
                    NavigateToPage(8);
                    break;
                case WhatsNewAction.PreviewSeasonalFinish:
                    await PreviewSeasonalFinishAsync();
                    break;
                case WhatsNewAction.PreviewRaceSummary:
                case WhatsNewAction.PreviewEnrollment:
                    PreviewNotification(window.SelectedAction.Value);
                    break;
                case WhatsNewAction.OpenSeasonal:
                    NavigateToPage(SeasonalPageId);
                    break;
                case WhatsNewAction.OpenOfficialTrackCatalog:
                    selectedSettingsCategory = SettingsCategory.Maintenance;
                    revealOfficialTrackSettings = true;
                    NavigateToPage(8);
                    break;
                case WhatsNewAction.OpenMap:
                case WhatsNewAction.OpenDrivingSummary:
                    showMapSummary = window.SelectedAction == WhatsNewAction.OpenDrivingSummary;
                    NavigateToPage(MapPageId);
                    break;
                case WhatsNewAction.OpenCurrentRace:
                    NavigateToPage(2);
                    break;
                case WhatsNewAction.OpenEstateRace:
                    NavigateToPage(3);
                    break;
                case WhatsNewAction.OpenLapAnalysis:
                    NavigateToPage(4);
                    break;
                case WhatsNewAction.OpenTelemetrySettings:
                case WhatsNewAction.OpenGeneralSettings:
                    selectedSettingsCategory = window.SelectedAction == WhatsNewAction.OpenTelemetrySettings
                        ? SettingsCategory.Telemetry : SettingsCategory.General;
                    NavigateToPage(8);
                    break;
            }
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            whatsNewStartupChecksFinished = false;
            updateManager.ReportFailure("Could not display What's New", exception);
        }
        finally
        {
            whatsNewOpen = false;
        }
    }
}
