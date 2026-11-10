using LazyForza.Domain;

namespace LazyForza.Maps;

public sealed record MapPosition(double WorldX, double Elevation, double WorldZ, MapPoint Pixel,
    DateTimeOffset ReceivedAt, long Sequence, bool InsideMap);

// The host supplies frames from its existing TelemetryHub. This component never opens a socket.
public sealed class MapPositionTracker(MapMetadata map)
{
    private long lastSequence = -1;
    private uint? lastTimestamp;
    private MapPosition? frozenPosition;
    public MapPosition? Latest { get; private set; }
    public MapPosition? Displayed => IsFrozen ? frozenPosition : Latest;
    public bool IsFrozen { get; private set; }
    public bool Accept(TelemetryFrame frame, DateTimeOffset now)
    {
        if (frame.Source != TelemetrySourceKind.Live || frame.Sequence <= lastSequence) return false;
        lastSequence = frame.Sequence;
        var p = frame.Raw.Position;
        if (frame.Raw.IsRaceOn != 1 || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) ||
            frame.ArrivalTime > now.AddMilliseconds(100) || now - frame.ArrivalTime > TimeSpan.FromSeconds(2)) return false;
        if (lastTimestamp is { } timestamp)
        {
            var delta = unchecked(frame.Raw.TimestampMS - timestamp);
            if (delta == 0 || (delta > int.MaxValue && Latest is { } previous && frame.ArrivalTime - previous.ReceivedAt < TimeSpan.FromSeconds(1)))
                return false;
        }
        var pixel = map.WorldToPixel.Transform(p.X, p.Z);
        if (!pixel.IsFinite) return false;
        lastTimestamp = frame.Raw.TimestampMS;
        Latest = new(p.X, p.Y, p.Z, pixel, frame.ArrivalTime, frame.Sequence, map.Contains(pixel));
        return true;
    }
    public void Freeze(bool freeze)
    {
        if (freeze && !IsFrozen) frozenPosition = Latest;
        IsFrozen = freeze;
        if (!freeze) frozenPosition = null;
    }
    public void RestartStream() { lastSequence = -1; lastTimestamp = null; }
    public bool IsStale(DateTimeOffset now) => Displayed is not { } p || now - p.ReceivedAt > TimeSpan.FromSeconds(1);
}
