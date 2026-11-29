using System.Buffers.Binary;
using LazyForza.Domain;

namespace LazyForza.Telemetry;

public enum DrivingDemoPace { Automatic, Attack, Cautious, HeavyBraking }

/// <summary>A synthetic driving session for the interactive HUD demo, independent of the deterministic test fixture.</summary>
public sealed class DrivingDemoTelemetrySource : ITelemetrySource
{
    private const int Hertz = 60;
    private const double Step = 1d / Hertz;
    private static readonly double[] GearSlopes = [0, 590, 350, 250, 180, 135, 105];
    private static readonly TrackPoint[] RoutePoints = CreateRoute();
    private static readonly (double S, double Speed)[] SpeedProfile =
        [(0, 60), (.12, 65), (.23, 23), (.31, 31), (.43, 63), (.53, 66), (.64, 18), (.72, 33), (.83, 57), (.90, 25), (1, 60)];
    private readonly Fh6PacketParser parser = new();
    private readonly Queue<DrivingState> history = new();
    private DrivingState driving = new(0, 0, 0, 0, 40, 4, 0, 0, 0, 0);
    private int pace;
    private int paused;
    private int rewind;
    private int restart;
    private int vehicleNumber;
    private double resetRemaining;
    private double clutchRemaining;

    public TelemetrySourceKind Kind => TelemetrySourceKind.Simulator;
    public string Description => "Interactive synthetic driving session (60 Hz)";
    public static IReadOnlyList<TrackPoint> Route => RoutePoints;
    public bool IsPaused => Volatile.Read(ref paused) != 0;
    public int CurrentLap => Volatile.Read(ref driving).Laps + 1;
    public bool IsBraking => Volatile.Read(ref driving).Brake > .25;
    public bool IsAccelerating => Volatile.Read(ref driving).Throttle > .75;
    public DrivingDemoPace Pace
    {
        get => (DrivingDemoPace)Volatile.Read(ref pace);
        set => Volatile.Write(ref pace, (int)value);
    }

    public void TogglePause() => Interlocked.Exchange(ref paused, IsPaused ? 0 : 1);
    public void Rewind() => Interlocked.Exchange(ref rewind, 1);
    public void RestartWithNewVehicle() => Interlocked.Exchange(ref restart, 1);

    public static IReadOnlyList<ShiftTarget> ShiftCalibration { get; } = Enumerable.Range(1, 5)
        .Select(gear => new ShiftTarget(gear, gear + 1, 7800, 7200,
            7800 * GearSlopes[gear + 1] / GearSlopes[gear], 1, false)).ToArray();

