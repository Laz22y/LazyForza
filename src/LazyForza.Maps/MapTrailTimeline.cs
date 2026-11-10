namespace LazyForza.Maps;

public sealed record MapTimedTrail(int Bucket, IReadOnlyList<MapPoint> Points);
public readonly record struct MapTrailVertex(MapPoint Point, bool StartsFigure, double Distance);
public readonly record struct MapTrailFrame(double Fraction, double Highlight);

/// <summary>Bounded visual lanes on one continuous clock; disconnected journeys remain separate figures.</summary>
public sealed class MapTrailTimeline
{
    public sealed record Stroke(int Bucket, IReadOnlyList<MapTrailVertex> Vertices, double Length, double Start, double Duration);
    public IReadOnlyList<Stroke> Strokes { get; }
    public IReadOnlyList<int> Buckets { get; }
    public double End { get; }
    public MapTrailTimeline(IEnumerable<MapTimedTrail> trails)
    {
        var strokes = new List<Stroke>(); var bucketIds = new List<int>();
        foreach (var bucket in trails.Where(t => t.Points.Count >= 2 && t.Points.All(p => p.IsFinite) && t.Points.Any(p => p != t.Points[0])).GroupBy(t => t.Bucket).OrderBy(g => g.Key))
        {
            // Exact duplicate display paths add no geometry; recorded mileage is calculated elsewhere.
            var unique = bucket.DistinctBy(t => Fingerprint(t.Points)).ToArray();
            var laneCount = Math.Min(16, unique.Length); var slot = bucketIds.Count; bucketIds.Add(bucket.Key);
            for (var lane = 0; lane < laneCount; lane++)
            {
                var vertices = new List<MapTrailVertex>(); var length = 0d;
                // Contiguous groups preserve the order within a visual lane and never connect gaps.
                var from = lane * unique.Length / laneCount; var to = (lane + 1) * unique.Length / laneCount;
                for (var i = from; i < to; i++)
                {
                    var points = unique[i].Points;
                    vertices.Add(new(points[0], true, length));
                    for (var p = 1; p < points.Count; p++)
                    {
                        length += Math.Sqrt(Math.Pow(points[p].X - points[p - 1].X, 2) + Math.Pow(points[p].Y - points[p - 1].Y, 2));
                        vertices.Add(new(points[p], false, length));
                    }
                }
                if (length <= .001) continue;
                strokes.Add(new(bucket.Key, MapTrailSimplifier.Reduce(vertices, .1), length, slot + lane / (double)laneCount * .82, Math.Clamp(length / (32 * 670), 1.15, 1.5)));
            }
        }
        Strokes = strokes.AsReadOnly(); Buckets = bucketIds.AsReadOnly();
        End = strokes.Select(s => s.Start + s.Duration).DefaultIfEmpty(1).Max();
    }
    private static string Fingerprint(IReadOnlyList<MapPoint> points)
    {
        // Stable binary hash, with no culture-dependent coordinate strings or large temporary buffers.
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        Span<byte> bytes = stackalloc byte[16];
        foreach (var point in points)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(bytes, point.X);
            System.Buffers.Binary.BinaryPrimitives.WriteDoubleLittleEndian(bytes[8..], point.Y); hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public MapTrailFrame Frame(Stroke stroke, double progress)
    {
        var time = Math.Clamp(progress, 0, 1) * End;
        var fraction = time >= stroke.Start + stroke.Duration ? 1 : Math.Clamp((time - stroke.Start) / stroke.Duration, 0, 1);
        static double Smooth(double value) { var t = Math.Clamp(value, 0, 1); return t * t * (3 - 2 * t); }
        return new(fraction, Smooth(fraction / .09) * Smooth((1 - fraction) / .26));
    }
    public TimeSpan PlaybackDuration(int? bucket = null)
    {
        var shown = Strokes.Where(s => bucket is null || s.Bucket == bucket).ToArray();
        if (shown.Length == 0) return TimeSpan.FromSeconds(2.2);
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var vertex in shown.SelectMany(s => s.Vertices))
        {
            minX = Math.Min(minX, vertex.Point.X); maxX = Math.Max(maxX, vertex.Point.X);
            minY = Math.Min(minY, vertex.Point.Y); maxY = Math.Max(maxY, vertex.Point.Y);
        }
        // Relative path length reflects visual density without depending on map resolution,
        // telemetry sampling rate, calendar gaps, or the distance between disconnected trips.
        var extent = Math.Max(1, Math.Sqrt(Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2)));
        var density = shown.Sum(s => s.Length) / extent;
        var periods = shown.Select(s => s.Bucket).Distinct().Count();
        return TimeSpan.FromSeconds(Math.Clamp(2.1 + .32 * Math.Log2(1 + density) + .14 * (periods - 1), 2.2, 4.8));
    }
    public int? BucketAt(double progress) => Buckets.Count == 0 ? null : Buckets[Math.Clamp((int)(Math.Clamp(progress, 0, 1) * End), 0, Buckets.Count - 1)];
}

/// <summary>Elapsed time is supplied by the view's monotonic clock; pausing never resets the timeline.</summary>
public sealed class MapPlaybackClock
{
    public TimeSpan Duration { get; }
    public TimeSpan Elapsed { get; private set; }
    public bool IsPlaying { get; private set; }
    public double Progress => Math.Clamp(Elapsed.TotalSeconds / Duration.TotalSeconds, 0, 1);
    public MapPlaybackClock(TimeSpan duration)
    { if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration)); Duration = duration; }
    public void Play() { if (Progress >= 1) Elapsed = TimeSpan.Zero; IsPlaying = true; }
    public void Pause() => IsPlaying = false;
    public void Reset() { Elapsed = TimeSpan.Zero; IsPlaying = false; }
    public void Advance(TimeSpan delta)
    {
        if (!IsPlaying || delta <= TimeSpan.Zero) return;
        Elapsed = delta >= Duration - Elapsed ? Duration : Elapsed + delta;
        if (Elapsed >= Duration) IsPlaying = false;
    }
    public void Seek(double progress)
    { Elapsed = TimeSpan.FromTicks((long)Math.Round(Duration.Ticks * Math.Clamp(progress, 0, 1))); IsPlaying = false; }
}
