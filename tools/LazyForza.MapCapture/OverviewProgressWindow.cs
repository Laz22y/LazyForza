using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace LazyForza.MapCapture;

internal sealed class OverviewProgressWindow : Window
{
    private readonly TextBlock label = new() { Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(10, 7, 10, 7) };
    public OverviewProgressWindow()
    {
        Width = 360; Height = 58; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowActivated = false; ShowInTaskbar = false; Focusable = false; Topmost = true; AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromRgb(26, 29, 35)); Content = label;
        label.Text = "正在登记地图\nF8 结束并查看总览";
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | (nint)0x08000020);
        };
    }

    internal static PixelRect? FindSpace(CaptureProfile profile, int width, int height) =>
        MapRegions.Subtract([new(0, 0, profile.Width, profile.Height)], [profile.Crop, profile.MapGuard])
            .Where(r => r.Width >= width + 16 && r.Height >= height + 16).OrderBy(r => r.Y).ThenBy(r => r.X)
            .Select(r => new PixelRect(r.X + 8, r.Y + 8, width, height)).FirstOrDefault();

    public void ShowOutsideMap(NativeGame game, CaptureProfile profile)
    {
        var screen = game.NoticeCoordinates();
        var place = FindSpace(profile, (int)Math.Ceiling(Width * screen.Scale), (int)Math.Ceiling(Height * screen.Scale));
        if (place is null) return;
        Left = (screen.X + place.X) / screen.Scale; Top = (screen.Y + place.Y) / screen.Scale;
        Show();
        SetWindowPos(new WindowInteropHelper(this).Handle, new nint(-1), screen.X + place.X, screen.Y + place.Y,
            place.Width, place.Height, 0x0010);
    }

    public void Update(OverviewProgress progress)
    {
        label.Text = progress.State == "reconnecting"
            ? "正在重新定位，暂未加入新画面\n" + progress.Detail
            : $"已记录 {progress.Saved} 幅 · 总览 {progress.Width} × {progress.Height}\n继续移动地图 · F8 结束";
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
