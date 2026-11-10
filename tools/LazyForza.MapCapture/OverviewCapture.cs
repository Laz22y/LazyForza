using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using OpenCvSharp;

namespace LazyForza.MapCapture;

internal sealed class OverviewFrame(Mat full, Mat crop, TimeSpan timestamp, bool isMap) : IDisposable
{
    public Mat Full { get; } = full;
    public Mat Crop { get; } = crop;
    public TimeSpan Timestamp { get; } = timestamp;
    public bool IsMap { get; } = isMap;
    public void Dispose() { Full.Dispose(); Crop.Dispose(); }
}

internal sealed class OverviewMasker : IDisposable
{
    private readonly MapCursor cursor = new();
    private readonly PlayerMarker marker;
    private readonly PixelRect crop;
    private readonly int width;
    public OverviewMasker(Mat setup, PixelRect arrow, CaptureProfile profile, double scale)
    {
        using var small = new Mat(); Cv2.Resize(setup, small, new Size(), scale, scale, InterpolationFlags.Area);
        width = small.Width;
        using var selected = new Mat(small, Scale(arrow, scale).Cv); marker = new(selected);
        crop = Scale(profile.Crop, scale);
    }
    private static PixelRect Scale(PixelRect r, double scale) => new((int)Math.Round(r.X * scale),
        (int)Math.Round(r.Y * scale), (int)Math.Round(r.Width * scale), (int)Math.Round(r.Height * scale));

    public (Mat Image, string? Issue) Prepare(OverviewFrame frame, CancellationToken token)
    {
        var image = frame.Crop.Clone(); string? issue = null;
        var masks = new List<PixelRect>();
        try { masks.Add(cursor.Locate(frame.Full).Exclusion(width)); }
        catch (InvalidDataException error) { issue = error.Message; }
        try { masks.Add(Vision.PlayerExclusion(marker.Locate(frame.Full, crop, token).Bounds, width)); }
        catch (InvalidDataException) { }
        foreach (var mask in masks)
        {
            var relative = mask.Offset(-crop.X, -crop.Y);
            if (!MapCoverage.Intersection(new(0, 0, image.Width, image.Height), relative, out var overlap)) continue;
            using var area = new Mat(image, overlap.Cv); area.SetTo(Scalar.All(0));
        }
        RoadPointer.Mask(image, RoadPointer.Find(frame.Full, width).Select(r => r.Offset(-crop.X, -crop.Y)));
        return (image, issue);
    }
    public void Dispose() { cursor.Dispose(); marker.Dispose(); }
}

