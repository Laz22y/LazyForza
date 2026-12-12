using System.Text.Json;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.ComponentModel;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Modules.Dashboard;
using LazyForza.Modules.DriftDashboard;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Modules.EstateRace;
using LazyForza.Overlay;
using LazyForza.Storage;
using LazyForza.Telemetry;
using LazyForza.Analysis;

namespace LazyForza.App;

public partial class App : Application
{
    private LazyForzaStore? store;
    private TelemetryHub? telemetry;
    private OverlayCoordinator? overlay;
    private ModuleManager? moduleManager;
    private DriftDashboardActivationController? moduleActivation;
    private TelemetryRecorderController? recorder;
    private FootprintRecorder? footprints;
    private RollingLog? log;
    private ApplicationUpdateManager? updateManager;
    private DiagnosticCaptureService? diagnosticCapture;
    private SingleInstanceCoordinator? singleInstance;
    private TrayIconService? trayIcon;
    private StartupProfileStore? startupProfileStore;
    private InitializationStateStore? initializationStateStore;
    private ApplicationDistribution distribution = ApplicationDistribution.Detect(AppContext.BaseDirectory);
    private StartupProfile startupProfile = StartupProfile.CreateDefault();
    private string[] startupArguments = [];
    private bool exitRequested;
    private bool exitPending;
    private bool minimizedNoticeShown;
    private static bool localizationHandlerRegistered;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WaitForRestartParent(e.Args);
        startupArguments = ArgumentsForRestart(e.Args);
        singleInstance = SingleInstanceCoordinator.TryAcquire(
            Dispatcher,
            ShowMainWindow,
            e.Args,
            ActivateExistingInstance);
        if (singleInstance is null)
        {
            Shutdown();
            return;
        }
        try
        {
            distribution = ApplicationDistribution.Detect(AppContext.BaseDirectory);
            startupProfileStore = new StartupProfileStore(distribution.ProfilePath);
            initializationStateStore = new InitializationStateStore(
                distribution.InitializationStatePath);
            var profileLoad = startupProfileStore.LoadWithMigration();
            startupProfile = profileLoad.Profile;
            AppAccentColors.Apply(startupProfile.AccentColor);
            var initializationState = initializationStateStore.Load();
            if (!initializationState.Exists && profileLoad.LegacyInitializationCompleted)
            {
                initializationStateStore.MarkCompleted(
                    profileLoad.LegacyInitializationCompletedAt);
                startupProfileStore.Save(startupProfile);
                initializationState = initializationStateStore.Load();
            }
            var explicitDataRoot = DataRoot(e.Args);
            var formulaDemo = e.Args.Contains("--hud-demo", StringComparer.OrdinalIgnoreCase);
            if (formulaDemo && (explicitDataRoot is null || !e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("HUD demo requires --demo and an explicit --data-dir.");
            AppLocalization.UseLanguage(LanguageOverride(e.Args) ?? startupProfile.Language);
            EnsureWindowLocalization();
            var initializationCaptureDirectory = InitializationCaptureDirectory(e.Args);
            if (initializationCaptureDirectory is not null)
            {
                var captureWindow = new InitializationWindow(startupProfile, explicitDataRoot);
                MainWindow = captureWindow;
                captureWindow.Show();
                await captureWindow.CaptureQaAsync(initializationCaptureDirectory);
                captureWindow.Close();
                _ = Dispatcher.BeginInvoke(
                    new Action(() => ExitApplication()),
                    System.Windows.Threading.DispatcherPriority.Send);
                return;
            }
            InitializationResult? initialization = null;
            if (!initializationState.Completed && !SkipInitialization(e.Args))
            {
                var initializationWindow = new InitializationWindow(startupProfile, explicitDataRoot);
                MainWindow = initializationWindow;
                if (initializationWindow.ShowDialog() != true || initializationWindow.Result is null)
                {
                    _ = Dispatcher.BeginInvoke(
                        new Action(() => ExitApplication()),
                        System.Windows.Threading.DispatcherPriority.Send);
                    return;
                }

                initialization = initializationWindow.Result;
                startupProfile = initialization.Profile;
                AppLocalization.UseLanguage(startupProfile.Language);
            }

            var directories = new DataDirectoryService(
                startupProfileStore.ResolveDataDirectory(explicitDataRoot, startupProfile));
            directories.EnsureCreated();
            var replayPath = ReplayPath(e.Args);
            var associatedFilePath = AssociatedFilePath(e.Args);
            var captureDirectory = CaptureDirectory(e.Args);
            var captureDriftQa = e.Args.Contains(
                "--capture-drift-qa",
                StringComparer.OrdinalIgnoreCase);
            var captureDriftOnlyQa = e.Args.Contains(
                "--capture-drift-only-qa",
                StringComparer.OrdinalIgnoreCase);
            var captureEstateQa = e.Args.Contains(
                "--capture-estate-qa",
                StringComparer.OrdinalIgnoreCase);
            var captureEstateRaceFinishedQa = e.Args.Contains(
                "--capture-estate-race-finished-qa",
                StringComparer.OrdinalIgnoreCase);
            var captureEstateRaceChequeredQa = e.Args.Contains(
                "--capture-estate-race-chequered-qa",
                StringComparer.OrdinalIgnoreCase);
            var captureEstateRaceQa = captureEstateRaceFinishedQa || captureEstateRaceChequeredQa || e.Args.Contains(
                "--capture-estate-race-qa",
                StringComparer.OrdinalIgnoreCase);
            var recordSeconds = AutoRecordSeconds(e.Args);
            var simulatorRequested = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase) || captureDirectory is not null || recordSeconds is not null;
            var isolatedData = simulatorRequested || replayPath is not null;
            var databasePath = isolatedData ? Path.Combine(directories.Root, "lazyforza-sandbox.db") : directories.DatabasePath;
            var existingInstallation = File.Exists(databasePath);
            var applicationVersion = ApplicationVersion();
            var migrationBackup = isolatedData
                ? null
                : DataBackupService.CreatePreMigrationSnapshotIfNeeded(
                    databasePath,
                    directories.BackupsPath,
                    applicationVersion);
            store = new LazyForzaStore(databasePath);
            if (initialization is not null)
            {
                store.SetAppSetting(
                    PlayerIdentitySettings.PlayerCodeSettingKey,
                    initialization.PlayerCode);
                store.SetAppSetting("telemetry.listenAddress", initialization.ListenAddress);
                store.SetAppSetting(
                    "telemetry.port",
                    initialization.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (initialization.DismissedPortRecommendation is not null)
                    store.SetAppSetting("telemetry.portRecommendationDismissed", initialization.DismissedPortRecommendation);
                startupProfileStore.Save(startupProfile);
                initializationStateStore.MarkCompleted();
            }
            if (e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase))
                await EnsureDemoVehicleProfilesAsync(store);
            var trackCatalogUpdates = new OfficialTrackCatalogUpdateManager(store, directories);
            var catalogImport = trackCatalogUpdates.ApplyAtStartup(out var trackCatalogError);
            AppLocalization.SetOfficialTrackNames(PlaygroundOfficialTrackCatalog.GetEnglishNames(store, store.DrivingWorldId),
                PlaygroundOfficialTrackCatalog.GetEnglishNamesById(store, store.DrivingWorldId));
            var listenAddress = store.GetAppSetting("telemetry.listenAddress") ?? LazyForzaDefaults.TelemetryListenAddress;
            var port = int.TryParse(store.GetAppSetting("telemetry.port"), out var savedPort) && savedPort is > 0 and <= 65535
                ? savedPort
                : LazyForzaDefaults.TelemetryPort;
            var options = new TelemetryOptions(listenAddress, port, SubscriberCapacity: 1024);
            var source = replayPath is not null
                ? (ITelemetrySource)new TelemetryReplaySource(replayPath, 1, e.Args.Contains("--loop-replay", StringComparer.OrdinalIgnoreCase))
                : formulaDemo
                    ? new DrivingDemoTelemetrySource()
                    : simulatorRequested
                    ? new SimulatorTelemetrySource(60)
                    : new UdpTelemetrySource(options);
            if (formulaDemo)
            {
                var trackId = Guid.Parse("fc5bca65-45a5-4e88-bd01-dfda2fac60ad");
                if (store.LoadTrack(trackId) is null)
                {
                    var demoTrack = TrackAlgorithms.BuildTemplate("FORMULA · Demo Circuit", DrivingDemoTelemetrySource.Route)
                        with { Id = trackId, Source = "simulator" };
                    store.SaveTrack(demoTrack, TrackAlgorithms.CreateSectors(demoTrack, requestedCount: 8));
                }
            }
            telemetry = new TelemetryHub(source, options);
            var savedLayout = DeserializeLayout(store.GetAppSetting("overlay.layout"));
            overlay = new OverlayCoordinator(savedLayout);
            log = new RollingLog(directories.LogsPath);
            log.Write($"Data database {databasePath}");
            if (migrationBackup is not null)
                log.Write($"Pre-migration database snapshot created: {migrationBackup}");
            log.Write(
                $"{PlaygroundOfficialTrackCatalog.DisplayName} catalog {catalogImport.Version}: " +
                $"{catalogImport.TotalTracks} tracks available, {catalogImport.ImportedTracks} imported or refreshed.");
            if (trackCatalogError is not null) log.Write($"Official track catalog update was not applied: {trackCatalogError.Message}");
            log.Write($"Starting with source {source.Description}");
            try
            {
                await telemetry.ChangeForwardingAsync(TelemetryForwardingSettings.Read(store.GetAppSetting(TelemetryForwardingSettings.Key)), CancellationToken.None);
            }
            catch (Exception error) when (error is ArgumentException or System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException)
            { log.Write($"Telemetry forwarding could not start: {error.GetType().Name}"); }
            diagnosticCapture = new DiagnosticCaptureService(
                telemetry,
                directories.Root,
                message => log.Write(message));
            await diagnosticCapture.StartAsync(CancellationToken.None);
            updateManager = new ApplicationUpdateManager(
                store,
                directories,
                distribution,
                message => log.Write(message));
            var context = new ModuleContext(
                telemetry,
                overlay,
                store,
                store,
                message =>
                {
                    log.Write(message);
                    diagnosticCapture.RecordLog("module", message);
                });
            var modules = BuiltInModuleCatalog.Create(
                store,
                source.Kind,
                () => overlay.TimingLayout,
                diagnosticCapture.RecordSignal);
            moduleManager = new ModuleManager(modules, context);
            await moduleManager.InitializeAsync(CancellationToken.None);
            moduleActivation = new DriftDashboardActivationController(
                moduleManager,
                store);
            await moduleActivation.InitializeAsync(
                captureDirectory is not null,
                captureDriftQa,
                captureDriftOnlyQa,
                CancellationToken.None);

            var lapAnalysis = moduleManager.Modules.OfType<LapAnalysisModule>().Single();
            if (formulaDemo)
            {
                lapAnalysis.SetRecordUnmatchedTracks(true);
                await overlay.SetLayoutAsync(overlay.CurrentLayout with
                {
                    DashboardThemeId = TelemetryHudThemeIds.Formula,
                    ShowClassicLapHud = false,
                    ShowFormulaLapHud = true,
                    FormulaLapHudAttachedToDashboard = false,
                    DashboardWidgets = DashboardWidgetLayoutSettings.Default,
                    LapHudAttachedToDashboard = false
                }, CancellationToken.None);
                lapAnalysis.SetDeltaOptions(new(Continuous: true, Comparison: LapDeltaComparison.PerformanceIndexBest));
                await overlay.AttachAsync(new FormulaDemoDashboard(moduleManager.Modules.OfType<DashboardModule>().Single()), CancellationToken.None);
            }
            recorder = new TelemetryRecorderController(
                telemetry,
                directories,
                store,
                source.Kind,
                lapAnalysis,
                message => log.Write(message));
            await recorder.InitializeAsync(CancellationToken.None);
            footprints = new FootprintRecorder(telemetry, store, directories, source.Kind, message => log.Write(message));
            await footprints.InitializeAsync();
            var windowProfileStore = startupProfileStore;
            if (captureDirectory is not null)
            {
                windowProfileStore = new StartupProfileStore(Path.Combine(captureDirectory, "qa-startup-profile.json"));
                windowProfileStore.Save(startupProfile with { Language = AppLocalization.CurrentLanguage, DataDirectory = directories.Root });
            }
            else if (formulaDemo)
            {
                windowProfileStore = new StartupProfileStore(Path.Combine(directories.Root, "demo-startup-profile.json"));
                windowProfileStore.Save(startupProfile with { Language = AppLocalization.CurrentLanguage, DataDirectory = directories.Root });
            }
            var mainWindow = new MainWindow(
                moduleManager,
                telemetry,
                overlay,
                store,
                directories,
                recorder,
                source.Kind,
                updateManager,
                diagnosticCapture,
                moduleActivation,
                windowProfileStore,
                trackCatalogUpdates: trackCatalogUpdates,
                footprints: footprints);
            MainWindow = mainWindow;
            MainWindow.Closing += OnMainWindowClosing;
            if (formulaDemo && captureDirectory is null)
            {
                var hudDemo = new FormulaHudDemoWindow(overlay, lapAnalysis, ShowMainWindow, () => ExitApplication(), (DrivingDemoTelemetrySource)source);
                hudDemo.Show();
            }
            else MainWindow.Show();
            var startupActivation = associatedFilePath is null ? null : Dispatcher.InvokeAsync(
                () => mainWindow.OpenAssociatedFileAsync(associatedFilePath),
                System.Windows.Threading.DispatcherPriority.Background).Task.Unwrap();
            trayIcon = new TrayIconService(
                () => SourceModeText(source.Kind),
                () => telemetry.Diagnostics.ListenAddress,
                ShowMainWindow,
                () => ExitApplication());
            if (!isolatedData) mainWindow.ObserveWhatsNewStartup(existingInstallation);
            if (captureDirectory is null && recordSeconds is null)
                _ = mainWindow.CheckStartupUpdatesAsync(checkVehicleNames: !formulaDemo, startupActivation: startupActivation);
            if (captureDirectory is not null)
            {
                _ = CaptureQaAsync(
                    captureDirectory,
                    captureDriftQa,
                    captureDriftOnlyQa,
                    captureEstateQa,
                    captureEstateRaceQa,
                    captureEstateRaceFinishedQa,
                    captureEstateRaceChequeredQa,
                    e.Args.Contains("--capture-analysis-qa", StringComparer.OrdinalIgnoreCase) && explicitDataRoot is not null,
                    e.Args.Contains("--capture-map-qa", StringComparer.OrdinalIgnoreCase) && explicitDataRoot is not null
                        ? e.Args.Select((arg, i) => (arg, i)).Where(p => p.arg == "--map-package" && p.i + 1 < e.Args.Length).Select(p => e.Args[p.i + 1]).ToArray() : null,
                    e.Args.Contains("--capture-map-summary-qa", StringComparer.OrdinalIgnoreCase) && explicitDataRoot is not null,
                    e.Args.Contains("--capture-seasonal-qa", StringComparer.OrdinalIgnoreCase) && explicitDataRoot is not null);
            }
            else if (recordSeconds is not null) _ = AutoRecordAndExitAsync(recordSeconds.Value);
        }
        catch (Exception exception)
        {
            AppDialog.Show(
                AppLocalization.Format("app.startupErrorMessage", "LazyForza 无法启动。\n\n{0}", exception),
                AppLocalization.Text("app.startupError", "启动错误"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ExitApplication(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (store is not null && overlay is not null)
        {
            store.SetAppSetting("overlay.layout", JsonSerializer.Serialize(overlay.CurrentLayout));
        }

        if (footprints is not null) await footprints.DisposeAsync();
        if (recorder is not null) await recorder.DisposeAsync();
        if (moduleManager is not null) await moduleManager.DisposeAsync();
        if (diagnosticCapture is not null) await diagnosticCapture.DisposeAsync();
        if (telemetry is not null) await telemetry.DisposeAsync();
        overlay?.Dispose();
        trayIcon?.Dispose();
        singleInstance?.Dispose();
        updateManager?.Dispose();
        store?.Dispose();
        log?.Dispose();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        exitRequested = true;
        base.OnSessionEnding(e);
    }

    internal static void RequestExit() =>
        ((App)Current).ExitApplication();

    internal static void RequestRestart() =>
        ((App)Current).RestartApplication();

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (exitRequested) return;
        if (exitPending) { e.Cancel = true; return; }
        if ((startupProfileStore?.Load() ?? startupProfile).CloseBehavior ==
            MainWindowCloseBehavior.ExitApplication)
        {
            e.Cancel = true;
            ExitApplication();
            return;
        }
        e.Cancel = true;
        MainWindow.Hide();
        if (!minimizedNoticeShown)
        {
            trayIcon?.ShowMinimizedNotice();
            minimizedNoticeShown = true;
        }
    }

    private void ShowMainWindow()
    {
        if (MainWindow is null) return;
        if (!MainWindow.IsVisible) MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized)
            MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
        MainWindow.Topmost = true;
        MainWindow.Topmost = false;
        MainWindow.Focus();
    }

    private void ActivateExistingInstance(IReadOnlyList<string> arguments)
    {
        if (MainWindow is not MainWindow mainWindow) return;
        var associatedFilePath = AssociatedFilePath(arguments);
        if (associatedFilePath is not null)
            _ = mainWindow.OpenAssociatedFileAsync(associatedFilePath);
    }

    private async void ExitApplication(int exitCode = 0)
    {
        if (exitRequested || exitPending) return;
        exitPending = true;
        if (MainWindow is MainWindow mainWindow)
        {
            mainWindow.IsEnabled = false;
            await mainWindow.FlushSettingsAsync();
            try { await mainWindow.StopEstatePeerAsync(); }
            catch (Exception exception)
            {
                // Cleanup already closes the control pipe; a failed leave must not strand app exit.
                log?.Write($"Peer host shutdown failed: {exception.GetType().Name}");
            }
        }
        exitRequested = true;
        if (footprints is not null) { await footprints.DisposeAsync(); footprints = null; }
        Shutdown(exitCode);
    }

    private void RestartApplication()
    {
        if (exitRequested) return;
        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
                throw new InvalidOperationException("The current executable path is unavailable.");
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add("--restart-parent");
            startInfo.ArgumentList.Add(
                Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var argument in startupArguments)
                startInfo.ArgumentList.Add(argument);
            if (Process.Start(startInfo) is null)
                throw new InvalidOperationException("The restart process could not be created.");
            ExitApplication();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            var message = AppLocalization.Format(
                "settings.app.restartFailedMessage",
                "无法重启 LazyForza。请稍后手动关闭并重新打开。\n\n{0}",
                exception.Message);
            if (MainWindow?.IsVisible == true)
                AppDialog.Show(
                    MainWindow,
                    message,
                    AppLocalization.Text("settings.app.restartFailedTitle", "无法重启"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            else
                AppDialog.Show(
                    message,
                    AppLocalization.Text("settings.app.restartFailedTitle", "无法重启"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
        }
    }

    private static void WaitForRestartParent(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count - 1; index++)
        {
            if (!arguments[index].Equals("--restart-parent", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(arguments[index + 1], out var processId) ||
                processId == Environment.ProcessId)
                continue;
            try
            {
                using var parent = Process.GetProcessById(processId);
                _ = parent.WaitForExit(30_000);
            }
            catch (ArgumentException)
            {
                // The previous process has already exited.
            }
            return;
        }
    }

    internal static string[] ArgumentsForRestart(IReadOnlyList<string> arguments)
    {
        var result = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].Equals("--restart-parent", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < arguments.Count) index++;
                continue;
            }
            result.Add(arguments[index]);
        }
        return [.. result];
    }

    private static string SourceModeText(TelemetrySourceKind kind) => kind switch
    {
        TelemetrySourceKind.Live => "Live",
        TelemetrySourceKind.Replay => "Replay",
        TelemetrySourceKind.Simulator => "Simulator",
        _ => kind.ToString()
    };

    private static string? ReplayPath(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].StartsWith("--replay=", StringComparison.OrdinalIgnoreCase)) return arguments[index][9..];
            if (arguments[index].Equals("--replay", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Count) return arguments[index + 1];
        }
        return null;
    }

