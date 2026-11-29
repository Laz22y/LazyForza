using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Overlay;

namespace LazyForza.IntegrationTests;

[TestClass]
public sealed class OverlayWindowInteropTests
{
    private const int ExtendedStyle = -20;
    private const long WsExTopmost = 0x8;
    private const uint KeepBoundsAndActivation = 0x13;
    private static readonly OverlayLayout TestLayout = new(Left: -20000, Top: -20000, Width: 480, Height: 270);

    [TestMethod]
    public void ApplyingLayoutRecoversLostTopmostWithoutMovingOrActivatingHud() => WpfTestHost.Run(() =>
    {
        var window = ShowHud();
        var hwnd = new WindowInteropHelper(window).Handle;
        var before = Bounds(hwnd);
        Demote(hwnd);

        window.ApplyLayout(TestLayout);

        AssertOverlayStyles(hwnd);
        Assert.AreEqual(before, Bounds(hwnd));
    });

    [TestMethod]
    public void NativeZOrderChangeRestoresTopmostWhileHudIsVisible() => WpfTestHost.Run(() =>
    {
        var window = ShowHud();
        var hwnd = new WindowInteropHelper(window).Handle;
        var before = Bounds(hwnd);
        Demote(hwnd);

        DrainDispatcher();

        AssertOverlayStyles(hwnd);
        Assert.AreEqual(before, Bounds(hwnd));
    });

    [TestMethod]
    public void LayoutEditKeepsHudHiddenUntilShownAndRestoresNativeTopmost() => WpfTestHost.Run(() =>
    {
        var window = ShowHud();
        var hwnd = new WindowInteropHelper(window).Handle;
        window.Hide();
        Demote(hwnd);
        window.ApplyLayout(TestLayout);
        DrainDispatcher();
        Assert.IsFalse(IsWindowVisible(hwnd));
        Assert.AreEqual(0L, Styles(hwnd) & WsExTopmost);

        window.Show();
        DrainDispatcher();

        Assert.IsTrue(IsWindowVisible(hwnd));
        AssertOverlayStyles(hwnd);
    });

    private static TelemetryOverlayWindow ShowHud()
    {
        var window = new TelemetryOverlayWindow(() => [], TestLayout);
        window.Show();
        DrainDispatcher();
        AssertOverlayStyles(new WindowInteropHelper(window).Handle);
        return window;
    }

    private static void Demote(IntPtr hwnd)
    {
        Assert.IsTrue(SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, KeepBoundsAndActivation));
        Assert.AreEqual(0L, Styles(hwnd) & WsExTopmost, "The test must remove topmost at the Win32 level.");
    }

    private static void AssertOverlayStyles(IntPtr hwnd)
    {
        var styles = Styles(hwnd);
        Assert.AreNotEqual(0L, styles & WsExTopmost, "The HUD must be in the native topmost band.");
        Assert.AreEqual(styles, OverlayNativeStyles.Apply(styles), "The HUD must stay click-through and non-activating.");
        Assert.AreNotEqual(hwnd, GetForegroundWindow());
    }

    private static void DrainDispatcher() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static long Styles(IntPtr hwnd) => GetWindowLongPtr(hwnd, ExtendedStyle).ToInt64();

    private static (int Left, int Top, int Right, int Bottom) Bounds(IntPtr hwnd)
    {
        Assert.IsTrue(GetWindowRect(hwnd, out var bounds));
        return (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