internal static class OverviewCapture
{
    private static readonly JsonSerializerOptions LogOptions = new(CaptureJson.Options) { WriteIndented = false };
    // Capture keeps running while image matching or a checkpoint is being saved.
    // A bounded queue preserves intermediate views; overload is explicit instead
    // of silently dropping the overlap needed to locate the next frame.
    public static async Task RunAsync(IGameDesktop game, CaptureProfile profile, Mat setup, PixelRect arrow,
        OverviewAtlas atlas, string outputDirectory, Action<OverviewProgress> report, CancellationToken token)
    {
        var runDirectory = Path.Combine(outputDirectory, "overview-runs", profile.MapId + "-" +
            DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        CaptureSession.RejectLinks(runDirectory); Directory.CreateDirectory(runDirectory);
        using var log = new StreamWriter(Path.Combine(runDirectory, "events.jsonl")) { AutoFlush = true };
        var channel = Channel.CreateBounded<OverviewFrame>(new BoundedChannelOptions(8)
        { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var guard = new Mat(setup, profile.MapGuard.Cv);
        using var masker = new OverviewMasker(setup, arrow, profile, atlas.Record.CaptureScale);
        using var recorder = new OverviewRecorder(atlas);
        var samplePeriod = 350;
        var producer = Task.Run(() => CaptureAsync(game, profile, guard, atlas.Record.CaptureScale, channel.Writer,
            () => Volatile.Read(ref samplePeriod), stop.Token), CancellationToken.None);
        Task<(string Name, string Hash)>? checkpoint = null;
        var lastCheckpoint = TimeSpan.MinValue; var lastSaved = 0;
        Mat? lastFrame = null; string? failure = null;
        void Log(OverviewProgress progress, TimeSpan time) => log.WriteLine(JsonSerializer.Serialize(new
        { seconds = time.TotalSeconds, progress }, LogOptions));
        async Task CompleteCheckpointAsync()
        {
            if (checkpoint is null) return;
            var stored = await checkpoint; atlas.Record.ImageFile = stored.Name; atlas.Record.Sha256 = stored.Hash;
            checkpoint = null;
        }
        try
        {
            await foreach (var frame in channel.Reader.ReadAllAsync(token))
            {
                using (frame)
                {
                    var processing = Stopwatch.StartNew();
                    if (checkpoint?.IsCompleted == true) await CompleteCheckpointAsync();
                    OverviewProgress progress;
                    if (!frame.IsMap) progress = recorder.Reject(frame.Timestamp, "当前画面未识别为游戏地图。");
                    else
                    {
                        var prepared = masker.Prepare(frame, token);
                        using var image = prepared.Image;
                        lastFrame?.Dispose(); lastFrame = image.Clone();
                        progress = recorder.Push(image, frame.Timestamp, prepared.Issue is null, prepared.Issue);
                    }
                    // Adapt to measured work rather than accumulating a queue on
                    // a slower PC. Capturing and disk checkpoints remain separate.
                    Interlocked.Exchange(ref samplePeriod, Math.Clamp((int)Math.Ceiling(processing.Elapsed.TotalMilliseconds * 1.25), 125, 750));
                    report(progress); Log(progress, frame.Timestamp);
                    if (checkpoint is null && progress.Saved > lastSaved &&
                        (lastSaved == 0 || frame.Timestamp - lastCheckpoint >= TimeSpan.FromSeconds(5)))
                    {
                        var snapshot = atlas.Snapshot(); lastCheckpoint = frame.Timestamp; lastSaved = progress.Saved;
                        checkpoint = Task.Run(() =>
                        {
                            using (snapshot)
                            { snapshot.Save(Path.Combine(outputDirectory, "profiles")); return (snapshot.Record.ImageFile, snapshot.Record.Sha256); }
                        }, CancellationToken.None);
                    }
                }
            }
        }
        catch (Exception error)
        {
            failure = error is OperationCanceledException || token.IsCancellationRequested ? "已停止登记。" : error.Message;
            if (!token.IsCancellationRequested && lastFrame is not null) Cv2.ImWrite(Path.Combine(runDirectory, "last-frame.png"), lastFrame);
            throw;
        }
        finally
        {
            stop.Cancel(); await producer;
            while (channel.Reader.TryRead(out var remaining)) remaining.Dispose();
            try
            {
                await CompleteCheckpointAsync(); recorder.Finish();
                if (!atlas.Image.Empty()) atlas.Save(Path.Combine(outputDirectory, "profiles"));
            }
            finally
            {
                CaptureSession.WriteJson(Path.Combine(runDirectory, "recording.json"), new
                { finishedAt = DateTimeOffset.Now, reason = failure, progress = recorder.Progress });
                lastFrame?.Dispose();
            }
        }
    }

    private static async Task CaptureAsync(IGameDesktop game, CaptureProfile profile, Mat guard, double scale,
        ChannelWriter<OverviewFrame> writer, Func<int> samplePeriod, CancellationToken token)
    {
        var clock = Stopwatch.StartNew(); Exception? failure = null;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested(); var started = clock.Elapsed;
                using var native = game.Capture(token);
                if (native.Size() != new Size(profile.Width, profile.Height))
                    throw new CaptureStoppedException("游戏窗口尺寸已变化，登记已暂停。");
                var full = new Mat(); var crop = new Mat();
                try
                {
                    Cv2.Resize(native, full, new Size(), scale, scale, InterpolationFlags.Area);
                    using var area = new Mat(native, profile.Crop.Cv);
                    Cv2.Resize(area, crop, new Size(), scale, scale, InterpolationFlags.Area);
                    var frame = new OverviewFrame(full, crop, started, Vision.MatchesAt(native, profile.MapGuard, guard));
                    if (!writer.TryWrite(frame)) throw new CaptureStoppedException("地图画面处理未能跟上移动，登记已暂停并保留进度。");
                }
                catch { full.Dispose(); crop.Dispose(); throw; }
                var wait = samplePeriod() - (int)(clock.Elapsed - started).TotalMilliseconds;
                if (wait > 0) await game.DelayAsync(wait, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { failure = error; }
        finally { writer.TryComplete(failure); }
    }
}
