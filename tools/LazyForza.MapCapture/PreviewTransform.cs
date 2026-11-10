namespace LazyForza.MapCapture;

internal sealed class PreviewTransform
{
    public double Scale { get; private set; } = 1;
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }
    public bool IsFit { get; private set; } = true;
    private double imageWidth = 1, imageHeight = 1, viewWidth = 1, viewHeight = 1;
    private double FitScale => Math.Min(viewWidth / imageWidth, viewHeight / imageHeight);

    public void SetImage(double width, double height)
    {
        imageWidth = Math.Max(1, width); imageHeight = Math.Max(1, height); Fit();
    }

    public void Resize(double width, double height)
    {
        var center = ToImage(viewWidth / 2, viewHeight / 2);
        viewWidth = Math.Max(1, width); viewHeight = Math.Max(1, height);
        if (IsFit) Fit();
        else
        {
            Scale = Math.Clamp(Scale, Math.Min(FitScale, 1), 8);
            OffsetX = viewWidth / 2 - center.X * Scale; OffsetY = viewHeight / 2 - center.Y * Scale; ClampOffsets();
        }
    }

    public void Fit()
    {
        IsFit = true; Scale = Math.Min(FitScale, 8);
        OffsetX = (viewWidth - imageWidth * Scale) / 2; OffsetY = (viewHeight - imageHeight * Scale) / 2;
    }

    public void ZoomAt(double scale, double anchorX, double anchorY)
    {
        var anchor = ToImage(anchorX, anchorY); IsFit = false;
        Scale = Math.Clamp(scale, Math.Min(FitScale, 1), 8);
        OffsetX = anchorX - anchor.X * Scale; OffsetY = anchorY - anchor.Y * Scale; ClampOffsets();
    }

    public void PanBy(double x, double y)
    {
        OffsetX += x; OffsetY += y; ClampOffsets();
    }

    public (double X, double Y) ToImage(double x, double y) => ((x - OffsetX) / Scale, (y - OffsetY) / Scale);
    public (double X, double Y) ToView(double x, double y) => (x * Scale + OffsetX, y * Scale + OffsetY);
    private void ClampOffsets()
    {
        static double Clamp(double offset, double imageSize, double viewportSize) => imageSize <= viewportSize
            ? (viewportSize - imageSize) / 2 : Math.Clamp(offset, viewportSize - imageSize, 0);
        OffsetX = Clamp(OffsetX, imageWidth * Scale, viewWidth); OffsetY = Clamp(OffsetY, imageHeight * Scale, viewHeight);
    }
}
