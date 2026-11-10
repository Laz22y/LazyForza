using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Telemetry;

namespace LazyForza.MapCapture;

public sealed record PositionSample(double X, double Y, double Z, long FirstSequence, long LastSequence,
    uint GameTimestampMs, DateTimeOffset FirstReceivedAt, DateTimeOffset LastReceivedAt, int PacketCount, double SpreadMeters);

public interface ICalibrationTelemetry
{
    Task<PositionSample> SampleAsync(DateTimeOffset after, Action check, CancellationToken token);
}

// A new window is created after each return to driving. Menu-time cached positions are never reused.
public sealed class StationaryPositionWindow(DateTimeOffset after)
{
    private readonly List<TelemetryFrame> frames = [];
    private long lastSequence = -1;
    private uint? lastTimestamp;
    private DateTimeOffset? lastArrival;

    public PositionSample? Add(TelemetryFrame frame, DateTimeOffset now)
    {
        if (frame.Source != TelemetrySourceKind.Live || frame.ArrivalTime < after ||
            frame.ArrivalTime > now.AddMilliseconds(50) || now - frame.ArrivalTime > TimeSpan.FromMilliseconds(500))
        { frames.Clear(); return null; }
        if (frame.Sequence <= lastSequence) return null;
        lastSequence = frame.Sequence;
        if (lastArrival is { } previousArrival && frame.ArrivalTime - previousArrival > TimeSpan.FromMilliseconds(250))
        { frames.Clear(); lastTimestamp = null; }
        var delta = lastTimestamp is { } old ? unchecked(frame.Raw.TimestampMS - old) : 1;
        if (delta == 0 || delta > int.MaxValue) return null;
        lastTimestamp = frame.Raw.TimestampMS;
        lastArrival = frame.ArrivalTime;
        if (delta > 1000) frames.Clear();
        var p = frame.Raw.Position;
        if (frame.Raw.IsRaceOn != 1 || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) ||
            !float.IsFinite(frame.Raw.Speed) || Math.Abs(frame.Raw.Speed) > .25 || frame.Raw.Accel > 0)
        { frames.Clear(); return null; }
        if (frames.Count > 0 && (frame.ArrivalTime - frames[^1].ArrivalTime > TimeSpan.FromMilliseconds(250) ||
            Distance(p, frames[0].Raw.Position) > .35)) frames.Clear();
        frames.Add(frame);
        if (frames.Count < 12 || frame.ArrivalTime - frames[0].ArrivalTime < TimeSpan.FromMilliseconds(800)) return null;
        var x = frames.Average(f => (double)f.Raw.Position.X);
        var y = frames.Average(f => (double)f.Raw.Position.Y);
        var z = frames.Average(f => (double)f.Raw.Position.Z);
        var spread = frames.Max(f => Math.Sqrt(Math.Pow(f.Raw.Position.X - x, 2) + Math.Pow(f.Raw.Position.Y - y, 2) + Math.Pow(f.Raw.Position.Z - z, 2)));
        return new(x, y, z, frames[0].Sequence, frame.Sequence, frame.Raw.TimestampMS,
            frames[0].ArrivalTime, frame.ArrivalTime, frames.Count, spread);
    }

    private static double Distance(Vector3F a, Vector3F b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));
}

public sealed class CalibrationTelemetry : ICalibrationTelemetry, IAsyncDisposable
{
    private readonly TelemetryHub hub;
    private readonly ITelemetrySubscription subscription;
    private readonly int timeoutSeconds;
    private CalibrationTelemetry(TelemetryHub hub, ITelemetrySubscription subscription, int timeoutSeconds)
    { this.hub = hub; this.subscription = subscription; this.timeoutSeconds = timeoutSeconds; }

    public static async Task<CalibrationTelemetry> StartAsync(CaptureProfile profile, CancellationToken token)
    {
        var options = new TelemetryOptions("127.0.0.1", profile.TelemetryPort, SubscriberCapacity: 64);
        var hub = new TelemetryHub(new UdpTelemetrySource(options), options);
        try { return new(hub, await hub.SubscribeAsync("map-calibration", token), profile.TelemetryTimeoutSeconds); }
        catch { await hub.DisposeAsync(); throw; }
    }

    public async Task<PositionSample> SampleAsync(DateTimeOffset after, Action check, CancellationToken token)
    {
        var window = new StationaryPositionWindow(after);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))
        {
            check(); token.ThrowIfCancellationRequested();
            if (hub.Diagnostics.State == TelemetryStreamState.Faulted)
                throw new InvalidOperationException($"无法接收遥测：{hub.Diagnostics.LastError}");
            while (subscription.Frames.TryRead(out var frame))
                if (window.Add(frame, DateTimeOffset.UtcNow) is { } sample) return sample;
            await Task.Delay(20, token);
        }
        throw new CaptureStoppedException($"未收到稳定的车辆坐标。请将游戏 Data Out 设为 127.0.0.1:{hub.Diagnostics.ListenPort}，并保持车辆静止。");
    }

    public async ValueTask DisposeAsync()
    { await subscription.DisposeAsync(); await hub.DisposeAsync(); }
}
