using System.Windows;

namespace LazyForza.MapVerify;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                if (e.Args is ["--prepare", var metadata, var output])
                {
                    var progress = new Progress<string>(Console.WriteLine);
                    var report = await Task.Run(() => MapPackBuilder.Build(metadata, output, progress, CancellationToken.None));
                    Console.WriteLine(report); Shutdown(0); return;
                }
                if (e.Args is ["--roads", var roadMetadata, var roadOutput])
                {
                    var progress = new Progress<string>(Console.WriteLine);
                    var report = await Task.Run(() => RoadMapBuilder.Build(roadMetadata, roadOutput, progress, CancellationToken.None));
                    Console.WriteLine(report); Shutdown(0); return;
                }
                if (e.Args is ["--snapshot" or "--snapshot-roads" or "--snapshot-pg" or "--snapshot-pg-roads" or
                    "--snapshot-regions" or "--snapshot-regions-roads" or "--snapshot-regions-pg" or "--snapshot-regions-pg-roads", var path])
                {
                    var preview = new MainWindow(offlinePreview: true); await preview.InitializeAsync();
                    await preview.SnapshotAsync(path, e.Args[0].EndsWith("-roads", StringComparison.Ordinal), e.Args[0].Contains("-pg", StringComparison.Ordinal),
                        e.Args[0].Contains("-regions", StringComparison.Ordinal));
                    preview.ReleasePreview(); Shutdown(0); return;
                }
                throw new ArgumentException("支持 --prepare map.json 输出目录、--roads map.json 输出目录 或 --snapshot 输出.png。");
            }
            catch (Exception error) { Console.Error.WriteLine(error); Shutdown(1); return; }
        }
        var window = new MainWindow(); MainWindow = window; window.Show(); await window.InitializeAsync();
    }
}
