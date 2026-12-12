using LazyForza.Domain;

namespace LazyForza.Analysis;

/// <summary>Measures the unsnapped three-dimensional trajectory before display sampling.</summary>
public sealed class FootprintAccumulator(string mapId)
{
    private readonly List<FootprintPoint> points = [];
    private TelemetryFrame? previous;
    private FootprintSummary? summary;
    private uint elapsed, lastStored;
    private double distanceMeters, drivingSeconds, movingSeconds, maximumSpeed;
    private DateTimeOffset endedAt;
    public FootprintChunk? Snapshot => summary is null ? null : new(summary with { PointCount = points.Count,
        EndedAt = endedAt, DistanceMeters = distanceMeters, DrivingSeconds = drivingSeconds,
        MovingSeconds = movingSeconds, MaximumSpeed = maximumSpeed }, points.ToArray());

    public FootprintChunk? Accept(TelemetryFrame frame)
    {
        if (frame.Source != TelemetrySourceKind.Live) return null;
        if (previous is not null && frame.Sequence <= previous.Sequence) return null;
        var raw = frame.Raw;
        if (raw.IsRaceOn != 1 || !Finite(raw.Position) || !float.IsFinite(raw.Speed) || raw.Speed < 0 || raw.Speed > 250)
            return Finish();
        if (previous is not null && raw.TimestampMS == previous.Raw.TimestampMS) return null;
        var dt = previous is null ? 0u : unchecked(raw.TimestampMS - previous.Raw.TimestampMS);
        var arrivalGap = previous is null ? 0 : (frame.ArrivalTime - previous.ArrivalTime).TotalSeconds;
        var distance = previous is null ? 0 : Distance(previous.Raw.Position, raw.Position);
        var local = frame.ArrivalTime.ToLocalTime();
        var discontinuity = previous is not null && (dt > 2000 || arrivalGap is <= 0 or > 2 ||
            distance > 20 + Math.Max(raw.Speed, previous.Raw.Speed) * dt / 1000d * 2 ||
            raw.CarOrdinal != previous.Raw.CarOrdinal || raw.CarPerformanceIndex != previous.Raw.CarPerformanceIndex ||
            raw.CarClass != previous.Raw.CarClass || raw.DrivetrainType != previous.Raw.DrivetrainType ||
            local.Date != summary!.StartedAt.ToOffset(TimeSpan.FromMinutes(summary.UtcOffsetMinutes)).Date ||
            local.Offset.TotalMinutes != summary.UtcOffsetMinutes);
        FootprintChunk? completed = null;
        if (discontinuity) completed = Finish();
        else if (previous is not null && elapsed >= 300_000)
        {
            var boundary = previous; completed = Finish(); Accept(boundary);
        }
        if (summary is null)
        {
            var id = Guid.NewGuid();
            summary = new(id, mapId, frame.ArrivalTime.ToUniversalTime(), frame.ArrivalTime.ToUniversalTime(),
                (int)local.Offset.TotalMinutes, raw.CarOrdinal, raw.CarClass, raw.CarPerformanceIndex, raw.DrivetrainType,
                1, 0, 0, 0, raw.Speed, $"{local:yyyy-MM-dd}/{id:N}.lfzfoot", NumCylinders: raw.NumCylinders, CarGroup: raw.CarGroup,
                CoordinateRevision: TrackWorld.CoordinateRevision(mapId));
            points.Add(new(0, raw.Position, raw.Speed));
            maximumSpeed = raw.Speed; endedAt = frame.ArrivalTime.ToUniversalTime();
        }
        else
        {
            elapsed += dt;
            var moving = Math.Max(raw.Speed, previous!.Raw.Speed) >= .3f;
            endedAt = frame.ArrivalTime.ToUniversalTime(); distanceMeters += moving ? distance : 0;
            drivingSeconds += dt / 1000d; movingSeconds += moving ? dt / 1000d : 0;
            maximumSpeed = Math.Max(maximumSpeed, raw.Speed);
            if (elapsed - lastStored >= 200 && (moving || elapsed - lastStored >= 5000))
            { points.Add(new(elapsed, raw.Position, raw.Speed)); lastStored = elapsed; }
        }
        previous = frame;
        return completed;
    }

    public FootprintChunk? Finish()
    {
        if (summary is not null && previous is not null && lastStored != elapsed)
            points.Add(new(elapsed, previous.Raw.Position, previous.Raw.Speed));
        var result = Snapshot;
        summary = null; previous = null; points.Clear(); elapsed = lastStored = 0;
        distanceMeters = drivingSeconds = movingSeconds = maximumSpeed = 0;
        return result;
    }
    private static bool Finite(Vector3F p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    private static double Distance(Vector3F a, Vector3F b) => Math.Sqrt(
        Math.Pow((double)a.X - b.X, 2) + Math.Pow((double)a.Y - b.Y, 2) + Math.Pow((double)a.Z - b.Z, 2));
}
