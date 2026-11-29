using LazyForza.Domain;

namespace LazyForza.Modules.LapAnalysis;

/// <summary>
/// Holds the lifecycle and buffered telemetry for automatic route
/// identification. Candidate scoring is deliberately kept stateless outside
/// this lifecycle object.
/// </summary>
internal sealed class AutomaticTrackMatchStateMachine
{
    private const int MaximumReplayFrames = 16_384;
    private TelemetryFrame? previousFrame;
    private int replayStride = 1;
    private int framesUntilSample;
    public Vector3F? LastPosition => previousFrame?.Raw.Position;
    public List<TelemetryFrame> Frames { get; } = [];
    public bool Started { get; set; }
    public bool Locked { get; set; }
    public bool Rejected { get; set; }
    public bool StartedMidLap { get; set; }
    public bool StartedAtConfirmedLine { get; set; }
    public bool RouteAcquired { get; set; }
    public bool HasSharedStart { get; set; }
    public double TravelMeters { get; private set; }
    public double MovingSeconds { get; private set; }
    public int CoarseEligibleCount { get; set; }

    public void Begin(
        bool allowMidRouteStart,
        bool startedAtConfirmedLine)
    {
        Started = true;
        Rejected = false;
        StartedMidLap = allowMidRouteStart;
        StartedAtConfirmedLine = startedAtConfirmedLine;
        RouteAcquired = false;
        HasSharedStart = false;
        ClearObservation();
    }

    public void Observe(TelemetryFrame frame)
    {
        if (previousFrame is { } previous)
        {
            var from = previous.Raw.Position;
            var to = frame.Raw.Position;
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var dz = to.Z - from.Z;
            var movement = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (movement is > 0.05 and < 100)
            {
                TravelMeters += movement;
                var elapsed = frame.Raw.CurrentRaceTime - previous.Raw.CurrentRaceTime;
                if (elapsed > 0) MovingSeconds += Math.Min(elapsed, 1);
            }
        }
        previousFrame = frame;

        // Keep the first and latest instant of a standstill, including time spent waiting.
        if (Frames.Count >= 2 && Frames[^2].Raw.Position == frame.Raw.Position && Frames[^1].Raw.Position == frame.Raw.Position)
        {
            Frames[^1] = frame;
            return;
        }
        if (framesUntilSample > 0)
        {
            framesUntilSample--;
            return;
        }
        if (Frames.Count == MaximumReplayFrames)
        {
            for (var i = 1; i < Frames.Count / 2; i++) Frames[i] = Frames[i * 2];
            Frames.RemoveRange(Frames.Count / 2, Frames.Count / 2);
            replayStride *= 2;
        }
        Frames.Add(frame);
        framesUntilSample = replayStride - 1;
    }

    public void ClearObservation()
    {
        TravelMeters = 0;
        MovingSeconds = 0;
        previousFrame = null;
        replayStride = 1;
        framesUntilSample = 0;
        Frames.Clear();
    }

    public void Reset()
    {
        Started = false;
        Locked = false;
        Rejected = false;
        StartedMidLap = false;
        StartedAtConfirmedLine = false;
        RouteAcquired = false;
        HasSharedStart = false;
        CoarseEligibleCount = 0;
        ClearObservation();
    }
}
