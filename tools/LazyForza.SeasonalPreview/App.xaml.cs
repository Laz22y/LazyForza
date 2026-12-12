using LazyForza.Seasonal;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LazyForza.SeasonalPreview;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "preview-error.log"), args.Exception.ToString());
            args.Handled = true; Shutdown(1);
        };
        var window = new PreviewWindow();
        var unitsArg = Array.IndexOf(e.Args, "--units");
        if (unitsArg >= 0 && unitsArg + 1 < e.Args.Length && Enum.TryParse<SeasonalUnitSystem>(e.Args[unitsArg + 1], true, out var units) && Enum.IsDefined(units)) window.Page.SetUnits(units);
        var seriesArg = Array.IndexOf(e.Args, "--series");
        var seasonArg = Array.IndexOf(e.Args, "--season");
        if (seriesArg >= 0 || seasonArg >= 0)
        {
            var series = seriesArg >= 0 && seriesArg + 1 < e.Args.Length && int.TryParse(e.Args[seriesArg + 1], out var s) ? s : 7;
            var season = seasonArg >= 0 && seasonArg + 1 < e.Args.Length && int.TryParse(e.Args[seasonArg + 1], out var w) ? w : 1;
            window.Page.Select(series, season);
        }
        MainWindow = window;
        window.Show();
        var capture = Array.IndexOf(e.Args, "--capture");
        if (capture >= 0 && capture + 1 < e.Args.Length)
        {
            var directory = Path.GetFullPath(e.Args[capture + 1]);
            Directory.CreateDirectory(directory);
            window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(1600);
                PreviewCard? routeCard = null;
                Popup? pickerPopup = null;
                SeasonalSeriesGallery? history = null;
                var routesArg = Array.IndexOf(e.Args, "--routes");
                if (routesArg >= 0 && routesArg + 1 < e.Args.Length && int.TryParse(e.Args[routesArg + 1], out var routeIndex) && routeIndex >= 0)
                {
                    routeCard = Visuals.Descendants(window.Page).OfType<PreviewCard>()
                        .Where(card => Visuals.Descendants(card).OfType<FrameworkElement>().Any(element => element.Name == "SeasonalRaceRoutes"))
                        .ElementAtOrDefault(routeIndex);
                }
                else if (e.Args.Contains("--units-menu"))
                {
                    var picker = Visuals.Descendants(window.DesignRoot).OfType<SeasonalPicker>().Single(p => p.Name == "UnitPicker");
                    picker.IsDropDownOpen = true;
                    pickerPopup = picker.Template.FindName("PART_Popup", picker) as Popup;
                    await Task.Delay(250);
                }
                else if (e.Args.Contains("--history"))
                {
                    history = window.Page.CreateSeriesGallery(window);
                    history.Show();
                    await Task.Delay(850);
                }
                await Dispatcher.InvokeAsync(() =>
                {
                    window.DesignRoot.UpdateLayout();
                    PreviewCapture.WriteLayout(window.DesignRoot, directory);
                    var target = new RenderTargetBitmap(1584, 992, 96, 96, PixelFormats.Pbgra32);
                    target.Render(window.DesignRoot);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(target));
                    using var stream = File.Create(Path.Combine(directory, "seasonal-wpf.png")); encoder.Save(stream);
                    if (window.Content is FrameworkElement content)
                    {
                        var dpi = VisualTreeHelper.GetDpi(content);
                        var actual = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                        actual.Render(content);
                        var windowEncoder = new PngBitmapEncoder(); windowEncoder.Frames.Add(BitmapFrame.Create(actual));
                        using var actualStream = File.Create(Path.Combine(directory, "window-wpf.png")); windowEncoder.Save(actualStream);
                    }
                    if (((FrameworkElement?)routeCard ?? history?.Surface ?? pickerPopup?.Child as FrameworkElement) is { IsVisible: true } detail)
                    {
                        detail.UpdateLayout();
                        var detailName = history is not null ? "history" : pickerPopup is not null ? "units" : "routes";
                        var detailDirectory = Path.Combine(directory, detailName); Directory.CreateDirectory(detailDirectory);
                        PreviewCapture.WriteLayout(detail, detailDirectory);
                        var detailImage = new RenderTargetBitmap((int)Math.Ceiling(detail.ActualWidth), (int)Math.Ceiling(detail.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                        detailImage.Render(detail);
                        var detailEncoder = new PngBitmapEncoder(); detailEncoder.Frames.Add(BitmapFrame.Create(detailImage));
                        using var detailStream = File.Create(Path.Combine(detailDirectory, detailName + "-wpf.png")); detailEncoder.Save(detailStream);
                    }
                }, DispatcherPriority.Render);
                history?.Close();
                window.Close();
            }), DispatcherPriority.ApplicationIdle);
        }
    }
}
