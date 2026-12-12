using LazyForza.Seasonal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using static LazyForza.Seasonal.Visuals;

namespace LazyForza.SeasonalPreview;

public sealed class PreviewWindow : Window
{
    public Canvas DesignRoot { get; } = new() { Width = 1584, Height = 992, Background = Brush("#08121A") };
    public SeasonalPage Page { get; } = CreatePage();

    internal static SeasonalPage CreatePage()
    {
        var preferences = new SeasonalUnitPreferences(System.IO.Path.Combine(AppContext.BaseDirectory, "preview-settings.json"));
        var start = new DateTimeOffset(2026, 11, 16, 14, 30, 0, TimeSpan.FromHours(8));
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        return new(SeasonalCatalog.Bundled(), () => start + elapsed.Elapsed, preferences.Read(), preferences.Save, false,
            SeasonalCompletionLedger.InMemory(), new SeasonalCoverSource(AppContext.BaseDirectory, allowRemote: false));
    }
    public PreviewWindow()
    {
        Title = "LazyForza · 季节赛预览"; Width = 1440; Height = 902; MinWidth = 1100; MinHeight = 690;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        Background = Brush("#08121A"); Foreground = White; FontFamily = UiFont; FontSize = 14;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new(6), CornerRadius = new(0), GlassFrameThickness = new(0) });
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = DesignRoot };
        var bar = new Border { Background = Brush("#08121A"), BorderBrush = Brush("#263743"), BorderThickness = new(0, 0, 0, 1) };
        bar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) ToggleMaximize(); else if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        At(DesignRoot, bar, 0, 0, 1584, 51);
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/LazyForzaWordmark.png")), Stretch = Stretch.Uniform, IsHitTestVisible = false };
        At(DesignRoot, logo, 26, 10, 151, 27);
        var caption = Text("季节赛预览", 14, Muted); caption.IsHitTestVisible = false; At(DesignRoot, caption, 198, 9, 220, 30);
        var minimize = Button("—", () => WindowState = WindowState.Minimized); var maximize = Button("□", ToggleMaximize); var close = Button("×", Close);
        var x = 1434;
        foreach (var b in new[] { minimize, maximize, close }) { Flat(b); b.Background = Brushes.Transparent; b.BorderThickness = new(0); b.FontSize = 23; At(DesignRoot, b, x, 0, 50, 50); x += 50; }
        Sidebar();
        At(DesignRoot, Page.CreateViewport(), 261, 75, 1323, 917);
    }
    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Sidebar()
    {
        At(DesignRoot, new Border { Background = Brush("#080F17"), BorderBrush = Brush("#293C48"), BorderThickness = new(0, 0, 1, 0) }, 0, 51, 225, 941);
        (string Icon, string Label)[] entries = [("gauge", "概览"), ("layers", "模块"), ("flag", "当前比赛"), ("timer", "圈速分析"), ("play", "回放工作台"), ("target", "赛道"), ("layers", "地图"), ("car", "车辆与换挡"), ("trophy", "季节赛")];
        for (int i = 0; i < entries.Length; i++)
        {
            var selected = i == entries.Length - 1; var row = new Grid { Margin = new(15, 0, 12, 0) }; row.ColumnDefinitions.Add(new() { Width = new(41) }); row.ColumnDefinitions.Add(new());
            var symbol = Icon(entries[i].Icon, 24, selected ? White : Muted); symbol.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(symbol);
            var text = Text(entries[i].Label, 16, selected ? White : Muted, selected); Grid.SetColumn(text, 1); row.Children.Add(text);
            var panel = new Border { Background = selected ? Brush("#10232D") : Brushes.Transparent, CornerRadius = new(6), Child = row };
            At(DesignRoot, panel, 13, 67 + i * 53, 199, 47);
            if (selected) At(DesignRoot, new Border { Background = Cyan, CornerRadius = new(1) }, 13, 83 + i * 53, 3, 18);
        }
        At(DesignRoot, new Border { Background = Brush("#31424E") }, 25, 710, 177, 1);
        At(DesignRoot, Text("•  本地预览", 15, Muted), 27, 727, 170, 26);
        At(DesignRoot, Text("快速设置", 15), 27, 763, 170, 26);
        At(DesignRoot, Text("语音工程师", 15, Muted), 27, 799, 170, 26);
        At(DesignRoot, Text("HUD 换挡提示", 15, Muted), 27, 843, 170, 26);
        At(DesignRoot, Row(Icon("info", 25), Text("   关于", 16)), 27, 887, 170, 32);
        At(DesignRoot, Row(Icon("settings", 25), Text("   设置", 16)), 27, 938, 170, 32);
    }
}
