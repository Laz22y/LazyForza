namespace LazyForza.MapCapture;

public sealed record CalibrationTarget(int Id, int TileIndex, double X, double Y, bool Validation);
public sealed record CalibrationPoint(int TargetId, int TileIndex, double LocalPixelX, double LocalPixelY,
    bool Validation, PositionSample Position, double MarkerScore, string EvidenceFile, string EvidenceSha256);
public sealed record CalibrationResidual(int TargetId, bool Validation, double PixelX, double PixelY, double ErrorPixels, double ErrorMeters);
public sealed record AffineTransform(double A, double B, double C, double D, double E, double F)
{
    public (double X, double Y) Apply(double x, double y) => (A * x + B * y + C, D * x + E * y + F);
    public AffineTransform Inverse()
    {
        var determinant = A * E - B * D;
        if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-12) throw new InvalidDataException("标定转换不可逆。");
        return new(E / determinant, -B / determinant, (B * F - E * C) / determinant,
            -D / determinant, A / determinant, (D * C - A * F) / determinant);
    }
}
public sealed record WorldCalibration(int FormatVersion, string Method, string Source, string WorldAxes, string WorldUnit,
    string PixelConvention, AffineTransform WorldToPixel, AffineTransform PixelToWorld, int FitPointCount,
    int ValidationPointCount, double FitRmsPixels, double ValidationRmsPixels, double MaximumErrorPixels,
    double MaximumErrorMeters, double CoverageFraction, IReadOnlyList<CalibrationResidual> Residuals);

