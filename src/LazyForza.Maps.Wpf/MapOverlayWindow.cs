using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace LazyForza.Maps.Wpf;

public sealed class MapOverlayWindow : Window
{
    private readonly TextBlock caption = new() { Foreground = Brushes.White, Margin = new(12, 8, 12, 8), FontSize = 12, Text = "等待遥测" };
    private HwndSource? source;
    public MapView Map { get; } = new();
    public bool ClickThrough { get; private set; } = true;
    public MapOverlayWindow()
    {
        Title = "LazyForza 地图验证 Overlay"; Width = 600; Height = 600; MinWidth = 280; MinHeight = 280;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResizeWithGrip; Topmost = true; ShowActivated = false; ShowInTaskbar = false;
        Focusable = false; UseLayoutRounding = true;
        var panel = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)) };
        DockPanel.SetDock(caption, Dock.Top); panel.Children.Add(caption); panel.Children.Add(Map);
        Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(32, 184, 207)), BorderThickness = new(1), Child = panel };
        caption.MouseLeftButtonDown += (_, e) => { if (!ClickThrough) { DragMove(); e.Handled = true; } };
        SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle); source.AddHook(Hook); ApplyStyles();
        };
        Closed += (_, _) => { source?.RemoveHook(Hook); Map.Attach(null); };
        var area = SystemParameters.WorkArea; Left = Math.Max(area.Left, area.Right - Width - 24); Top = area.Top + 40;
    }
    public void SetStatus(string text) => caption.Text = text;
    public void SetClickThrough(bool enabled) { ClickThrough = enabled; ApplyStyles(); }
    private void ApplyStyles()
    {
        if (source is null) return;
        const int index = -20;
        var style = GetWindowLongPtr(source.Handle, index).ToInt64() | 0x08000000 | 0x00000080; // NOACTIVATE, TOOLWINDOW
        style = ClickThrough ? style | 0x20 : style & ~0x20L;
        SetWindowLongPtr(source.Handle, index, new(style));
        SetWindowPos(source.Handle, new(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0020);
    }
    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0021) { handled = true; return new(3); } // MA_NOACTIVATE
        if (message == 0x0084 && ClickThrough) { handled = true; return new(-1); }
        return 0;
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
