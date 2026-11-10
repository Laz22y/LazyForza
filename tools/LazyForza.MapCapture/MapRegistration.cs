using OpenCvSharp;

namespace LazyForza.MapCapture;

internal static class MapRegistration
{
    internal static Translation Measure(Mat reference, Mat image, double expectedX, double expectedY)
    {
        try { return Vision.Register(reference, image); }
        catch (InvalidDataException)
        {
            // A previously tracked overlap can be confirmed directly by its
            // native pixels even when the coarse feature vote is ambiguous.
            return Vision.RegisterNear(reference, image, expectedX, expectedY);
        }
    }

    internal static void Apply(CaptureManifest manifest, IEnumerable<RegistrationEdge> measured)
    {
        var old = manifest.Tiles.ToArray();
        var fitted = new CaptureManifest { Tiles = old.ToList(), Edges = measured.ToList() };
        Mosaic.Optimize(fitted);
        // The first capture remains the world-image origin. Every retained edge
        // must also fit at the integer coordinates used by the PNG compositor.
        foreach (var edge in fitted.Edges)
        {
            var a = fitted.Tiles[edge.From]; var b = fitted.Tiles[edge.To];
            if (Math.Abs(Math.Round(b.X) - Math.Round(a.X) - edge.Dx) > 1 ||
                Math.Abs(Math.Round(b.Y) - Math.Round(a.Y) - edge.Dy) > 1)
                throw new InvalidDataException("原图之间的像素对齐存在冲突，已保留采集数据。");
        }
        var playerReference = manifest.CurrentPlayerReferenceTileIndex ??
            (manifest.CurrentPlayerExclusion == manifest.InitialPlayerExclusion ? 0 : manifest.CalibrationPoints.LastOrDefault()?.TileIndex ?? 0);
        var correctedPlayer = manifest.CurrentPlayerExclusion;
        if (manifest.CurrentPlayerExclusion is { } player && playerReference >= 0 && playerReference < old.Length)
        {
            var before = old[playerReference]; var after = fitted.Tiles[playerReference];
            correctedPlayer = player.Offset((int)Math.Round(after.X) - (int)Math.Round(before.X),
                (int)Math.Round(after.Y) - (int)Math.Round(before.Y));
        }
        var targets = manifest.CalibrationTargets.Select(target => target with
        {
            X = target.X + fitted.Tiles[target.TileIndex].X - old[target.TileIndex].X,
            Y = target.Y + fitted.Tiles[target.TileIndex].Y - old[target.TileIndex].Y
        }).ToList();
        manifest.CurrentPlayerExclusion = correctedPlayer; manifest.CurrentPlayerReferenceTileIndex = playerReference;
        manifest.CalibrationTargets = targets;
        manifest.Tiles = fitted.Tiles; manifest.Edges = fitted.Edges;
    }

    internal static void CommitNativeConnections(CaptureSession session, IReadOnlyList<RegistrationEdge> measured)
    {
        var backup = Path.Combine(session.DirectoryPath, "session-before-native-registration.json");
        CaptureSession.RejectLinks(backup);
        if (!File.Exists(backup)) File.Copy(Path.Combine(session.DirectoryPath, "session.json"), backup);
        Apply(session.Manifest, measured);
        session.Manifest.NativeRegistrationVersion = 1;
        if (session.Manifest.SurveyPlan is { } plan) plan.ProgressArea = MapRegions.Area(plan.Missing(session, true));
        session.Save();
    }

    internal static void EnsureNativeConnections(CaptureSession session, Action<string> progress, CancellationToken token)
    {
        var manifest = session.Manifest;
        if (manifest.NativeRegistrationVersion >= 1 || manifest.Tiles.Count == 0) return;
        var measured = new List<RegistrationEdge>();
        var edges = manifest.Edges.DistinctBy(e => (e.From, e.To)).ToArray();
        for (var i = 0; i < edges.Length; i++)
        {
            token.ThrowIfCancellationRequested(); var edge = edges[i];
            using var reference = session.Load(manifest.Tiles[edge.From]); using var image = session.Load(manifest.Tiles[edge.To]);
            var delta = Measure(reference, image, edge.Dx, edge.Dy);
            measured.Add(new(edge.From, edge.To, delta.X, delta.Y, delta.Inliers));
            progress($"检查原图连接 {i + 1}/{edges.Length}");
        }
        // A previous stop may have happened before the newly saved image was
        // connected to an older view. Recover that loop from the actual images.
        foreach (var tile in manifest.Tiles.TakeLast(2))
        {
            using var image = session.Load(tile);
            foreach (var other in manifest.Tiles.Where(t => t.Index < tile.Index - 1 &&
                Math.Abs(t.X - tile.X) < manifest.Profile.Crop.Width * .72 && Math.Abs(t.Y - tile.Y) < manifest.Profile.Crop.Height * .72)
                .OrderBy(t => Math.Abs(t.X - tile.X) + Math.Abs(t.Y - tile.Y)).Take(4))
            {
                token.ThrowIfCancellationRequested();
                if (measured.Any(e => e.From == other.Index && e.To == tile.Index)) continue;
                using var reference = session.Load(other); Translation delta;
                try { delta = Vision.Register(reference, image); } catch (InvalidDataException) { continue; }
                measured.Add(new(other.Index, tile.Index, delta.X, delta.Y, delta.Inliers));
            }
        }
        token.ThrowIfCancellationRequested(); CommitNativeConnections(session, measured);
    }
}
