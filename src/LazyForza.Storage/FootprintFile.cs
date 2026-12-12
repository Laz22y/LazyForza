using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LazyForza.Domain;

namespace LazyForza.Storage;

public static class FootprintFile
{
    private static readonly byte[] Magic = "LFZFOOT1"u8.ToArray();
    private static readonly object[] FileGates = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();
    public const int MaximumPoints = 4000;
    public static string ResolvePath(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var result = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!result.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(result) != ".lfzfoot")
            throw new InvalidDataException("Invalid footprint path.");
        return result;
    }
    public static void Write(string root, FootprintChunk chunk)
    {
        Validate(chunk);
        var path = ResolvePath(root, chunk.Summary.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var payload = new MemoryStream();
        using (var gzip = new GZipStream(payload, CompressionLevel.Optimal, true))
        using (var writer = new BinaryWriter(gzip, Encoding.UTF8, true))
        {
            var metadata = JsonSerializer.SerializeToUtf8Bytes(chunk.Summary);
            writer.Write(metadata.Length); writer.Write(metadata); writer.Write(chunk.Points.Count);
            foreach (var point in chunk.Points)
            {
                writer.Write(point.ElapsedMilliseconds); writer.Write(point.Position.X); writer.Write(point.Position.Y);
                writer.Write(point.Position.Z); writer.Write(point.Speed); writer.Write(point.Flags);
            }
        }
        var bytes = payload.ToArray();
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(Magic); output.Write(SHA256.HashData(bytes)); output.Write(bytes); output.Flush(true); }
            lock (Gate(path))
            {
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static FootprintChunk Read(string path)
    {
        lock (Gate(path)) return ReadCore(path);
    }
    // Windows replacement can briefly remove the destination name. Serialize readers of the same
    // bounded chunk with its replacement; fixed stripes avoid retaining one lock per history file.
    private static object Gate(string path) => FileGates[(StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(path)) & int.MaxValue) % FileGates.Length];
    private static FootprintChunk ReadCore(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (input.Length is < 44 or > 512_000) throw new InvalidDataException("Invalid footprint length.");
        using var reader = new BinaryReader(input);
        if (!reader.ReadBytes(8).SequenceEqual(Magic)) throw new InvalidDataException("Unsupported footprint format.");
        var digest = reader.ReadBytes(32); var bytes = reader.ReadBytes(checked((int)input.Length - 40));
        if (!CryptographicOperations.FixedTimeEquals(digest, SHA256.HashData(bytes))) throw new InvalidDataException("Footprint checksum mismatch.");
        using var compressed = new MemoryStream(bytes);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var data = new BinaryReader(gzip);
        var length = data.ReadInt32();
        if (length is < 1 or > 8192) throw new InvalidDataException("Invalid footprint metadata.");
        var metadata = data.ReadBytes(length);
        if (metadata.Length != length) throw new InvalidDataException("Incomplete footprint metadata.");
        var summary = JsonSerializer.Deserialize<FootprintSummary>(metadata) ?? throw new InvalidDataException("Missing footprint metadata.");
        var count = data.ReadInt32();
        if (count is < 1 or > MaximumPoints) throw new InvalidDataException("Invalid footprint point count.");
        var points = new FootprintPoint[count];
        for (var i = 0; i < count; i++) points[i] = new(data.ReadUInt32(), new(data.ReadSingle(), data.ReadSingle(), data.ReadSingle()), data.ReadSingle(), data.ReadUInt32());
        if (gzip.ReadByte() != -1) throw new InvalidDataException("Unexpected footprint content.");
        var result = new FootprintChunk(summary, points); Validate(result); return result;
    }
    private static void Validate(FootprintChunk chunk)
    {
        var s = chunk.Summary;
        if (s.FormatVersion != 1 || s.AlgorithmVersion != 1 || s.Source != TelemetrySourceKind.Live || !TrackWorld.IsKnown(s.MapId) ||
            s.Id == Guid.Empty || s.PointCount != chunk.Points.Count || s.PointCount is < 1 or > MaximumPoints ||
            s.EndedAt < s.StartedAt || (s.EndedAt - s.StartedAt).TotalMinutes > 10 || s.UtcOffsetMinutes is < -840 or > 840 ||
            !double.IsFinite(s.DistanceMeters) || s.DistanceMeters < 0 || !double.IsFinite(s.DrivingSeconds) || s.DrivingSeconds < 0 ||
            !double.IsFinite(s.MovingSeconds) || s.MovingSeconds < 0 || s.MovingSeconds > s.DrivingSeconds ||
            !double.IsFinite(s.MaximumSpeed) || s.MaximumSpeed is < 0 or > 250)
            throw new InvalidDataException("Invalid footprint summary.");
        uint previous = 0;
        foreach (var p in chunk.Points)
        {
            if (p.ElapsedMilliseconds < previous || p.ElapsedMilliseconds > 600_000 || p.Flags != 0 ||
                !float.IsFinite(p.Position.X) || !float.IsFinite(p.Position.Y) || !float.IsFinite(p.Position.Z) ||
                !float.IsFinite(p.Speed) || p.Speed is < 0 or > 250) throw new InvalidDataException("Invalid footprint point.");
            previous = p.ElapsedMilliseconds;
        }
    }
}
