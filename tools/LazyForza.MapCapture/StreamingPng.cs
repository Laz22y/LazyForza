using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LazyForza.MapCapture;

// Bounded-memory RGBA PNG writer/validator. Large maps never require a whole-canvas bitmap.
public sealed class StreamingPng : IDisposable
{
    private readonly FileStream file;
    private readonly IdatWriter chunks;
    private readonly ZLibStream compressed;
    private readonly int width, height;
    private int rows;
    private bool disposed;
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    public StreamingPng(string path, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        this.width = width; this.height = height;
        file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(Signature);
        Span<byte> header = stackalloc byte[13]; header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; header[9] = 6; WriteChunk(file, "IHDR", header);
        chunks = new IdatWriter(file); compressed = new ZLibStream(chunks, CompressionLevel.Optimal, true);
    }
    public void WriteRow(ReadOnlySpan<byte> rgba)
    {
        if (disposed || rgba.Length != checked(width * 4) || rows >= height) throw new InvalidOperationException("Invalid PNG row.");
        compressed.WriteByte(0); compressed.Write(rgba); rows++;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try
        {
            compressed.Dispose(); chunks.Flush();
            if (rows == height) WriteChunk(file, "IEND", []);
            file.Flush(true);
        }
        finally { file.Dispose(); }
    }
    public static void Verify(string path, int width, int height, CancellationToken token, IReadOnlyList<PixelRect>? validRegions = null)
    {
        if (validRegions is not null)
        {
            foreach (var region in validRegions)
                region.Validate(width, height);
            if (validRegions.Count == 0 || MapRegions.Bounds(validRegions) != new PixelRect(0, 0, width, height) ||
                MapRegions.Area(MapRegions.Union(validRegions)) != MapRegions.Area(validRegions))
                throw new InvalidDataException("地图有效范围无效或相互重叠。");
        }
        using var file = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[8]; file.ReadExactly(signature);
        if (!signature.SequenceEqual(Signature)) throw new InvalidDataException("Invalid PNG signature.");
        var (type, header) = ReadChunk(file);
        if (type != "IHDR" || header.Length != 13 || BinaryPrimitives.ReadInt32BigEndian(header) != width ||
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)) != height || header[8] != 8 || header[9] != 6 ||
            header[10] != 0 || header[11] != 0 || header[12] != 0) throw new InvalidDataException("Invalid PNG header.");
        using var data = new IdatReader(file); using var zlib = new ZLibStream(data, CompressionMode.Decompress, true);
        var row = new byte[checked(width * 4)];
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            if (zlib.ReadByte() != 0) throw new InvalidDataException("Invalid PNG scanline.");
            zlib.ReadExactly(row);
            var regions = validRegions?.Where(r => r.Y <= y && r.Bottom > y).OrderBy(r => r.X).ToArray();
            var span = 0;
            for (var x = 0; x < width; x++)
            {
                while (regions is not null && span < regions.Length && x >= regions[span].Right) span++;
                var expected = regions is null || (span < regions.Length && x >= regions[span].X) ? 255 : 0;
                if (row[x * 4 + 3] != expected) throw new InvalidDataException("最终地图的像素覆盖与有效范围不符。");
            }
        }
        if (zlib.ReadByte() != -1) throw new InvalidDataException("PNG size mismatch.");
        data.Finish();
        if (file.Position != file.Length) throw new InvalidDataException("PNG trailing data.");
    }

    private static void WriteChunk(Stream file, string type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> head = stackalloc byte[8]; BinaryPrimitives.WriteInt32BigEndian(head, bytes.Length);
        Encoding.ASCII.GetBytes(type, head[4..]); file.Write(head); file.Write(bytes);
        var crc = Crc(head[4..], 0xFFFFFFFF); crc = Crc(bytes, crc) ^ 0xFFFFFFFF;
        Span<byte> tail = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(tail, crc); file.Write(tail);
    }
    private static (string Type, byte[] Data) ReadChunk(Stream file)
    {
        Span<byte> head = stackalloc byte[8]; file.ReadExactly(head);
        var size = BinaryPrimitives.ReadInt32BigEndian(head);
        if (size < 0 || size > 65536) throw new InvalidDataException("Invalid PNG chunk size.");
        var bytes = new byte[size]; file.ReadExactly(bytes);
        Span<byte> tail = stackalloc byte[4]; file.ReadExactly(tail);
        var crc = Crc(bytes, Crc(head[4..], 0xFFFFFFFF)) ^ 0xFFFFFFFF;
        if (crc != BinaryPrimitives.ReadUInt32BigEndian(tail)) throw new InvalidDataException("PNG CRC mismatch.");
        return (Encoding.ASCII.GetString(head[4..]), bytes);
    }
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    { var c = (uint)i; for (var j = 0; j < 8; j++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    private static uint Crc(ReadOnlySpan<byte> bytes, uint value)
    { foreach (var b in bytes) value = CrcTable[(value ^ b) & 255] ^ (value >> 8); return value; }

    private abstract class ForwardStream : Stream
    {
        public override bool CanSeek => false; public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
    private sealed class IdatWriter(Stream target) : ForwardStream
    {
        private readonly byte[] buffer = new byte[65536]; private int used;
        public override bool CanRead => false; public override bool CanWrite => true;
        public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            while (!bytes.IsEmpty)
            {
                var count = Math.Min(buffer.Length - used, bytes.Length); bytes[..count].CopyTo(buffer.AsSpan(used));
                used += count; bytes = bytes[count..]; if (used == buffer.Length) Flush();
            }
        }
        public override void Flush() { if (used == 0) return; WriteChunk(target, "IDAT", buffer.AsSpan(0, used)); used = 0; }
    }
    private sealed class IdatReader(Stream source) : ForwardStream
    {
        private byte[] buffer = []; private int offset; private bool ended;
        public override bool CanRead => true; public override bool CanWrite => false;
        public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
        public override void Flush() { }
        public override int Read(byte[] b, int o, int n) => Read(b.AsSpan(o, n));
        public override int Read(Span<byte> destination)
        {
            if (destination.IsEmpty) return 0;
            while (offset == buffer.Length && !ended)
            {
                var (type, bytes) = ReadChunk(source); offset = 0; buffer = bytes;
                if (type == "IEND" && bytes.Length == 0) { ended = true; return 0; }
                if (type != "IDAT") throw new InvalidDataException("Unexpected PNG chunk.");
            }
            if (ended) return 0;
            var count = Math.Min(destination.Length, buffer.Length - offset);
            buffer.AsSpan(offset, count).CopyTo(destination); offset += count; return count;
        }
        public void Finish()
        {
            if (offset != buffer.Length) throw new InvalidDataException("Unused compressed PNG data.");
            if (!ended)
            {
                var (type, bytes) = ReadChunk(source);
                if (type != "IEND" || bytes.Length != 0) throw new InvalidDataException("PNG is not complete.");
                ended = true;
            }
        }
    }
}
