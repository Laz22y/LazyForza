namespace LazyForza.Domain;

public readonly record struct FootprintPoint(uint ElapsedMilliseconds, Vector3F Position, float Speed, uint Flags = 0);

public sealed record FootprintSummary(Guid Id, string MapId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    int UtcOffsetMinutes, int CarOrdinal, int CarClass, int PerformanceIndex, int DrivetrainType,
    int PointCount, double DistanceMeters, double DrivingSeconds, double MovingSeconds, double MaximumSpeed,
    string RelativePath, int FormatVersion = 1, int AlgorithmVersion = 1,
    TelemetrySourceKind Source = TelemetrySourceKind.Live,
    DateTimeOffset? FileModifiedAtUtc = null,
    int NumCylinders = 0, uint CarGroup = 0, string CoordinateRevision = TrackWorld.JapanCoordinateRevision);

public sealed record FootprintChunk(FootprintSummary Summary, IReadOnlyList<FootprintPoint> Points);