    public async Task RunAsync(Func<TelemetryFrame, ValueTask> publish, Action<string> onInvalid, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Step));
        long sequence = 0;
        long ticks = 0;
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            ticks++;
            if (Interlocked.Exchange(ref restart, 0) != 0)
            {
                vehicleNumber++;
                driving = new(0, 0, 0, 0, 40, 4, 0, 0, 0, 0);
                resetRemaining = 2.3;
                history.Clear();
                Volatile.Write(ref paused, 0);
            }
            if (Interlocked.Exchange(ref rewind, 0) != 0 && history.Count > 0)
            {
                driving = history.Peek();
                history.Clear();
                clutchRemaining = 0;
            }
            // A paused game stops emitting packets. The Hub and modules retain their normal stale/resume behavior.
            if (IsPaused) continue;
            var resetting = resetRemaining > 0;
            if (resetting) resetRemaining -= Step;
            else Advance();
            var packet = Packet(resetting, unchecked((uint)Math.Round(ticks * Step * 1000)));
            if (parser.TryParse(packet, sequence++, DateTimeOffset.UtcNow, Kind, out var frame, out var error))
                await publish(frame!).ConfigureAwait(false);
            else onInvalid(error ?? "Invalid synthetic driving frame.");
        }
    }

    private void Advance()
    {
        history.Enqueue(driving);
        while (history.Count > 3 * Hertz) history.Dequeue();
        var position = driving.Progress / RoutePoints[^1].S;
        var chosen = Pace;
        var multiplier = chosen switch
        {
            DrivingDemoPace.Attack => 1.075,
            DrivingDemoPace.Cautious => .90,
            DrivingDemoPace.HeavyBraking => 1.025,
            _ => (driving.Laps % 4) switch { 1 => 1.055, 2 => .93, 3 => 1 + .085 * Math.Sin(position * Math.PI * 4), _ => 1 }
        };
        var target = TargetSpeed(position) * multiplier;
        var acceleration = Math.Clamp((target - driving.Speed) * 1.7, chosen == DrivingDemoPace.HeavyBraking ? -15 : -11.5, 7.8);
        var speed = Math.Max(0, driving.Speed + acceleration * Step);
        var throttle = acceleration > .15 ? Math.Clamp(.40 + acceleration / 9, 0, 1) : acceleration < -.5 ? 0 : .28;
        var brake = acceleration < -.5 ? Math.Clamp(-acceleration / 13, 0, 1) : 0;
        var gear = driving.Gear;
        var rpm = speed * GearSlopes[gear];
        var wantsShift = rpm > 7800 && gear < 6 || rpm < 3700 && gear > 1;
        var shiftWait = wantsShift ? driving.ShiftWait + Step : 0;
        clutchRemaining = Math.Max(0, clutchRemaining - Step);
        if (shiftWait > .48)
        {
            gear += rpm > 7800 ? 1 : -1;
            shiftWait = 0;
            clutchRemaining = .10;
        }
        var progress = driving.Progress + speed * Step;
        var laps = driving.Laps;
        var lapSeconds = driving.LapSeconds + Step;
        var lastLap = driving.LastLap;
        var bestLap = driving.BestLap;
        if (progress >= RoutePoints[^1].S)
        {
            var overshootSeconds = (progress - RoutePoints[^1].S) / Math.Max(speed, 1);
            lastLap = lapSeconds - overshootSeconds;
            bestLap = bestLap > 0 ? Math.Min(bestLap, lastLap) : lastLap;
            lapSeconds = overshootSeconds;
            progress -= RoutePoints[^1].S;
            laps++;
        }
        driving = new(driving.RaceSeconds + Step, lapSeconds, progress, driving.Distance + speed * Step,
            speed, gear, shiftWait, laps, lastLap, bestLap) { Throttle = throttle, Brake = brake, Acceleration = acceleration };
    }

    private byte[] Packet(bool resetting, uint timestamp)
    {
        var state = driving;
        var index = Array.BinarySearch(RoutePoints, new TrackPoint(0, 0, 0, state.Progress, 0, 0), RouteComparer.Instance);
        index = index >= 0 ? Math.Min(index, RoutePoints.Length - 2) : Math.Clamp(~index - 1, 0, RoutePoints.Length - 2);
        var a = RoutePoints[index]; var b = RoutePoints[index + 1];
        var fraction = (state.Progress - a.S) / (b.S - a.S);
        var angle = (index + fraction) / (RoutePoints.Length - 1) * Math.PI * 2;
        var steering = Math.Clamp(.26 + .23 * Math.Sin(angle * 3), -.85, .85);
        var speed = resetting ? 0 : state.Speed;
        var rpm = resetting ? 900 : Math.Clamp(speed * GearSlopes[state.Gear], 950, 8400);
        var throttle = resetting || clutchRemaining > 0 ? 0 : state.Throttle;
        var torque = (610 - .000007 * Math.Pow(rpm - 5200, 2)) * (throttle * .94 + .06);
        if (state.Brake > .1) torque = -Math.Min(90, rpm * .012);
        var packet = new byte[Fh6PacketParser.PacketLength];
        Fh6PacketBuilder.WriteInt32(packet, 0, 1);
        Fh6PacketBuilder.WriteUInt32(packet, 4, timestamp);
        Float(8, 8500); Float(12, 900); Float(16, rpm);
        Float(20, steering * speed * .12); Float(24, .08 * Math.Sin(angle * 2)); Float(28, resetting ? 0 : state.Acceleration);
        Float(40, speed); Float(48, speed / 150 * steering); Float(56, Math.Atan2(a.TangentX, a.TangentZ));
        Float(244, a.X + (b.X - a.X) * fraction); Float(248, a.Y + (b.Y - a.Y) * fraction); Float(252, a.Z + (b.Z - a.Z) * fraction);
        Float(256, speed); Float(260, torque * rpm * (2 * Math.PI / 60)); Float(264, torque);
        for (var wheel = 0; wheel < 4; wheel++)
        {
            var load = .5 + .09 * Math.Sin(angle * 3 + wheel * .7);
            var slip = .025 + .07 * Math.Abs(steering) + state.Brake * .13 + throttle * .045;
            Float(68 + wheel * 4, load); Float(84 + wheel * 4, state.Brake * -.12 + throttle * .06);
            Float(100 + wheel * 4, speed / .34); Float(164 + wheel * 4, Math.Abs(steering) * .14);
            Float(180 + wheel * 4, slip); Float(196 + wheel * 4, load * .18);
            var celsius = 81 + wheel * 1.7 + 7 * Math.Sin(angle * 2 + wheel * .5) + 5 * state.Brake;
            Float(268 + wheel * 4, celsius * 1.8 + 32);
        }
        Fh6PacketBuilder.WriteInt32(packet, 212, 6001 + vehicleNumber);
        Fh6PacketBuilder.WriteInt32(packet, 216, 6);
        Fh6PacketBuilder.WriteInt32(packet, 220, 917 - vehicleNumber % 100);
        Fh6PacketBuilder.WriteInt32(packet, 224, 2);
        Fh6PacketBuilder.WriteInt32(packet, 228, 8);
        Fh6PacketBuilder.WriteUInt32(packet, 232, 42);
        Float(284, throttle * 13.5); Float(288, Math.Max(.2, .78 - state.RaceSeconds * .00012));
        Float(292, state.Distance); Float(296, state.BestLap); Float(300, state.LastLap);
        Float(304, state.LapSeconds); Float(308, state.RaceSeconds);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(312), (ushort)(state.Laps % ushort.MaxValue));
        packet[314] = resetting ? (byte)0 : (byte)1;
        packet[315] = (byte)Math.Round(throttle * 255); packet[316] = (byte)Math.Round(state.Brake * 255);
        packet[317] = clutchRemaining > 0 ? (byte)210 : (byte)0; packet[319] = resetting ? (byte)1 : (byte)state.Gear;
        packet[320] = unchecked((byte)(sbyte)Math.Round(steering * 127));
        return packet;

        void Float(int offset, double value) => Fh6PacketBuilder.WriteFloat(packet, offset, (float)value);
    }

    private static double TargetSpeed(double position)
    {
        for (var i = 1; i < SpeedProfile.Length; i++)
        {
            if (position > SpeedProfile[i].S) continue;
            var a = SpeedProfile[i - 1]; var b = SpeedProfile[i];
            var t = Math.Clamp((position - a.S) / (b.S - a.S), 0, 1);
            return a.Speed + (b.Speed - a.Speed) * t * t * (3 - 2 * t);
        }
        return SpeedProfile[^1].Speed;
    }

    private static TrackPoint[] CreateRoute()
    {
        var points = new TrackPoint[2049];
        var distance = 0d;
        for (var i = 0; i < points.Length; i++)
        {
            var angle = i / (double)(points.Length - 1) * Math.PI * 2;
            var x = (190 + 35 * Math.Sin(angle * 2)) * Math.Cos(angle);
            var y = 4 + 1.5 * Math.Sin(angle * 2);
            var z = (155 + 25 * Math.Cos(angle * 3)) * Math.Sin(angle);
            var dx = 70 * Math.Cos(angle * 2) * Math.Cos(angle) - (190 + 35 * Math.Sin(angle * 2)) * Math.Sin(angle);
            var dz = -75 * Math.Sin(angle * 3) * Math.Sin(angle) + (155 + 25 * Math.Cos(angle * 3)) * Math.Cos(angle);
            var tangentLength = Math.Sqrt(dx * dx + dz * dz);
            var next = new TrackPoint(x, y, z, 0, dx / tangentLength, dz / tangentLength);
            if (i > 0) distance += Math.Sqrt(next.DistanceSquaredTo(points[i - 1]));
            points[i] = next with { S = distance };
        }
        return points;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class RouteComparer : IComparer<TrackPoint>
    {
        internal static readonly RouteComparer Instance = new();
        public int Compare(TrackPoint x, TrackPoint y) => x.S.CompareTo(y.S);
    }

    private sealed record DrivingState(double RaceSeconds, double LapSeconds, double Progress, double Distance,
        double Speed, int Gear, double ShiftWait, int Laps, double LastLap, double BestLap)
    {
        internal double Throttle { get; init; }
        internal double Brake { get; init; }
        internal double Acceleration { get; init; }
    }
}
