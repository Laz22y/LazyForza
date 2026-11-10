using OpenCvSharp;

namespace LazyForza.MapCapture;

// An explicitly prepared export may use overview pixels in selected background
// regions. The original survey rectangle and native capture history are retained.
public sealed class CompositePlan
{
    public int Version { get; init; } = 1;
    public PixelRect OutputBounds { get; init; } = new(0, 0, 1, 1);
    public List<PixelRect> BackgroundRegions { get; init; } = [];
    public List<PixelRect> DetailRegions { get; init; } = [];
    public List<PixelRect> TransparentRegions { get; init; } = [];

    public void Validate(CaptureManifest manifest)
    {
        if (Version != 1 || manifest.SurveyPlan is null || OutputBounds.Width < 1 || OutputBounds.Height < 1 ||
            (long)OutputBounds.Width * OutputBounds.Height > manifest.Profile.MaximumPixels || DetailRegions.Count == 0 ||
            BackgroundRegions.Count > 100000 || DetailRegions.Count > 100000 || TransparentRegions.Count > 100000 ||
            BackgroundRegions.Concat(DetailRegions).Concat(TransparentRegions).Any(r => r.Width < 1 || r.Height < 1) ||
            MapRegions.Subtract([OutputBounds], manifest.SurveyPlan.RequiredRegions).Count != 0 ||
            MapRegions.Subtract(BackgroundRegions.Concat(DetailRegions).Concat(TransparentRegions), [OutputBounds]).Count != 0 ||
            MapRegions.Subtract([OutputBounds], BackgroundRegions.Concat(DetailRegions).Concat(TransparentRegions)).Count != 0 ||
            BackgroundRegions.Any(b => DetailRegions.Any(b.Intersects)) ||
            TransparentRegions.Any(b => DetailRegions.Concat(BackgroundRegions).Any(b.Intersects)))
            throw new InvalidDataException("总览填充范围无效。");
    }

    public Mat LoadOverview(CaptureSession session)
    {
        Validate(session.Manifest);
        var path = Path.Combine(session.DirectoryPath, "overview.png"); CaptureSession.RejectLinks(path);
        if (CaptureSession.Hash(path) != session.Manifest.SurveyPlan!.OverviewSha256)
            throw new InvalidDataException("总览图片校验失败。");
        var image = Cv2.ImRead(path, ImreadModes.Unchanged);
        if (image.Empty() || image.Type() != MatType.CV_8UC4)
        { image.Dispose(); throw new InvalidDataException("总览图片格式无效。"); }
        return image;
    }

    public void VerifyBackground(CaptureSession session, CancellationToken token)
    {
        using var overview = LoadOverview(session);
        long filled = 0;
        var width = OutputBounds.Width;
        var bandHeight = Math.Clamp(12_000_000 / width, 16, 512);
        for (var y = 0; y < OutputBounds.Height; y += bandHeight)
        {
            token.ThrowIfCancellationRequested();
            var rows = Math.Min(bandHeight, OutputBounds.Height - y);
            filled += FillBand(overview, session.Manifest.SurveyPlan!.Location, new byte[width * rows * 4],
                new ushort[width * rows], width, y, rows, token);
        }
        if (filled != MapRegions.Area(BackgroundRegions))
            throw new InvalidDataException("指定背景中仍有总览未拍到的像素，请先补充总览或确认外角透明范围。");
    }

    internal unsafe long FillBand(Mat overview, GuideLocation location, byte[] pixels, ushort[] weights,
        int width, int bandY, int rows, CancellationToken token)
    {
        using var transform = new Mat(2, 3, MatType.CV_64FC1, Scalar.All(0));
        transform.Set(0, 0, location.Scale); transform.Set(1, 1, location.Scale);
        transform.Set(0, 2, location.X + OutputBounds.X * location.Scale);
        transform.Set(1, 2, location.Y + (OutputBounds.Y + bandY) * location.Scale);
        using var background = new Mat();
        Cv2.WarpAffine(overview, background, transform, new Size(width, rows),
            InterpolationFlags.Linear | InterpolationFlags.WarpInverseMap, BorderTypes.Constant, Scalar.All(0));
        long filled = 0;
        for (var row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            var worldY = OutputBounds.Y + bandY + row;
            var spans = BackgroundRegions.Where(r => r.Y <= worldY && r.Bottom > worldY);
            var source = (byte*)background.Ptr(row);
            foreach (var span in spans)
            for (var x = Math.Max(0, span.X - OutputBounds.X); x < Math.Min(width, span.Right - OutputBounds.X); x++)
            {
                var index = row * width + x;
                // Overview voids stay void; only explicit background and fully
                // opaque source samples may fill a missing native pixel.
                if (weights[index] != 0 || source[x * 4 + 3] != 255) continue;
                pixels[index * 4] = source[x * 4 + 2]; pixels[index * 4 + 1] = source[x * 4 + 1];
                pixels[index * 4 + 2] = source[x * 4]; pixels[index * 4 + 3] = 255;
                weights[index] = 1; filled++;
            }
        }
        return filled;
    }
}
