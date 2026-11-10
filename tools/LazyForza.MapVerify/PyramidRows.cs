namespace LazyForza.MapVerify;

// Every level has one 512-row strip. One-pixel gutters prevent interpolation seams.
public sealed class PyramidRows
{
    private const int Tile = 512;
    private readonly int width, height, factor, stride;
    private readonly byte[] strip, pending;
    private readonly PyramidRows? next;
    private readonly Action<int, int, int, int, byte[]> emit;
    private int count, y, rows;
    private bool hasPending;
    public PyramidRows(int width, int height, int factor, Action<int, int, int, int, byte[]> emit)
    {
        this.width = width; this.height = height; this.factor = factor; this.emit = emit; stride = width * 4;
        strip = new byte[stride * (Tile + 2)]; pending = new byte[stride];
        if (Math.Max(width, height) > Tile) next = new(MapPackage.DivideUp(width, 2), MapPackage.DivideUp(height, 2), factor * 2, emit);
    }
    public void Add(byte[] row)
    {
        if (row.Length != stride || rows >= height) throw new InvalidDataException("地图行长度不符。");
        row.CopyTo(strip, (count + 1) * stride);
        if (rows == 0) row.CopyTo(strip, 0);
        rows++; count++;
        if (count == Tile + 1)
        {
            Emit(Tile);
            Buffer.BlockCopy(strip, Tile * stride, strip, 0, stride * 2);
            count = 1; y += Tile;
        }
        if (next is not null)
        {
            if (hasPending) { next.Add(Half(pending, row)); hasPending = false; }
            else { row.CopyTo(pending, 0); hasPending = true; }
        }
    }
    public void Finish()
    {
        if (rows != height) throw new InvalidDataException("地图行数不符。");
        if (count > 0) { Buffer.BlockCopy(strip, count * stride, strip, (count + 1) * stride, stride); Emit(count); }
        if (next is not null) { if (hasPending) next.Add(Half(pending, pending)); next.Finish(); }
    }
    private void Emit(int bodyHeight)
    {
        Parallel.For(0, MapPackage.DivideUp(width, Tile), new ParallelOptions { MaxDegreeOfParallelism = 4 }, tileX =>
        {
            var bodyWidth = Math.Min(Tile, width - tileX * Tile); var tw = bodyWidth + 2;
            var pixels = new byte[tw * (bodyHeight + 2) * 4];
            for (var row = 0; row < bodyHeight + 2; row++)
            {
                var source = row * stride + tileX * Tile * 4; var dest = row * tw * 4;
                Buffer.BlockCopy(strip, row * stride + Math.Max(0, tileX * Tile - 1) * 4, pixels, dest, 4);
                Buffer.BlockCopy(strip, source, pixels, dest + 4, bodyWidth * 4);
                Buffer.BlockCopy(strip, row * stride + Math.Min(width - 1, tileX * Tile + bodyWidth) * 4, pixels, dest + (bodyWidth + 1) * 4, 4);
            }
            emit(factor, tileX, y / Tile, bodyHeight, pixels);
        });
    }
    private byte[] Half(byte[] first, byte[] second)
    {
        var result = new byte[MapPackage.DivideUp(width, 2) * 4];
        for (var x = 0; x < width; x += 2)
        {
            var i = x * 4; var j = Math.Min(x + 1, width - 1) * 4; var dest = (x / 2) * 4;
            var alpha = first[i + 3] + first[j + 3] + second[i + 3] + second[j + 3];
            result[dest + 3] = (byte)((alpha + 2) / 4);
            for (var channel = 0; channel < 3; channel++)
                result[dest + channel] = alpha == 0 ? (byte)0 : (byte)((first[i + channel] * first[i + 3] + first[j + channel] * first[j + 3] +
                    second[i + channel] * second[i + 3] + second[j + channel] * second[j + 3] + alpha / 2) / alpha);
        }
        return result;
    }
}
