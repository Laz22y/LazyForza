using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LazyForza.MapVerify;

// A sequential writer keeps a native-resolution road export independent of maximum bitmap size.
public sealed class PngRowWriter : IDisposable
{
    private readonly FileStream file;
    private readonly ChunkStream chunks;
    private readonly ZLibStream compressed;
    private readonly int width, height;
    private int rows;
    private bool disposed;
    public PngRowWriter(string path, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        this.width = width; this.height = height;
        file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13]; header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; header[9] = 6; Chunk(file, "IHDR", header);
        chunks = new(file); compressed = new(chunks, CompressionLevel.Optimal, true);
    }
    public void WriteRow(ReadOnlySpan<byte> rgba)
    {
        if (disposed || rgba.Length != checked(width * 4) || rows >= height) throw new InvalidOperationException("PNG 行数或宽度不符。");
        compressed.WriteByte(0); compressed.Write(rgba); rows++;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try { compressed.Dispose(); chunks.Flush(); if (rows == height) Chunk(file, "IEND", []); file.Flush(true); }
        finally { file.Dispose(); }
    }
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    { var c = (uint)i; for (var j = 0; j < 8; j++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    private static uint Crc(ReadOnlySpan<byte> bytes, uint value)
    { foreach (var b in bytes) value = Table[(value ^ b) & 255] ^ (value >> 8); return value; }
    private static void Chunk(Stream stream, string type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> head = stackalloc byte[8]; BinaryPrimitives.WriteInt32BigEndian(head, bytes.Length);
        Encoding.ASCII.GetBytes(type, head[4..]); stream.Write(head); stream.Write(bytes);
        Span<byte> tail = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(tail, Crc(bytes, Crc(head[4..], uint.MaxValue)) ^ uint.MaxValue); stream.Write(tail);
    }
    private sealed class ChunkStream(Stream target) : Stream
    {
        private readonly byte[] buffer = new byte[65536]; private int used;
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            while (!bytes.IsEmpty)
            {
                var n = Math.Min(buffer.Length - used, bytes.Length); bytes[..n].CopyTo(buffer.AsSpan(used)); used += n; bytes = bytes[n..];
                if (used == buffer.Length) Flush();
            }
        }
        public override void Flush() { if (used == 0) return; Chunk(target, "IDAT", buffer.AsSpan(0, used)); used = 0; }
    }
}
