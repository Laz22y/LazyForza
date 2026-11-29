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
    private readonly Func<bool, bool> reply;
    private readonly IntPtr gameHandle;
    private readonly double seconds;
    private readonly DateTimeOffset? expiresAt;
    private HwndSource? source;
    private bool yesRegistered;
    private bool noRegistered;

    internal SeasonalFinishWindow(SeasonalFinishPrompt prompt, SeasonalFinishHudSettings settings,
        ForzaHorizonWindowInfo target, bool reduceMotion, Func<bool, bool> reply, DateTimeOffset? expiresAt)
    {
        this.reply = reply;
        this.expiresAt = expiresAt;
        gameHandle = target.Handle;
        seconds = settings.Seconds;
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
        Height = SeasonalFinishHudSettings.CardHeight * settings.Scale;
        Opacity = settings.Opacity;
        var position = Position(settings, target);
        Left = position.X;
        Top = position.Y;
        surface = new(prompt)
        {
            Width = SeasonalFinishHudSettings.CardWidth, Height = SeasonalFinishHudSettings.CardHeight,
            ReduceMotion = reduceMotion || !SystemParameters.ClientAreaAnimation, ClipToBounds = true
        };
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
        if (SeasonExpired) return false;
        _ = new WindowInteropHelper(this).EnsureHandle();
        if (!UpdateVisibility()) return false;
        clock.Start();
        animation.Start();
        return true;
    }

    private bool SeasonExpired => expiresAt is { } end && DateTimeOffset.UtcNow >= end;

    internal static Point Position(SeasonalFinishHudSettings settings, ForzaHorizonWindowInfo target)
    {
        var x = target.PixelLeft / target.DpiScale;
        var y = target.PixelTop / target.DpiScale;
        var right = x + target.PixelWidth / target.DpiScale;
        var bottom = y + target.PixelHeight / target.DpiScale;
        var maxX = Math.Max(x, right - SeasonalFinishHudSettings.CardWidth * settings.Scale);
        var maxY = Math.Max(y, bottom - SeasonalFinishHudSettings.CardHeight * settings.Scale);
        return new(Math.Clamp(settings.Left ?? maxX - 32, x, maxX),
            Math.Clamp(settings.Top ?? y + (maxY - y) * .36, y, maxY));
    }

    private void Advance()
    {
        var t = clock.Elapsed.TotalSeconds;
        var lifetime = surface.State == SeasonalFinishState.Asking ? seconds
            : surface.State == SeasonalFinishState.Saved ? 1.12 : .72;
        if (t >= lifetime || surface.State == SeasonalFinishState.Asking && SeasonExpired) { Close(); return; }
        if (!UpdateVisibility()) { Close(); return; }
        if (!IsVisible) return;
        if (!surface.ReduceMotion) surface.Opacity = Math.Min(1, (lifetime - t) / .19);
        surface.Elapsed = t;
        surface.FractionLeft = Math.Max(0, 1 - t / seconds);
        surface.InvalidateVisual();
    }

    private bool UpdateVisibility()
    {
        if (gameHandle != IntPtr.Zero && gameHandle != GetForegroundWindow())
        {
            Unregister();
            if (IsVisible) Hide();
            return true;
        }

        if (surface.State == SeasonalFinishState.Asking && !yesRegistered && source is not null)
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
        if (surface.State != SeasonalFinishState.Asking || clock.Elapsed.TotalSeconds >= seconds || SeasonExpired ||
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
