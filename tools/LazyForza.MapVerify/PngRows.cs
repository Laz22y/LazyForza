using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LazyForza.MapVerify;

// Sequential RGBA8 reader for captured maps. Working memory is two rows plus one bounded IDAT chunk.
public sealed class PngRows : IDisposable
{
    private readonly FileStream file;
    private readonly IdatStream idat;
    private readonly ZLibStream compressed;
    private byte[] previous, current;
    private int row;
    public int Width { get; }
    public int Height { get; }
    public PngRows(string path)
    {
        file = File.OpenRead(path);
        try
        {
            Span<byte> signature = stackalloc byte[8]; file.ReadExactly(signature);
            if (!signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) throw new InvalidDataException("不是 PNG 地图。");
            var (type, head) = Chunk(file);
            if (type != "IHDR" || head.Length != 13 || head[8] != 8 || head[9] != 6 || head[10] != 0 || head[11] != 0 || head[12] != 0)
                throw new InvalidDataException("需要采集工具导出的 8 位 RGBA、非交错 PNG。");
            Width = BinaryPrimitives.ReadInt32BigEndian(head); Height = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(4));
            if (Width is < 1 or > 100000 || Height is < 1 or > 100000) throw new InvalidDataException("PNG 尺寸无效。");
            previous = new byte[checked(Width * 4)]; current = new byte[previous.Length];
            idat = new(file); compressed = new(idat, CompressionMode.Decompress, true);
        }
        catch { file.Dispose(); throw; }
    }
    public byte[] ReadRow()
    {
        if (row >= Height) throw new InvalidOperationException("所有图片行均已读取。");
        var filter = compressed.ReadByte(); compressed.ReadExactly(current);
        if (filter is < 0 or > 4) throw new InvalidDataException("PNG 过滤方式无效。");
        if (filter != 0)
            for (var i = 0; i < current.Length; i++)
            {
                var a = i >= 4 ? current[i - 4] : 0; var b = previous[i]; var c = i >= 4 ? previous[i - 4] : 0;
                var prediction = filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 };
                current[i] = unchecked((byte)(current[i] + prediction));
            }
        (previous, current) = (current, previous); row++; return previous;
    }
    public void Finish()
    {
        if (row != Height || compressed.ReadByte() != -1) throw new InvalidDataException("PNG 行数不符。");
        idat.Finish();
        if (file.Position != file.Length) throw new InvalidDataException("PNG 末尾存在额外数据。");
    }
    private static int Paeth(int a, int b, int c)
    { var p = a + b - c; var pa = Math.Abs(p - a); var pb = Math.Abs(p - b); var pc = Math.Abs(p - c); return pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    { var value = (uint)i; for (var bit = 0; bit < 8; bit++) value = (value & 1) == 0 ? value >> 1 : 0xEDB88320 ^ (value >> 1); return value; }).ToArray();
    private static uint Crc(ReadOnlySpan<byte> bytes, uint value)
    { foreach (var b in bytes) value = Table[(value ^ b) & 255] ^ (value >> 8); return value; }
    private static (string Type, byte[] Data) Chunk(Stream stream)
    {
        Span<byte> head = stackalloc byte[8]; stream.ReadExactly(head);
        var length = BinaryPrimitives.ReadInt32BigEndian(head);
        if (length is < 0 or > 16 * 1024 * 1024) throw new InvalidDataException("PNG 数据块过大。");
        var data = new byte[length]; stream.ReadExactly(data); Span<byte> crc = stackalloc byte[4]; stream.ReadExactly(crc);
        if ((Crc(data, Crc(head[4..], 0xFFFFFFFF)) ^ 0xFFFFFFFF) != BinaryPrimitives.ReadUInt32BigEndian(crc))
            throw new InvalidDataException("PNG 数据校验失败。");
        return (Encoding.ASCII.GetString(head[4..]), data);
    }
    public void Dispose() { compressed.Dispose(); idat.Dispose(); file.Dispose(); }
    private sealed class IdatStream(Stream file) : Stream
    {
        private byte[] bytes = []; private int offset; private bool ended, started;
        public override int Read(byte[] buffer, int index, int count) => Read(buffer.AsSpan(index, count));
        public override int Read(Span<byte> destination)
        {
            if (destination.Length == 0) return 0;
            while (offset == bytes.Length && !ended)
            {
                var (type, data) = Chunk(file);
                if (type == "IDAT") { started = true; bytes = data; offset = 0; }
                else if (type == "IEND" && data.Length == 0) { ended = true; return 0; }
                else if (started || !char.IsLower(type[0])) throw new InvalidDataException("PNG 数据块顺序无效。");
            }
            var length = Math.Min(destination.Length, bytes.Length - offset);
            bytes.AsSpan(offset, length).CopyTo(destination); offset += length; return length;
        }
        public void Finish()
        {
            if (offset != bytes.Length) throw new InvalidDataException("PNG 压缩流含多余数据。");
            if (!ended) { var (type, data) = Chunk(file); if (type != "IEND" || data.Length != 0) throw new InvalidDataException("PNG 未完整结束。"); ended = true; }
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
