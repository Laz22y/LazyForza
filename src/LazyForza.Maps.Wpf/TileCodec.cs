using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace LazyForza.Maps.Wpf;

public static class TileCodec
{
    public static byte[] Encode(byte[] rgba, int width, int height, string codec, int quality)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Marshal.Copy(rgba, 0, bitmap.GetPixels(), checked(width * height * 4));
        using var image = SKImage.FromBitmap(bitmap);
        var format = codec switch { "webp" => SKEncodedImageFormat.Webp, "jpeg" => SKEncodedImageFormat.Jpeg, "png" => SKEncodedImageFormat.Png, _ => throw new ArgumentException("未知编码。") };
        // JPEG cannot represent alpha. Preserve the transparent corner using PNG tiles.
        if (format == SKEncodedImageFormat.Jpeg && Enumerable.Range(0, width * height).Any(i => rgba[i * 4 + 3] != 255))
            format = SKEncodedImageFormat.Png;
        using var data = image.Encode(format, quality) ?? throw new InvalidDataException("地图图片编码失败。");
        return data.ToArray();
    }

    public static BitmapSource Decode(byte[] encoded, int expectedWidth, int expectedHeight)
    {
        using var stream = new SKMemoryStream(encoded);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("无法解码地图分块。");
        if (codec.Info.Width != expectedWidth || codec.Info.Height != expectedHeight || expectedWidth > 1024 || expectedHeight > 1024)
            throw new InvalidDataException("地图分块尺寸不符。");
        var info = new SKImageInfo(expectedWidth, expectedHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("地图分块已损坏。");
        var result = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Pbgra32, null,
            bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        result.Freeze(); return result;
    }

    public static byte[] DecodeRgba(byte[] encoded, int width, int height)
    {
        using var stream = new SKMemoryStream(encoded); using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("图片解码失败。");
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        if (codec.Info.Width != width || codec.Info.Height != height) throw new InvalidDataException("图片尺寸不符。");
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("图片已损坏。");
        var pixels = new byte[bitmap.ByteCount]; Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length); return pixels;
    }

    // Runs on the bounded tile worker, never on the composition/UI thread. Retains premultiplied alpha.
    public static BitmapSource Mute(BitmapSource source)
    {
        var original = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        var stride = original.PixelWidth * 4; var pixels = new byte[stride * original.PixelHeight]; original.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3]; var gray = .0722 * pixels[i] + .7152 * pixels[i + 1] + .2126 * pixels[i + 2];
            for (var channel = 0; channel < 3; channel++)
                pixels[i + channel] = (byte)Math.Clamp(((gray * .96 + pixels[i + channel] * .04 - alpha * .5) * 1.13 + alpha * .5) * .75, 0, alpha);
        }
        var muted = BitmapSource.Create(original.PixelWidth, original.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride); muted.Freeze(); return muted;
    }
}
