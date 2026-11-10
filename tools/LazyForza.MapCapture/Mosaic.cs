using OpenCvSharp;

namespace LazyForza.MapCapture;

public static class Mosaic
{
    // Older interrupted saves can contain a complete image but no registration
    // edge. Recover only through measured image overlap at the recorded pose.
    internal static void ReconnectIsolatedFrames(CaptureSession session, CancellationToken token)
    {
        var m = session.Manifest;
        var linked = m.Edges.SelectMany(e => new[] { e.From, e.To }).Append(0).ToHashSet();
        foreach (var tile in m.Tiles.Where(t => !linked.Contains(t.Index)).ToArray())
        {
            token.ThrowIfCancellationRequested();
            using var image = session.Load(tile);
            foreach (var other in m.Tiles.Where(t => linked.Contains(t.Index) &&
                Math.Abs(t.X - tile.X) < m.Profile.Crop.Width * .72 && Math.Abs(t.Y - tile.Y) < m.Profile.Crop.Height * .72)
                .OrderBy(t => Math.Abs(t.X - tile.X) + Math.Abs(t.Y - tile.Y)).Take(4))
            {
                token.ThrowIfCancellationRequested(); using var reference = session.Load(other);
                Translation delta;
                try { delta = Vision.Register(reference, image); }
                catch (InvalidDataException) { continue; }
                if (Math.Abs(other.X + delta.X - tile.X) > 1 || Math.Abs(other.Y + delta.Y - tile.Y) > 1) continue;
                m.Edges.Add(new(other.Index, tile.Index, delta.X, delta.Y, delta.Inliers));
                linked.Add(tile.Index); session.Save(); break;
            }
        }
    }

    public static void Optimize(CaptureManifest manifest)
    {
        var n = manifest.Tiles.Count;
        if (n == 0) throw new InvalidDataException("没有截图。");
        var neighbors = Enumerable.Range(0, n).Select(_ => new List<(int Index, double X, double Y, double Weight)>()).ToArray();
        foreach (var edge in manifest.Edges)
        {
            if (edge.From < 0 || edge.To < 0 || edge.From >= n || edge.To >= n || edge.From == edge.To ||
                edge.Inliers <= 0 || !double.IsFinite(edge.Dx) || !double.IsFinite(edge.Dy))
                throw new InvalidDataException("无效的配准连接。");
            var weight = Math.Clamp(edge.Inliers, 1, 150);
            neighbors[edge.To].Add((edge.From, edge.Dx, edge.Dy, weight));
            neighbors[edge.From].Add((edge.To, -edge.Dx, -edge.Dy, weight));
        }
        var reached = new HashSet<int> { 0 }; var queue = new Queue<int>(); queue.Enqueue(0);
        while (queue.TryDequeue(out var index))
            foreach (var neighbor in neighbors[index]) if (reached.Add(neighbor.Index)) queue.Enqueue(neighbor.Index);
        if (reached.Count != n) throw new InvalidDataException("截图之间存在未连接的区域。");
        if (manifest.Tiles.Where((t, i) => t.Index != i || !double.IsFinite(t.X) || !double.IsFinite(t.Y)).Any())
            throw new InvalidDataException("无效的截图位置。");
        var x = SolvePositions(neighbors, manifest.Tiles.Select(t => t.X).ToArray(), horizontal: true);
        var y = SolvePositions(neighbors, manifest.Tiles.Select(t => t.Y).ToArray(), horizontal: false);
        foreach (var edge in manifest.Edges)
            if (Math.Abs(x[edge.To] - x[edge.From] - edge.Dx) > 3 || Math.Abs(y[edge.To] - y[edge.From] - edge.Dy) > 3)
                throw new InvalidDataException("整图配准存在冲突，不能交付或清理原始截图。");
        for (var i = 0; i < n; i++) manifest.Tiles[i] = manifest.Tiles[i] with { X = x[i], Y = y[i] };
    }

