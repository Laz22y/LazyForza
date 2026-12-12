using System.Collections.Concurrent;
using System.Windows;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;

namespace LazyForza.Overlay;

public sealed class OverlayCoordinator : IHudHost, IDisposable
{
    private readonly ConcurrentDictionary<string, IHudContribution> contributions = new();
    private readonly object contributionSync = new();
    private IHudContribution[] orderedContributions = [];
    private TelemetryOverlayWindow? window;
    private SeasonalFinishWindow? seasonalFinish;
    private bool editingLayout;
    private OverlayLayout layout;
    private bool disposed;

    public OverlayCoordinator(OverlayLayout? initialLayout = null) =>
        layout = NormalizeLayout(initialLayout ?? new OverlayLayout());

    public OverlayLayout CurrentLayout => window?.CaptureLayout() ?? layout;
    public OverlayLayout TimingLayout => layout;

    public async ValueTask AttachAsync(IHudContribution contribution, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        lock (contributionSync)
        {
            contributions[contribution.Id] = contribution;
            RefreshContributionSnapshot();
        }
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureWindow();
            window!.InvalidateHud();
            if (!window.IsVisible) window.Show();
        });
    }

    public async ValueTask DetachAsync(string contributionId, CancellationToken cancellationToken)
    {
        lock (contributionSync)
        {
            contributions.TryRemove(contributionId, out _);
            RefreshContributionSnapshot();
        }
        if (Application.Current is null) return;
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;

        void UpdateWindow()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (window is null) return;
            if (contributions.IsEmpty)
            {
                layout = window.CaptureLayout();
                window.Close();
                window = null;
            }
            else
            {
                window.InvalidateHud();
            }
        }

        if (dispatcher.CheckAccess()) UpdateWindow();
        else
        {
            try { await dispatcher.InvokeAsync(UpdateWindow); }
            catch (TaskCanceledException) when (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) { }
        }
    }

    public async ValueTask SetLayoutAsync(OverlayLayout newLayout, CancellationToken cancellationToken)
    {
        layout = NormalizeLayout(newLayout);
        if (Application.Current is null) return;
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            window?.ApplyLayout(layout);
            if (seasonalFinish is { } popup && (popup.IsEnrollment ? layout.SeasonalFinishHud?.ShowTrackEnrollment != true :
                popup.IsPassive ? layout.SeasonalFinishHud?.ShowRaceSummary != true : layout.SeasonalFinishHud?.Enabled != true))
                popup.Close();
        });
    }

    public bool ShowSeasonalFinish(SeasonalFinishPrompt prompt, ForzaHorizonWindowInfo target,
        Func<bool, bool> reply, bool preview = false, DateTimeOffset? expiresAt = null)
    {
        if (disposed || editingLayout || seasonalFinish is { IsPassive: false }) return false;
        var settings = SeasonalFinishHudSettings.Normalize(layout.SeasonalFinishHud);
        if (!preview && !settings.Enabled) return false;
        seasonalFinish?.Close();
        return Present(new SeasonalFinishWindow(prompt with { ShowTimes = settings.ShowRaceSummary },
            settings, target, layout.ReduceMotion, reply, expiresAt));
    }

    public bool ShowRaceSummary(RaceTimingSummary summary, ForzaHorizonWindowInfo target,
        Func<bool>? canShow = null, bool preview = false)
    {
        if (disposed || editingLayout || seasonalFinish is { IsEnrollment: false }) return false;
        var settings = SeasonalFinishHudSettings.Normalize(layout.SeasonalFinishHud);
        if (!preview && !settings.ShowRaceSummary) return false;
        seasonalFinish?.Close();
        return Present(new SeasonalFinishWindow(null, settings, target, layout.ReduceMotion,
            null, null, summary, canShow));
    }

    public bool ShowEnrollment(EnrollmentPrompt prompt, ForzaHorizonWindowInfo target,
        Func<bool>? canShow = null, bool preview = false)
    {
        if (disposed || editingLayout || seasonalFinish is { IsEnrollment: false }) return false;
        var settings = SeasonalFinishHudSettings.Normalize(layout.SeasonalFinishHud);
        if (!preview && !settings.ShowTrackEnrollment) return false;
        seasonalFinish?.Close();
        return Present(new SeasonalFinishWindow(null, settings, target, layout.ReduceMotion, null, null,
            canShow: canShow, enrollment: prompt));
    }

    private bool Present(SeasonalFinishWindow popup)
    {
        popup.Closed += (_, _) => { if (ReferenceEquals(seasonalFinish, popup)) seasonalFinish = null; };
        seasonalFinish = popup;
        if (popup.TryPresent()) return true;
        popup.Close();
        return false;
    }

    public OverlayLayout? EditLayout(
        ForzaHorizonWindowInfo target,
        string? setupNotice = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Application.Current is null ||
            !Application.Current.Dispatcher.CheckAccess())
            throw new InvalidOperationException("Overlay layout editing must start on the UI thread.");

        var wasVisible = window?.IsVisible == true;
        seasonalFinish?.Close();
        editingLayout = true;
        window?.Hide();
        try
        {
            _ = ForzaHorizonWindow.TryActivate(target);
            var editor = new OverlayLayoutEditorWindow(
                GetContributionSnapshot,
                layout,
                target,
                setupNotice);
            var accepted = editor.ShowDialog() == true;
            if (!accepted || editor.Result is not { } result) return null;
            layout = NormalizeLayout(result);
            return layout;
        }
        finally
        {
            editingLayout = false;
            if (window is not null)
            {
                window.ApplyLayout(layout);
                if (wasVisible) window.Show();
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        seasonalFinish?.Close();
        if (window is not null)
        {
            layout = window.CaptureLayout();
            window.Close();
            window = null;
        }
    }

    public async ValueTask CapturePngAsync(
        string path,
        CancellationToken cancellationToken,
        bool previewDrift = false,
        bool previewEstateRace = false,
        bool previewEstateRaceFinished = false,
        bool previewEstateRaceChequered = false)
    {
        if (Application.Current is null) throw new InvalidOperationException("WPF application is not running.");
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureWindow();
            var bounds = OverlayLayoutGeometry.UnionBounds(layout);
            window!.CapturePng(
                path,
                bounds.Width,
                bounds.Height,
                previewDrift,
                previewEstateRace,
                previewEstateRaceFinished,
                previewEstateRaceChequered);
        });
    }

    public static SeasonalFinishPrompt ChampionshipPreview()
    {
        var english = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";
        return new(english ? "Sports Day" : "运动会",
            english ? "Seasonal championship · Road" : "季节锦标赛 · 公路", "公路",
            [
                new(english ? "Coastline Sprint" : "海岸线冲刺赛", new(true, 134.386, false)),
                new(english ? "Yukimi Circuit" : "雪见环道赛", new(false, 68.521, true)),
                new(english ? "Festival Sprint" : "嘉年华冲刺赛", new(true, 151.094, false))
            ], 5);
    }

    public static void CaptureSeasonalFinishPng(string path, bool saved = false, SeasonalFinishPrompt? sample = null)
    {
        var surface = SeasonalFinishSurface.PreviewChampionship(sample ?? ChampionshipPreview());
        if (saved)
        {
            surface.State = SeasonalFinishState.Saved;
            surface.Elapsed = .46;
        }
        CapturePostRacePng(path, surface);
    }

    public static RaceTimingSummary RaceSummaryPreview() => new(
        OverlayTextLocalization.Text("雪见环道赛"), TrackLayoutKind.Circuit, 3, 64.183, 63.272,
        4, 800, LapDeltaComparison.ClassBest, 63.700, 62.783, [65.410, 63.272, 64.183], new(2, 6, .314, false));

    public static void CaptureRaceSummaryPng(string path, RaceTimingSummary? summary = null, bool combined = false)
    {
        var surface = SeasonalFinishSurface.Preview(summary ?? RaceSummaryPreview(), combined);
        CapturePostRacePng(path, surface);
    }

    public static void CaptureEnrollmentPng(string path, EnrollmentPrompt prompt) =>
        CapturePostRacePng(path, SeasonalFinishSurface.EnrollmentPreview(prompt));

    private static void CapturePostRacePng(string path, SeasonalFinishSurface surface)
    {
        surface.Measure(new Size(surface.Width, surface.Height));
        surface.Arrange(new Rect(0, 0, surface.Width, surface.Height));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)surface.Width, (int)surface.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(path);
        encoder.Save(stream);
    }

    private void EnsureWindow()
    {
        if (window is not null) return;
        window = new TelemetryOverlayWindow(GetContributionSnapshot, layout);
    }

    private IReadOnlyList<IHudContribution> GetContributionSnapshot() =>
        Volatile.Read(ref orderedContributions);

    private void RefreshContributionSnapshot() =>
        Volatile.Write(
            ref orderedContributions,
            contributions.Values.OrderBy(item => item.ZIndex).ToArray());

    private static OverlayLayout NormalizeLayout(OverlayLayout value) =>
        OverlayLayoutGeometry.Normalize(value) with
        {
            ClickThrough = true,
            IsLocked = true
        };
}
