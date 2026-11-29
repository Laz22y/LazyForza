using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using LazyForza.Telemetry;

namespace LazyForza.App;

/// <summary>An explicit simulator-only viewing surface. The normal modules and real overlay render the HUD.</summary>
internal sealed class FormulaHudDemoWindow : AppWindow
{
    private readonly OverlayCoordinator overlay;
    private readonly LapAnalysisModule laps;
    private readonly Grid root = new();
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly TextBlock status;
    private bool positioning;

    internal FormulaHudDemoWindow(OverlayCoordinator overlay, LapAnalysisModule laps, Action openApplication, Action exit,
        DrivingDemoTelemetrySource? driving = null)
    {
        this.overlay = overlay;
        this.laps = laps;
        Title = "LazyForza · FORMULA · " + AppLocalization.Literal("模拟演示");
        ShowInTaskbar = true;
        Width = 1440; Height = 900; WindowState = WindowState.Maximized;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(10, 13, 18));
        Foreground = Brushes.White;
        Content = root;
        root.Children.Add(new DemoTrack());
        var panel = new StackPanel { Margin = new Thickness(32), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(new TextBlock { Text = "/", Foreground = new SolidColorBrush(Color.FromRgb(255, 48, 61)), FontSize = 32, FontWeight = FontWeights.Bold });
        heading.Children.Add(new TextBlock { Text = " FORMULA", FontSize = 30, FontStyle = FontStyles.Italic, FontWeight = FontWeights.Bold });
        panel.Children.Add(heading);
        panel.Children.Add(new TextBlock
        {
            Text = AppLocalization.Literal("模拟演示") + " · 60 Hz", FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(160, 169, 180)), Margin = new Thickness(0, 8, 0, 20)
        });
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        var liveDelta = new CheckBox
        {
            Content = AppLocalization.Text("delta.continuous", "连续实时 Delta"), IsChecked = laps.DeltaOptions.Continuous,
            Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center
        };
        RoutedEventHandler changeDelta = (_, _) => laps.SetDeltaOptions(laps.DeltaOptions with { Continuous = liveDelta.IsChecked == true });
        liveDelta.Checked += changeDelta;
        liveDelta.Unchecked += changeDelta;
        controls.Children.Add(liveDelta);
        var open = new Button { Content = AppLocalization.Literal("打开主程序"), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0) };
        open.Click += (_, _) => openApplication();
        controls.Children.Add(open);
        var close = new Button { Content = AppLocalization.Literal("结束演示"), Padding = new Thickness(12, 7, 12, 7) };
        close.Click += (_, _) => Close();
        controls.Children.Add(close);
        panel.Children.Add(controls);
        if (driving is not null)
        {
            var scenarios = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            var pace = new ComboBox { Width = 140, Margin = new Thickness(0, 0, 10, 0), SelectedIndex = 0 };
            foreach (var label in new[] { "自动轮换节奏", "进攻圈", "保守圈", "重刹练习" }) pace.Items.Add(AppLocalization.Literal(label));
            pace.SelectionChanged += (_, _) => driving.Pace = (DrivingDemoPace)pace.SelectedIndex;
            scenarios.Children.Add(pace);
            var pause = DemoButton("暂停", () => driving.TogglePause());
            statusTimer.Tick += (_, _) => pause.Content = AppLocalization.Literal(driving.IsPaused ? "继续" : "暂停");
            scenarios.Children.Add(pause);
            scenarios.Children.Add(DemoButton("倒带 3 秒", driving.Rewind));
            scenarios.Children.Add(DemoButton("新车辆 / 无参考首圈", driving.RestartWithNewVehicle));
            panel.Children.Add(scenarios);
        }
        status = new TextBlock { Margin = new Thickness(0, 18, 0, 0), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(135, 144, 156)) };
        panel.Children.Add(status);
        root.Children.Add(panel);
        statusTimer.Tick += (_, _) => status.Text = (driving is null ? "" : DrivingStatus(driving) + "\n")
            + AppLocalization.Literal(laps.CurrentCompetitionSnapshot?.Status ?? "等待比赛。");
        Loaded += async (_, _) => { statusTimer.Start(); await PositionHudAsync(); };
        LocationChanged += async (_, _) => await PositionHudAsync();
        root.SizeChanged += async (_, _) => await PositionHudAsync();
        Closed += (_, _) => { statusTimer.Stop(); exit(); };

        static Button DemoButton(string label, Action action)
        {
            var button = new Button { Content = AppLocalization.Literal(label), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0) };
            button.Click += (_, _) => action();
            return button;
        }

        static string DrivingStatus(DrivingDemoTelemetrySource driving)
        {
            if (driving.IsPaused) return AppLocalization.Literal("暂停 · 遥测已停止");
            var mode = driving.Pace == DrivingDemoPace.Automatic
                ? ((driving.CurrentLap - 1) % 4) switch { 1 => "进攻圈", 2 => "保守圈", 3 => "混合节奏", _ => "基准节奏" }
                : driving.Pace switch { DrivingDemoPace.Attack => "进攻圈", DrivingDemoPace.Cautious => "保守圈", _ => "重刹练习" };
            var action = driving.IsBraking ? "制动入弯" : driving.IsAccelerating ? "全油门加速" : "弯中调整";
            return $"{AppLocalization.Literal(mode)} · LAP {driving.CurrentLap:00} · {AppLocalization.Literal(action)}";
        }
    }

    private async Task PositionHudAsync()
    {
        if (!IsLoaded || root.ActualWidth < 100 || root.ActualHeight < 100 || positioning) return;
        positioning = true;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(root);
            var screen = root.PointToScreen(new Point());
            var left = screen.X / dpi.DpiScaleX;
            var top = screen.Y / dpi.DpiScaleY;
            var dashboardWidth = Math.Clamp(root.ActualWidth * .46, 620, 1100);
            var lapWidth = Math.Clamp(root.ActualWidth * .29, 350, 570);
            var dashboardScale = OverlayScaleSettings.Normalize(dashboardWidth / 1500);
            var lapScale = OverlayScaleSettings.Normalize(lapWidth / 825);
            await overlay.SetLayoutAsync(overlay.CurrentLayout with
            {
                Width = 1500, Height = 843.75, Scale = dashboardScale, FormulaLapHudScale = lapScale,
                Left = left + (root.ActualWidth - dashboardWidth) / 2,
                Top = top + root.ActualHeight - dashboardWidth * 380 / 1500 - 58,
                FormulaLapHudLeft = left + root.ActualWidth - lapWidth - 36, FormulaLapHudTop = top + 52,
                FormulaLapHudAttachedToDashboard = false,
                DashboardThemeId = TelemetryHudThemeIds.Formula
            }, CancellationToken.None);
        }
        finally { positioning = false; }
    }

    private sealed class DemoTrack : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth; var height = ActualHeight;
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(11, 14, 20)), null, new Rect(0, 0, width, height));
            var horizon = new Point(width * .53, height * .49);
            var road = new StreamGeometry();
            using (var shape = road.Open())
            {
                shape.BeginFigure(horizon, true, true);
                shape.LineTo(new(width, height), true, false);
                shape.LineTo(new(0, height), true, false);
            }
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(42, 52, 63), Color.FromRgb(133, 148, 151),
                new Point(0, 0), new Point(0, 1)), null, road);
            var marking = new Pen(new SolidColorBrush(Color.FromRgb(198, 207, 201)), 5);
            dc.DrawLine(marking, new(width * .29, height), new(horizon.X - 8, horizon.Y));
            dc.DrawLine(marking, new(width * .75, height), new(horizon.X + 8, horizon.Y));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(29, 35, 44)), 2);
            dc.DrawLine(pen, new(0, height * .94), horizon);
            dc.DrawLine(pen, new(width, height * .97), horizon);
            var subtle = new Pen(new SolidColorBrush(Color.FromRgb(20, 26, 34)), 1);
            dc.DrawLine(subtle, new(0, height * .75), horizon);
            dc.DrawLine(subtle, new(width, height * .78), horizon);
            dc.DrawLine(subtle, new(0, horizon.Y), new(width, horizon.Y));
        }
    }
}
