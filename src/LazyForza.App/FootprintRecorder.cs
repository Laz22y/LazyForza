using System.IO;
using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Storage;

namespace LazyForza.App;

internal sealed class FootprintRecorder(ITelemetryFeed feed, LazyForzaStore store, DataDirectoryService directories,
    TelemetrySourceKind source, Action<string> log) : IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private ITelemetrySubscription? subscription;
    private CancellationTokenSource? recordingCancellation;
    private Task? worker;
    private int disposed;
    private volatile bool enabled = store.GetAppSetting("map.footprints.enabled") == "true";
    private volatile bool paused = store.GetAppSetting("map.footprints.paused") == "true";
    private long bytes;
    private long lastFrameTicks;
    private long configurationEpoch;
    public bool Enabled => enabled;
    public bool Paused => paused;
    public string? Error { get; private set; }
    public long Bytes => Interlocked.Read(ref bytes);
    public bool Receiving => source == TelemetrySourceKind.Live && enabled && !paused &&
        DateTimeOffset.UtcNow.UtcTicks - Interlocked.Read(ref lastFrameTicks) < TimeSpan.FromSeconds(2).Ticks;
    public long Revision { get; private set; }

    public async Task InitializeAsync()
    {
        if (source != TelemetrySourceKind.Live) return;
        try { await Task.Run(() =>
        {
            if (!Directory.Exists(directories.FootprintsPath)) return;
            var known = store.ListFootprints(DateTimeOffset.MinValue, DateTimeOffset.MaxValue).ToDictionary(s => s.Id);
            foreach (var path in Directory.EnumerateFiles(directories.FootprintsPath, "*.lfzfoot", SearchOption.AllDirectories))
            {
                var info = new FileInfo(path); bytes += info.Length;
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) &&
                    known.TryGetValue(id, out var saved) && info.LastWriteTimeUtc == saved.FileModifiedAtUtc?.UtcDateTime) continue;
                try { store.SaveFootprintSummary(FootprintFile.Read(path).Summary with { FileModifiedAtUtc = info.LastWriteTimeUtc }); }
                catch (Exception error) when (error is IOException or System.Text.Json.JsonException or InvalidOperationException)
                { log("Footprint recovery: " + error.Message); }
            }
        }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Error = error.Message; paused = true; log("Footprint index: " + error.Message); }
        if (enabled) await EnsureWorkerAsync();
    }
    public async Task ConfigureAsync(bool record, bool pause)
    {
        enabled = record; paused = pause; Error = null;
        Interlocked.Increment(ref configurationEpoch);
        store.SetAppSetting("map.footprints.enabled", record ? "true" : "false");
        store.SetAppSetting("map.footprints.paused", pause ? "true" : "false");
        if (record && source == TelemetrySourceKind.Live) await EnsureWorkerAsync();
        else if (!record)
        {
            await gate.WaitAsync(lifetime.Token);
            try { await StopWorkerAsync(); }
            finally { gate.Release(); }
        }
    }
    private async Task EnsureWorkerAsync()
    {
        await gate.WaitAsync(lifetime.Token);
        try
        {
            if (worker is not null) return;
            recordingCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            subscription = await feed.SubscribeAsync("map-footprints", lifetime.Token);
            var token = recordingCancellation.Token;
            worker = Task.Run(() => RunAsync(token));
        }
        finally { gate.Release(); }
    }
    private async Task RunAsync(CancellationToken token)
    {
        var accumulator = new FootprintAccumulator(store.DrivingWorldId);
        var checkpoint = DateTimeOffset.UtcNow;
        var epoch = Interlocked.Read(ref configurationEpoch);
        try
        {
            while (!token.IsCancellationRequested)
            {
                TelemetryFrame? frame = null;
                using var read = CancellationTokenSource.CreateLinkedTokenSource(token);
                read.CancelAfter(1000);
                try { frame = await subscription!.Frames.ReadAsync(read.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                var nextEpoch = Interlocked.Read(ref configurationEpoch);
                if (epoch != nextEpoch) { Save(accumulator.Finish()); epoch = nextEpoch; }
                if (!enabled || paused || Error is not null || frame is null || DateTimeOffset.UtcNow - frame.ArrivalTime > TimeSpan.FromSeconds(2))
                { Save(accumulator.Finish()); continue; }
                Interlocked.Exchange(ref lastFrameTicks, frame.ArrivalTime.UtcTicks);
                Save(accumulator.Accept(frame));
                if (DateTimeOffset.UtcNow - checkpoint >= TimeSpan.FromSeconds(10))
                { Save(accumulator.Snapshot); checkpoint = DateTimeOffset.UtcNow; }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (System.Threading.Channels.ChannelClosedException) { }
        finally { Save(accumulator.Finish()); }
    }
    private void Save(FootprintChunk? chunk)
    {
        if (chunk is null || chunk.Summary.DistanceMeters < 1 || Error is not null) return;
        try
        {
            var path = FootprintFile.ResolvePath(directories.FootprintsPath, chunk.Summary.RelativePath);
            var oldSize = File.Exists(path) ? new FileInfo(path).Length : 0;
            if (bytes > 2L * 1024 * 1024 * 1024 || new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < 1024L * 1024 * 1024)
                throw new IOException(MapText.T("足迹存储空间不足，记录已暂停。", "Footprint storage is full. Recording is paused."));
            FootprintFile.Write(directories.FootprintsPath, chunk);
            Interlocked.Add(ref bytes, new FileInfo(path).Length - oldSize);
            store.SaveFootprintSummary(chunk.Summary with { FileModifiedAtUtc = File.GetLastWriteTimeUtc(path) }); Revision++;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Error = error.Message; paused = true; log("Footprint recording: " + error.Message); }
    }
    private async Task StopWorkerAsync()
    {
        recordingCancellation?.Cancel();
        if (worker is not null) await worker;
        if (subscription is not null) await subscription.DisposeAsync();
        recordingCancellation?.Dispose(); recordingCancellation = null;
        worker = null; subscription = null;
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        await gate.WaitAsync();
        try { await StopWorkerAsync(); }
        finally { gate.Release(); }
        lifetime.Dispose(); gate.Dispose();
    }
}