    private static string? CaptureDirectory(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].StartsWith("--capture-qa=", StringComparison.OrdinalIgnoreCase)) return arguments[index][13..];
            if (arguments[index].Equals("--capture-qa", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Count) return arguments[index + 1];
        }
        return null;
    }

    private static int? AutoRecordSeconds(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            string? value = null;
            if (arguments[index].StartsWith("--auto-record-seconds=", StringComparison.OrdinalIgnoreCase)) value = arguments[index][22..];
            else if (arguments[index].Equals("--auto-record-seconds", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Count) value = arguments[index + 1];
            if (int.TryParse(value, out var seconds) && seconds is >= 1 and <= 600) return seconds;
        }
        return null;
    }

    private static string? DataRoot(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
                return arguments[index][11..];
            if (arguments[index].Equals("--data-dir", StringComparison.OrdinalIgnoreCase) &&
                index + 1 < arguments.Count)
                return arguments[index + 1];
        }

        return Environment.GetEnvironmentVariable("LAZYFORZA_DATA_DIR");
    }

    private static string? InitializationCaptureDirectory(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].StartsWith("--capture-initialization-qa=", StringComparison.OrdinalIgnoreCase))
                return arguments[index][28..];
            if (arguments[index].Equals("--capture-initialization-qa", StringComparison.OrdinalIgnoreCase) &&
                index + 1 < arguments.Count)
                return arguments[index + 1];
        }

        return null;
    }

    private static string? LanguageOverride(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            string? value = null;
            if (arguments[index].StartsWith("--language=", StringComparison.OrdinalIgnoreCase))
                value = arguments[index][11..];
            else if (arguments[index].Equals("--language", StringComparison.OrdinalIgnoreCase) &&
                     index + 1 < arguments.Count)
                value = arguments[index + 1];
            if (AppLocalization.IsSupported(value)) return value;
        }

        return null;
    }

    private static void EnsureWindowLocalization()
    {
        if (localizationHandlerRegistered) return;
        localizationHandlerRegistered = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window { Content: DependencyObject content })
                    AppLocalization.ApplyTo(content);
            }));
    }

    internal static string? AssociatedFilePath(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            string? candidate = null;
            if (arguments[index].StartsWith("--open=", StringComparison.OrdinalIgnoreCase))
                candidate = arguments[index][7..];
            else if (arguments[index].Equals("--open", StringComparison.OrdinalIgnoreCase) &&
                     index + 1 < arguments.Count)
                candidate = arguments[index + 1];
            else if (!arguments[index].StartsWith("--", StringComparison.Ordinal) &&
                     Path.HasExtension(arguments[index]))
                candidate = arguments[index];
            if (candidate is null) continue;
            var extension = Path.GetExtension(candidate);
            if (extension.Equals(".lfzlap", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".lfzestate", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".lfztelemetry", StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        return null;
    }

    private static bool SkipInitialization(IReadOnlyList<string> arguments) =>
        arguments.Any(argument =>
            argument.Equals("--skip-initialization", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("--demo", StringComparison.OrdinalIgnoreCase) ||
            argument.StartsWith("--capture-", StringComparison.OrdinalIgnoreCase) ||
            argument.StartsWith("--auto-record-seconds", StringComparison.OrdinalIgnoreCase));

    private static string ApplicationVersion()
        => ApplicationVersionInfo.Display;

    private async Task AutoRecordAndExitAsync(int seconds)
    {
        try
        {
            await recorder!.StartAsync(CancellationToken.None);
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            await recorder.StopAsync(CancellationToken.None);
            log?.Write($"QA automatic recording completed: {recorder.CurrentPath}");
        }
        finally
        {
            ExitApplication();
        }
    }

    private async Task CaptureQaAsync(
        string directory,
        bool captureDriftQa,
        bool captureDriftOnlyQa,
        bool captureEstateQa,
        bool captureEstateRaceQa,
        bool captureEstateRaceFinishedQa,
        bool captureEstateRaceChequeredQa,
        bool captureAnalysisQa = false,
        string[]? mapQaPackages = null,
        bool captureMapSummaryQa = false,
        bool captureSeasonalQa = false)
    {
        try
        {
            await Task.Delay(1800);
            if (captureSeasonalQa)
            {
                await ((MainWindow)MainWindow).CaptureSeasonalQaAsync(directory);
                return;
            }
            if (captureMapSummaryQa)
            {
                await ((MainWindow)MainWindow).CaptureMapSummaryQaAsync(directory);
                return;
            }
            if (mapQaPackages is not null)
            {
                await ((MainWindow)MainWindow).CaptureMapQaAsync(directory, mapQaPackages);
                return;
            }
            if (captureAnalysisQa)
            {
                await ((MainWindow)MainWindow).CaptureAnalysisQaAsync(directory);
                return;
            }
            if (captureEstateQa)
            {
                await ((MainWindow)MainWindow).CaptureEstateQaAsync(directory);
                return;
            }
            if (captureEstateRaceQa)
                await ((MainWindow)MainWindow).CaptureEstateRacePageQaAsync(directory);
            var original = overlay!.CurrentLayout;
            foreach (var size in new[] { (Width: 1280d, Height: 720d), (Width: 1920d, Height: 1080d), (Width: 2560d, Height: 1440d) })
            {
                var captureLayout = original with
                {
                    Left = 0,
                    Top = captureDriftQa ? size.Height * 0.22 : 0,
                    Width = size.Width,
                    Height = size.Height,
                    Scale = captureDriftQa ? 0.50 : 1,
                    LapHudLeft = 0,
                    LapHudTop = 0,
                    LapHudScale = 1,
                    LapHudAttachedToDashboard = false,
                    DriftHudLeft = captureDriftQa
                        ? size.Width * 0.50
                        : 0,
                    DriftHudTop = captureDriftQa
                        ? size.Height * 0.10
                        : 0,
                    DriftHudScale = captureDriftQa
                        ? 0.50
                        : captureDriftOnlyQa
                            ? 1
                            : original.DriftHudScale,
                    EstateRaceWidgets = captureEstateRaceQa
                        ? EstateRaceHudLayoutSettings.Default
                        : original.EstateRaceWidgets,
                    EstateRaceHudLeft = captureEstateRaceQa ? 0 : original.EstateRaceHudLeft,
                    EstateRaceHudTop = captureEstateRaceQa ? 0 : original.EstateRaceHudTop,
                    EstateRaceHudWidth = captureEstateRaceQa ? size.Width : original.EstateRaceHudWidth,
                    EstateRaceHudHeight = captureEstateRaceQa ? size.Height : original.EstateRaceHudHeight
                };
                await overlay.SetLayoutAsync(
                    captureLayout,
                    CancellationToken.None);
                await Task.Delay(captureEstateRaceChequeredQa ? 900 : 220);
                await overlay.CapturePngAsync(
                    Path.Combine(
                        directory,
                        captureEstateRaceFinishedQa
                            ? $"hud-{size.Width:0}x{size.Height:0}-estate-finished.png"
                            : captureEstateRaceChequeredQa
                                ? $"hud-{size.Width:0}x{size.Height:0}-estate-chequered.png"
                            : $"hud-{size.Width:0}x{size.Height:0}-demo.png"),
                    CancellationToken.None,
                    previewDrift: captureDriftQa || captureDriftOnlyQa,
                    previewEstateRace: captureEstateRaceQa,
                    previewEstateRaceFinished: captureEstateRaceFinishedQa,
                    previewEstateRaceChequered: captureEstateRaceChequeredQa);
            }
            await overlay.SetLayoutAsync(original, CancellationToken.None);
        }
        catch (Exception exception)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "qa-error.txt"), exception.ToString());
        }
        finally
        {
            ExitApplication();
        }
    }

    private static OverlayLayout DeserializeLayout(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return LazyForzaDefaults.CreateOverlayLayout();
        try { return JsonSerializer.Deserialize<OverlayLayout>(json) ?? LazyForzaDefaults.CreateOverlayLayout(); }
        catch (JsonException) { return LazyForzaDefaults.CreateOverlayLayout(); }
    }

    private static async ValueTask EnsureDemoVehicleProfilesAsync(LazyForzaStore store)
    {
        var streetFingerprint = new VehicleProfileFingerprint(
            6001, 6, 917, 2, 8, 8_500,
            "g4_136-g5_106-g6_86",
            "p80_t61_r7000");
        var raceFingerprint = streetFingerprint with
        {
            GearSlopeSignature = "g4_144-g5_112-g6_91",
            CurveSignature = "p86_t65_r7200"
        };

        static ShiftLearningSnapshot Snapshot(
            VehicleProfileFingerprint fingerprint,
            double confidence,
            double powerMultiplier) => new(
                LearningState.Ready,
                1,
                confidence,
                fingerprint,
                Enumerable.Range(0, 10)
                    .Select(index =>
                    {
                        var rpm = 3_000 + index * 500;
                        var torque = Math.Max(420, 650 - Math.Abs(rpm - 5_500) * 0.035);
                        return new EngineCurveBin(
                            rpm, 24,
                            torque * rpm * (2 * Math.PI / 60) * powerMultiplier,
                            torque * powerMultiplier,
                            13.5,
                            3,
                            confidence);
                    })
                    .ToArray(),
                [
                    new GearModel(4, 136 * powerMultiplier, 48, confidence),
                    new GearModel(5, 106 * powerMultiplier, 48, confidence),
                    new GearModel(6, 86 * powerMultiplier, 48, confidence)
                ],
                [
                    new ShiftTarget(4, 5, 7_400, 7_050, 5_770, confidence, false),
                    new ShiftTarget(5, 6, 7_250, 6_900, 5_885, confidence, false)
                ],
                new Dictionary<string, int>(),
                AppLocalization.Text("demo.vehicle.ready", "示例调校已就绪。"))
            {
                AcceptedSamples = 480,
                ReadyBins = 10,
                RequiredBins = 10,
                ReadyGears = 3,
                Guidance = AppLocalization.Text(
                    "demo.vehicle.guidance",
                    "这是隔离 Demo 数据，仅用于检查车辆配置管理界面。")
            };

        await store.SaveShiftLearningAsync(
            Snapshot(streetFingerprint, 0.91, 1),
            CancellationToken.None);
        await store.SaveShiftLearningAsync(
            Snapshot(raceFingerprint, 0.87, 1.06),
            CancellationToken.None);

        var streetId = VehicleProfileIdentity.Create(streetFingerprint);
        var raceId = VehicleProfileIdentity.Create(raceFingerprint);
        store.RenameVehicleProfile(
            streetId,
            AppLocalization.Text("demo.vehicle.streetTune", "公路调校（Demo）"));
        store.RenameVehicleProfile(
            raceId,
            AppLocalization.Text("demo.vehicle.raceTune", "赛事调校（Demo）"));
        store.SetShiftRecommendationsEnabled(raceId, false);
    }

    private sealed record ModuleContext(
        ITelemetryFeed Telemetry,
        IHudHost Hud,
        IModuleSettingsStore Settings,
        IAnalysisStore AnalysisStore,
        Action<string> Log) : IModuleContext;
}