    private static double[] SolvePositions(List<(int Index, double X, double Y, double Weight)>[] neighbors, double[] initial, bool horizontal)
    {
        if (initial.Length == 1) return initial;
        var n = initial.Length - 1; var diagonal = new double[n]; var rhs = new double[n];
        for (var i = 0; i < n; i++)
        foreach (var link in neighbors[i + 1])
        {
            diagonal[i] += link.Weight;
            rhs[i] += ((horizontal ? link.X : link.Y) + (link.Index == 0 ? initial[0] : 0)) * link.Weight;
        }
        void Multiply(double[] vector, double[] result)
        {
            for (var i = 0; i < n; i++)
            {
                result[i] = diagonal[i] * vector[i];
                foreach (var link in neighbors[i + 1]) if (link.Index != 0) result[i] -= link.Weight * vector[link.Index - 1];
            }
        }
        // Solve the anchored graph, rather than terminating when one local
        // relaxation step becomes small before a loop correction has propagated.
        var solution = initial.Skip(1).ToArray(); var residual = new double[n];
        var direction = new double[n]; var product = new double[n];
        Multiply(solution, product); double energy = 0;
        for (var i = 0; i < n; i++)
        {
            residual[i] = rhs[i] - product[i]; direction[i] = residual[i] / diagonal[i];
            energy += residual[i] * direction[i];
        }
        for (var iteration = 0; energy > 1e-16 && iteration < Math.Max(64, n * 2); iteration++)
        {
            Multiply(direction, product);
            var denominator = direction.Zip(product, (a, b) => a * b).Sum();
            if (denominator <= 0 || !double.IsFinite(denominator)) throw new InvalidDataException("地图位置关系无法求解，已保留原图。");
            var alpha = energy / denominator; double nextEnergy = 0;
            for (var i = 0; i < n; i++)
            {
                solution[i] += alpha * direction[i]; residual[i] -= alpha * product[i];
                nextEnergy += residual[i] * residual[i] / diagonal[i];
            }
            var beta = nextEnergy / energy;
            for (var i = 0; i < n; i++) direction[i] = residual[i] / diagonal[i] + beta * direction[i];
            energy = nextEnergy;
        }
        Multiply(solution, product);
        if (product.Where((value, i) => Math.Abs(value - rhs[i]) / diagonal[i] > .00001).Any())
            throw new InvalidDataException("地图位置关系尚未收敛，已保留原图。");
        return new[] { initial[0] }.Concat(solution).ToArray();
    }

