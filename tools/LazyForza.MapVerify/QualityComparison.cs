using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LazyForza.MapVerify;

public static class QualityComparison
{
    public static byte[] Pixels(MapPackage package, QualitySample sample)
    {
        if (sample.X < 0 || sample.Y < 0 || sample.Width is < 1 or > 4096 || sample.Height is < 1 or > 4096 ||
            (long)sample.X + sample.Width > package.Map.Width || (long)sample.Y + sample.Height > package.Map.Height)
            throw new InvalidDataException("画质对照区域无效。");
        var factor = package.Manifest.Levels[0].Downsample;
        var left = sample.X / factor; var top = sample.Y / factor;
        var right = MapPackage.DivideUp(sample.X + sample.Width, factor); var bottom = MapPackage.DivideUp(sample.Y + sample.Height, factor);
        var width = right - left; var height = bottom - top; var pixels = new byte[width * height * 4];
        foreach (var key in package.TilesIn(new(sample.X, sample.Y, sample.Width, sample.Height), factor))
        {
            var size = package.TileImageSize(key); var tile = TileCodec.DecodeRgba(package.ReadTile(key), size.Width, size.Height);
            var x0 = Math.Max(left, key.X * 512); var x1 = Math.Min(right, key.X * 512 + size.Width - 2);
            var y0 = Math.Max(top, key.Y * 512); var y1 = Math.Min(bottom, key.Y * 512 + size.Height - 2);
            for (var y = y0; y < y1; y++)
                Buffer.BlockCopy(tile, ((y - key.Y * 512 + 1) * size.Width + x0 - key.X * 512 + 1) * 4,
                    pixels, ((y - top) * width + x0 - left) * 4, (x1 - x0) * 4);
        }
        if (factor == 1) return pixels;
        // Sample centers use native coordinates even when the crop starts between reduced-resolution pixels.
        var result = new byte[sample.Width * sample.Height * 4];
        for (var y = 0; y < sample.Height; y++) for (var x = 0; x < sample.Width; x++)
        {
            var sx = Math.Clamp((sample.X + x + .5) / factor - left - .5, 0, width - 1);
            var sy = Math.Clamp((sample.Y + y + .5) / factor - top - .5, 0, height - 1);
            var x0 = (int)sx; var y0 = (int)sy; var x1 = Math.Min(x0 + 1, width - 1); var y1 = Math.Min(y0 + 1, height - 1);
            var fx = sx - x0; var fy = sy - y0; var destination = (y * sample.Width + x) * 4;
            var a = (y0 * width + x0) * 4; var b = (y0 * width + x1) * 4; var c = (y1 * width + x0) * 4; var d = (y1 * width + x1) * 4;
            var wa = (1 - fx) * (1 - fy) * pixels[a + 3]; var wb = fx * (1 - fy) * pixels[b + 3];
            var wc = (1 - fx) * fy * pixels[c + 3]; var wd = fx * fy * pixels[d + 3]; var alpha = wa + wb + wc + wd;
            result[destination + 3] = (byte)Math.Round(alpha);
            for (var channel = 0; channel < 3; channel++)
                result[destination + channel] = alpha == 0 ? (byte)0 : (byte)Math.Round(
                    (wa * pixels[a + channel] + wb * pixels[b + channel] + wc * pixels[c + channel] + wd * pixels[d + channel]) / alpha);
        }
        return result;
    }
    public static SampleMetric Measure(string id, byte[] original, byte[] compared)
    {
        if (original.Length != compared.Length) throw new ArgumentException("画质对照尺寸不一致。");
        double squared = 0, absolute = 0, roads = 0; long count = 0, roadCount = 0;
        for (var i = 0; i < original.Length; i += 4)
        {
            if (original[i + 3] != 255) continue;
            var road = original[i] >= 220 && original[i + 1] >= 220 && original[i + 2] >= 220;
            for (var c = 0; c < 3; c++)
            {
                var difference = Math.Abs(original[i + c] - compared[i + c]); squared += difference * difference; absolute += difference; count++;
                if (road) { roads += difference; roadCount++; }
            }
        }
        return new(id, squared == 0 ? 100 : 10 * Math.Log10(255d * 255 / (squared / Math.Max(1, count))),
            absolute / Math.Max(1, count), roads / Math.Max(1, roadCount));
    }
    public static BitmapSource Bitmap(byte[] rgba, int width, int height)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = rgba[i + 3]; }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4); bitmap.Freeze(); return bitmap;
    }
}
