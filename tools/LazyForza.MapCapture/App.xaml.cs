using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LazyForza.MapCapture;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow(); MainWindow = window;
        if (e.Args.Length == 2 && e.Args[0] == "--session")
        {
            window.ContentRendered += (_, _) =>
            {
                try { window.LoadSurveyTask(e.Args[1]); }
                catch (Exception error) { MessageBox.Show(window, error.Message, "载入采集任务", MessageBoxButton.OK, MessageBoxImage.Error); }
            };
        }
        if (e.Args.Length == 2 && e.Args[0] == "--ui-snapshot")
        {
            window.ContentRendered += (_, _) =>
            {
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = new FileStream(e.Args[1], FileMode.CreateNew)) encoder.Save(file);
                window.Close();
            };
        }
        window.Show();
    }
}