    public static void Build(CaptureSession session, Action<string> progress, CancellationToken token)
    {
        var m = session.Manifest;
        if (!m.SurveyComplete || !m.RepairComplete) throw new InvalidOperationException("扫描或车辆遮挡补拍尚未完成。");
        ReconnectIsolatedFrames(session, token);
        MapRegistration.EnsureNativeConnections(session, progress, token);
        Optimize(m);
        var crop = m.Profile.Crop;
        var layout = MapCoverage.Layout(m); var left = layout.Bounds.X; var top = layout.Bounds.Y;
        var width = layout.Bounds.Width; var height = layout.Bounds.Height;
        using var overview = m.Composite?.LoadOverview(session);
        if (m.FormatVersion >= 3) m.CoverageBands = layout.Bands;
        if (width <= 0 || height <= 0 || (long)width * height > m.Profile.MaximumPixels)
            throw new InvalidDataException("地图尺寸超过当前任务的像素上限。");
        if (m.CalibrationRequired)
        {
            m.CalibrationComplete = false; m.WorldCalibration = CoordinateCalibration.Fit(m, left, top);
            session.VerifyCalibrationEvidence();
        }
        foreach (var tile in m.Tiles) { token.ThrowIfCancellationRequested(); using var verified = session.Load(tile); }
        progress("检查整图接缝");
        foreach (var edge in m.Edges)
        {
            token.ThrowIfCancellationRequested();
            var from = m.Tiles[edge.From]; var to = m.Tiles[edge.To];
            using var a = session.Load(from, false); using var b = session.Load(to, false);
            Vision.VerifyPlacement(a, b, Math.Round(to.X) - Math.Round(from.X), Math.Round(to.Y) - Math.Round(from.Y));
        }
        var name = $"map-{Guid.NewGuid():N}.tmp.png"; var temporary = Path.Combine(session.DirectoryPath, name);
        m.WorkingFiles.Add(name); m.Status = "stitching"; session.Save();
        long missing = 0, overviewPixels = 0;
        using (var png = new StreamingPng(temporary, width, height))
        {
            // Bound the canvas working set, independently of the world/map dimensions.
            var bandHeight = m.Composite is null ? Math.Clamp(32_000_000 / width, 16, 256)
                : Math.Clamp(24_000_000 / width, 16, 1024);
            for (var y = 0; y < height; y += bandHeight)
            {
                token.ThrowIfCancellationRequested(); var rows = Math.Min(bandHeight, height - y);
                var pixels = new byte[checked(width * rows * 4)]; var weights = new ushort[checked(width * rows)];
                foreach (var tile in m.Tiles)
                {
                    var tx = (int)Math.Round(tile.X) - left; var ty = (int)Math.Round(tile.Y) - top;
                    if (ty >= y + rows || ty + crop.Height <= y) continue;
                    using var source = session.Load(tile, false);
                    CopyBand(source, pixels, weights, width, y, rows, tx, ty, token);
                }
                if (m.Composite is { } composite)
                    overviewPixels += composite.FillBand(overview!, m.SurveyPlan!.Location, pixels, weights, width, y, rows, token);
                for (var row = 0; row < rows; row++)
                {
                    var regions = layout.Bands.Where(b => b.Y <= y + row + top && b.Bottom > y + row + top).OrderBy(b => b.X).ToArray();
                    var span = 0;
                    for (var x = 0; x < width; x++)
                    {
                        while (span < regions.Length && x + left >= regions[span].Right) span++;
                        if (span < regions.Length && x + left >= regions[span].X)
                        { if (weights[row * width + x] == 0) missing++; }
                        else Array.Clear(pixels, (row * width + x) * 4, 4);
                    }
                    png.WriteRow(pixels.AsSpan(row * width * 4, width * 4));
                }
                progress($"拼接 {Math.Min(100, (y + rows) * 100 / height)}% · {width} × {height}");
            }
        }
        m.MissingPixels = missing; m.OutputWidth = width; m.OutputHeight = height; m.OriginX = left; m.OriginY = top;
        session.Save();
        if (missing != 0) throw new InvalidDataException($"地图仍有 {missing:N0} 个未覆盖像素；已保留原始截图。");
        progress("校验最终地图"); StreamingPng.Verify(temporary, width, height, token,
            m.FormatVersion >= 3 ? layout.Bands.Select(b => b.Offset(-left, -top)).ToList() : null);
        var hash = CaptureSession.Hash(temporary);
        var final = Path.Combine(session.DirectoryPath, "map.png");
        if (File.Exists(final))
        {
            CaptureSession.RejectLinks(final);
            if (!CaptureSession.Hash(final).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("已存在不同内容的 map.png，未覆盖文件。");
        }
        else File.Move(temporary, final);
        CaptureSession.WriteJson(Path.Combine(session.DirectoryPath, "map.json"), new
        {
            formatVersion = m.Composite is null ? m.FormatVersion : 5, mapId = m.Profile.MapId, name = m.Profile.MapName,
            source = $"Forza Horizon 6 游戏内地图 · {m.Profile.Season}", capturedAt = m.StartedAt,
            image = "map.png", width, height, sha256 = hash,
            originInFirstCapture = new { x = left, y = top },
            validRegions = MapCoverage.ImageBands(m),
            coordinates = "image-pixels", worldCalibration = m.WorldCalibration,
            calibrationPoints = m.CalibrationPoints,
            imageComposition = m.Composite is null ? null : new
            {
                method = "native-capture-with-selected-overview-background", overviewPixels,
                nativePixels = MapRegions.Area(layout.Bands) - overviewPixels,
                overviewSha256 = m.SurveyPlan!.OverviewSha256, overviewToCaptureScale = 1 / m.SurveyPlan.Location.Scale,
                backgroundRegions = m.Composite.BackgroundRegions.Select(r => r.Offset(-left, -top)).ToList(),
                detailRegions = m.Composite.DetailRegions.Select(r => r.Offset(-left, -top)).ToList(),
                transparentRegions = m.Composite.TransparentRegions.Select(r => r.Offset(-left, -top)).ToList()
            },
            copyright = "Forza Horizon 6 © Microsoft Corporation. 本地图源自游戏画面，非官方地图产品。",
            gameContentRules = "https://www.xbox.com/en-US/developers/rules"
        });
        m.MetadataSha256 = CaptureSession.Hash(Path.Combine(session.DirectoryPath, "map.json"));
        m.CalibrationComplete = m.CalibrationRequired && m.WorldCalibration is not null;
        m.MapSha256 = hash; m.Status = "complete"; m.Error = null; session.Save();
        if (m.Composite is null)
        { progress("地图已保存，正在清理本次原始截图"); session.CleanupRaw(token); }
        else progress("地图与坐标已保存，原始截图已保留");
        progress($"完成 · {width} × {height} · {session.DirectoryPath}");
    }

    private static unsafe void CopyBand(Mat source, byte[] target, ushort[] weights, int width, int bandY, int rows, int tx, int ty, CancellationToken token)
    {
        var startY = Math.Max(0, bandY - ty); var endY = Math.Min(source.Height, bandY + rows - ty);
        for (var sy = startY; sy < endY; sy++)
        {
            token.ThrowIfCancellationRequested(); var input = (byte*)source.Ptr(sy); var output = (sy + ty - bandY) * width + tx;
            for (var sx = Math.Max(0, -tx); sx < Math.Min(source.Width, width - tx); sx++)
            {
                if (input[sx * 4 + 3] == 0) continue;
                var weight = (ushort)Math.Min(ushort.MaxValue, 1 + Math.Min(Math.Min(sx, source.Width - 1 - sx), Math.Min(sy, source.Height - 1 - sy)));
                var index = output + sx;
                if (weight <= weights[index]) continue;
                weights[index] = weight;
                target[index * 4] = input[sx * 4 + 2]; target[index * 4 + 1] = input[sx * 4 + 1];
                target[index * 4 + 2] = input[sx * 4]; target[index * 4 + 3] = 255;
            }
        }
    }
}