public static class CoordinateCalibration
{
    // Six fitting points and three held-out points; validation points never influence the fit.
    public static WorldCalibration Fit(CaptureManifest manifest, int originX, int originY)
    {
        var points = manifest.CalibrationPoints;
        if (points.Count < 9 || points.Select(p => p.TargetId).Distinct().Count() != points.Count)
            throw new InvalidDataException("至少需要 6 个标定点和 3 个独立检查点。");
        var measured = points.Select(p =>
        {
            if (p.TileIndex < 0 || p.TileIndex >= manifest.Tiles.Count || p.Position.PacketCount < 12 ||
                p.Position.LastReceivedAt - p.Position.FirstReceivedAt < TimeSpan.FromMilliseconds(800) ||
                p.Position.LastSequence <= p.Position.FirstSequence || p.Position.SpreadMeters is < 0 or > .35 ||
                p.MarkerScore < .9 || p.LocalPixelX < 0 || p.LocalPixelX >= manifest.Profile.Crop.Width ||
                p.LocalPixelY < 0 || p.LocalPixelY >= manifest.Profile.Crop.Height)
                throw new InvalidDataException("标定点缺少稳定遥测或有效图像定位。");
            var tile = manifest.Tiles[p.TileIndex];
            var values = new[] { p.Position.X, p.Position.Y, p.Position.Z, p.Position.SpreadMeters, p.MarkerScore, p.LocalPixelX, p.LocalPixelY, tile.X, tile.Y };
            if (values.Any(v => !double.IsFinite(v))) throw new InvalidDataException("标定点包含无效数值。");
            return new Measurement(p, tile.X + p.LocalPixelX - originX, tile.Y + p.LocalPixelY - originY);
        }).ToArray();
        var fit = measured.Where(p => !p.Point.Validation).ToArray();
        var checks = measured.Where(p => p.Point.Validation).ToArray();
        if (fit.Length < 6 || checks.Length < 3) throw new InvalidDataException("标定点或独立检查点不足。");
        var spanX = measured.Max(p => p.X) - measured.Min(p => p.X); var spanY = measured.Max(p => p.Y) - measured.Min(p => p.Y);
        if (spanX < 100 || spanY < 100) throw new InvalidDataException("标定点分布过于集中。");
        for (var i = 0; i < measured.Length; i++)
        for (var j = 0; j < i; j++)
            if (Hypot(measured[i].X - measured[j].X, measured[i].Y - measured[j].Y) < Math.Max(20, Hypot(spanX, spanY) * .025) ||
                Hypot(measured[i].Point.Position.X - measured[j].Point.Position.X, measured[i].Point.Position.Z - measured[j].Point.Position.Z) < 2)
                throw new InvalidDataException("标定地点重复或间距不足，请重新采集该点。");
        var coverage = HullArea(fit.Select(p => (p.X, p.Y))) / (spanX * spanY);
        if (coverage < .3 || fit.Max(p => p.X) - fit.Min(p => p.X) < spanX * .7 || fit.Max(p => p.Y) - fit.Min(p => p.Y) < spanY * .7)
            throw new InvalidDataException("标定点未充分覆盖地图，不能用局部结果代表整图。");
        var meanX = fit.Average(p => p.Point.Position.X); var meanZ = fit.Average(p => p.Point.Position.Z);
        var meanU = fit.Average(p => p.X); var meanV = fit.Average(p => p.Y);
        double xx = 0, xz = 0, zz = 0, xu = 0, zu = 0, xv = 0, zv = 0;
        foreach (var p in fit)
        {
            var x = p.Point.Position.X - meanX; var z = p.Point.Position.Z - meanZ;
            xx += x * x; xz += x * z; zz += z * z;
            xu += x * (p.X - meanU); zu += z * (p.X - meanU); xv += x * (p.Y - meanV); zv += z * (p.Y - meanV);
        }
        var det = xx * zz - xz * xz;
        if (det < 1e-5 * Math.Pow(xx + zz, 2)) throw new InvalidDataException("世界坐标采样接近共线，无法可靠标定。");
        var a = (xu * zz - zu * xz) / det; var b = (zu * xx - xu * xz) / det;
        var d = (xv * zz - zv * xz) / det; var e = (zv * xx - xv * xz) / det;
        var transform = new AffineTransform(a, b, meanU - a * meanX - b * meanZ, d, e, meanV - d * meanX - e * meanZ);
        var inverse = transform.Inverse();
        var residuals = measured.Select(p =>
        {
            var expected = transform.Apply(p.Point.Position.X, p.Point.Position.Z); var world = inverse.Apply(p.X, p.Y);
            return new CalibrationResidual(p.Point.TargetId, p.Point.Validation, p.X, p.Y,
                Hypot(p.X - expected.X, p.Y - expected.Y), Hypot(world.X - p.Point.Position.X, world.Y - p.Point.Position.Z));
        }).ToArray();
        if (residuals.Any(r => !double.IsFinite(r.ErrorPixels) || r.ErrorPixels > manifest.Profile.MaximumCalibrationErrorPixels))
            throw new InvalidDataException($"坐标标定误差过大（最大 {residuals.Max(r => r.ErrorPixels):F1} 像素），保留底图和采样点，可继续标定。");
        static double Rms(IEnumerable<CalibrationResidual> values) => Math.Sqrt(values.Average(r => r.ErrorPixels * r.ErrorPixels));
        return new(1, "affine-2d-with-held-out-validation", "FH6 official UDP Position + detected player marker",
            "X,Z (Y retained as elevation)", "metres", "origin: top-left; x: right; y: down; native pixels",
            transform, inverse, fit.Length, checks.Length, Rms(residuals.Where(r => !r.Validation)), Rms(residuals.Where(r => r.Validation)),
            residuals.Max(r => r.ErrorPixels), residuals.Max(r => r.ErrorMeters), coverage, residuals);
    }

    private sealed record Measurement(CalibrationPoint Point, double X, double Y);
    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
    private static double HullArea(IEnumerable<(double X, double Y)> values)
    {
        var points = values.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        var hull = new List<(double X, double Y)>();
        foreach (var p in points) { while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
        var lower = hull.Count;
        foreach (var p in points.Reverse().Skip(1)) { while (hull.Count > lower && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
        double area = 0; for (var i = 1; i < hull.Count; i++) area += hull[i - 1].X * hull[i].Y - hull[i].X * hull[i - 1].Y;
        return Math.Abs(area) / 2;
    }
}