internal static class BuiltInModuleCatalog
{
    public static IReadOnlyList<ILazyForzaModule> Create(
        LazyForzaStore store,
        TelemetrySourceKind sourceKind,
        Func<OverlayLayout>? getOverlayLayout = null,
        Action<DiagnosticSignal>? diagnosticSink = null)
    {
        var dashboard = new DashboardModule();
        string PlayerCode() => PlayerIdentitySettings.Normalize(
            store.GetAppSetting(PlayerIdentitySettings.PlayerCodeSettingKey));
        var estate = new EstateCircuitModule(store, sourceKind, getOverlayLayout, PlayerCode);
        var estatePackages = new EstateTrackPackageService(
            store,
            typeof(BuiltInModuleCatalog).Assembly.GetName().Version?.ToString(3) ?? "development");
        Guid? identityTrackId = null;
        DateTimeOffset? identityTrackUpdatedAt = null;
        DateTimeOffset? identityDefinitionUpdatedAt = null;
        EstateTrackPackageIdentity? identity = null;
        var estateRace = new EstateRaceModule(() =>
        {
            var track = estate.ActiveTrack;
            var definition = estate.ActiveDefinition;
            if (track is null || definition is null) return null;
            var state = estate.State;
            var completed = estate.LastCompletedLap;
            if (identityTrackId != track.Id || identityTrackUpdatedAt != track.UpdatedAt ||
                identityDefinitionUpdatedAt != definition.UpdatedAt)
            {
                identity = estatePackages.Identify(track.Id);
                identityTrackId = track.Id;
                identityTrackUpdatedAt = track.UpdatedAt;
                identityDefinitionUpdatedAt = definition.UpdatedAt;
            }
            return new EstateRaceTrackContext(
                track,
                definition,
                state.CurrentLapSeconds,
                state.CompletedLaps,
                estate.ActiveCurrentSector,
                state.IsTimingActive,
                completed is null
                    ? null
                    : new EstateCompletedLapEvent(
                        completed.EventId,
                        completed.LapNumber,
                        completed.LapSeconds,
                        completed.SectorSeconds,
                        completed.IsValid,
                        completed.InvalidReason,
                        completed.IsBestLapEligible),
                estate.ActiveSectorCount,
                identity?.TrackFingerprintSha256,
                estate.ActiveSectors);
        }, null,

        () => dashboard.Learning.Fingerprint,
        track => store.LoadEstateStrategySamples(track),
        sample => store.SaveEstateStrategySample(sample),
        PlayerCode,
        sessionTimingControl: (trackId, enabled, invalidate, info) =>
        {
            if (!enabled) estate.PauseTimingForEstateRace();
            else if (!estate.State.IsTimingActive || estate.AnalysisSessionId != info?.Id)
                estate.StartTiming(trackId, invalidate, info);
            else estate.SetEstateRaceInterventionInvalidation(invalidate);
        });
        return
        [
            dashboard,
            new LapAnalysisModule(store, sourceKind, getOverlayLayout, diagnosticSink, PlayerCode),
            estate,
            estateRace,
            new DriftDashboardModule()
        ];
    }
}
