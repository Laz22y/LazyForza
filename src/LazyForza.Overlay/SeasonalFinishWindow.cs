using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using LazyForza.Domain;

namespace LazyForza.Overlay;

internal sealed class SeasonalFinishWindow : Window
{
    private const int HotkeyMessage = 0x0312;
    private const int ExStyle = -20;
    private const int Yes = 0x4C1;
    private const int No = 0x4C2;
    private const uint NoRepeat = 0x4000;
    private readonly SeasonalFinishSurface surface;
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer animation = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(28) };
    private readonly Func<bool, bool>? reply;
    private readonly Func<bool>? canShow;
    private readonly IntPtr gameHandle;
    private readonly double seconds;
    private readonly DateTimeOffset? expiresAt;
    private HwndSource? source;
    private bool yesRegistered;
    private bool noRegistered;

    internal bool IsPassive => reply is null;
    internal bool IsEnrollment { get; }

    internal SeasonalFinishWindow(SeasonalFinishPrompt? prompt, SeasonalFinishHudSettings settings,
        ForzaHorizonWindowInfo target, bool reduceMotion, Func<bool, bool>? reply, DateTimeOffset? expiresAt,
        RaceTimingSummary? summary = null, Func<bool>? canShow = null, EnrollmentPrompt? enrollment = null)
    {
        this.reply = reply;
        this.expiresAt = expiresAt;
        this.canShow = canShow;
        IsEnrollment = enrollment is not null;
        gameHandle = target.Handle;
        seconds = IsEnrollment ? 4 : reply is null ? 6 : settings.Seconds;
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Width = SeasonalFinishHudSettings.CardWidth * settings.Scale;
        surface = new(prompt, summary, enrollment)
        {
            Width = SeasonalFinishHudSettings.CardWidth,
            ReduceMotion = reduceMotion || !SystemParameters.ClientAreaAnimation, ClipToBounds = true
        };
        var height = surface.PanelHeight;
        surface.Height = height;
        Height = height * settings.Scale;
        Opacity = settings.Opacity;
        var position = Position(settings, target, height);
        Left = position.X;
        Top = position.Y;
        Content = new Viewbox { Child = surface };
        animation.Tick += (_, _) => Advance();
        SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            var handle = source.Handle;
            _ = SetWindowLong(handle, ExStyle, new IntPtr(OverlayNativeStyles.Apply(GetWindowLong(handle, ExStyle).ToInt64())));
            _ = SetWindowPos(handle, new IntPtr(-1), (int)Math.Round(position.X * target.DpiScale),
                (int)Math.Round(position.Y * target.DpiScale), 0, 0, 0x0011);
            source.AddHook(WindowMessage);
        };
        Closed += (_, _) =>
        {
            animation.Stop();
            Unregister();
            source?.RemoveHook(WindowMessage);
            source = null;
        };
    }

    internal bool TryPresent()
    {
        if (SeasonExpired || canShow?.Invoke() == false) return false;
        _ = new WindowInteropHelper(this).EnsureHandle();
        if (!UpdateVisibility()) return false;
        clock.Start();
        animation.Start();
        return true;
    }

    private bool SeasonExpired => expiresAt is { } end && DateTimeOffset.UtcNow >= end;

    internal static double LayoutHeight(SeasonalFinishHudSettings settings) => settings.Enabled
        ? SeasonalFinishSurface.ThreeStageHeight : SeasonalFinishHudSettings.CardHeight;

    internal static Point Position(SeasonalFinishHudSettings settings, ForzaHorizonWindowInfo target, double height = 0)
    {
        var x = target.PixelLeft / target.DpiScale;
        var y = target.PixelTop / target.DpiScale;
        var right = x + target.PixelWidth / target.DpiScale;
        var bottom = y + target.PixelHeight / target.DpiScale;
        var maxX = Math.Max(x, right - SeasonalFinishHudSettings.CardWidth * settings.Scale);
        // Reserve the tallest enabled card so a two-stage finish shares the same top edge.
        var maxY = Math.Max(y, bottom - Math.Max(height, LayoutHeight(settings)) * settings.Scale);
        return new(Math.Clamp(settings.Left ?? maxX - 32, x, maxX),
            Math.Clamp(settings.Top ?? y + (maxY - y) * .36, y, maxY));
    }

    private void Advance()
    {
        var t = clock.Elapsed.TotalSeconds;
        var lifetime = surface.State == SeasonalFinishState.Asking ? seconds
            : surface.State == SeasonalFinishState.Saved ? 1.12 : .72;
        if (t >= lifetime || surface.State == SeasonalFinishState.Asking && SeasonExpired ||
            canShow?.Invoke() == false) { Close(); return; }
        if (!UpdateVisibility()) { Close(); return; }
        if (!IsVisible) return;
        if (IsPassive && surface.ReduceMotion) return;
        if (!surface.ReduceMotion) surface.Opacity = Math.Min(1, (lifetime - t) / .19);
        surface.Elapsed = t;
        surface.FractionLeft = Math.Max(0, 1 - t / seconds);
        surface.InvalidateVisual();
    }

    private bool UpdateVisibility()
    {
        if (gameHandle != IntPtr.Zero && gameHandle != GetForegroundWindow())
        {
            if (IsPassive) return false;
            Unregister();
            if (IsVisible) Hide();
            return true;
        }

        if (!IsPassive && surface.State == SeasonalFinishState.Asking && !yesRegistered && source is not null)
        {
            yesRegistered = RegisterHotKey(source.Handle, Yes, NoRepeat, 0x77);
            noRegistered = RegisterHotKey(source.Handle, No, NoRepeat, 0x78);
            if (!yesRegistered || !noRegistered) return false;
        }
        if (!IsVisible) Show();
        return true;
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != HotkeyMessage || (wParam.ToInt32() is not (Yes or No))) return IntPtr.Zero;
        handled = true;
        if (reply is null || surface.State != SeasonalFinishState.Asking || clock.Elapsed.TotalSeconds >= seconds || SeasonExpired ||
            (gameHandle != IntPtr.Zero && gameHandle != GetForegroundWindow())) return IntPtr.Zero;
        Unregister();
        var completed = wParam.ToInt32() == Yes;
        // Let the host persist first. Only show the saved receipt after the write succeeds.
        if (!reply(completed) && completed) { Close(); return IntPtr.Zero; }
        surface.State = completed ? SeasonalFinishState.Saved : SeasonalFinishState.Declined;
        clock.Restart();
        Advance();
        return IntPtr.Zero;
    }

    private void Unregister()
    {
        if (source is null) return;
        if (yesRegistered) _ = UnregisterHotKey(source.Handle, Yes);
        if (noRegistered) _ = UnregisterHotKey(source.Handle, No);
        yesRegistered = noRegistered = false;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLong(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
