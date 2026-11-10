using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed partial class CaptureEngine
{
    private long CaptureArea => (long)profile.Crop.Width * profile.Crop.Height;

    // Navigation observations stay in memory. Retained images must add coverage,
    // or be a necessary overlapping link between two distant retained views.
    private bool RetainCurrent(bool finish = false, bool forceReference = false)
    {
        using var image = CleanCurrent();
        var valid = MapRegions.ValidPixels(image).Select(r => r.Offset((int)Math.Round(x), (int)Math.Round(y))).ToArray();
        var missing = session.Manifest.SurveyPlan?.Missing(session, false);
        long added;
        if (missing is not null)
            added = valid.Sum(r => missing.Sum(g => MapCoverage.Intersection(r, g, out var part) ? (long)part.Width * part.Height : 0));
        else
        {
            var covered = session.Manifest.Tiles.ToArray().SelectMany(t => session.ValidRegions(t)
                .Select(r => r.Offset((int)Math.Round(t.X), (int)Math.Round(t.Y))));
            added = MapRegions.Area(MapRegions.Subtract(valid, covered));
        }
        if (!forceReference && (added == 0 || (!finish && added < CaptureArea * .08))) return false;
        var previous = session.Manifest.Tiles[referenceIndex];
        var spacing = surveying ? SurveySweep.Stride * .95 : (1 - profile.Overlap) * .65;
        if (!finish && !forceReference && Math.Abs(x - previous.X) < profile.Crop.Width * spacing &&
            Math.Abs(y - previous.Y) < profile.Crop.Height * spacing) return false;
        if (added == 0 && Math.Abs(x - previous.X) < .5 && Math.Abs(y - previous.Y) < .5) return false;
        if (added == 0 && forceReference)
        {
            foreach (var known in session.Manifest.Tiles.Where(t => t.Index != referenceIndex &&
                Math.Abs(t.X - x) < profile.Crop.Width * .4 && Math.Abs(t.Y - y) < profile.Crop.Height * .4)
                .OrderBy(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y)).Take(2))
            {
                using var reference = session.Load(known, false);
                Translation delta;
                try { delta = Vision.Register(reference, image); }
                catch (InvalidDataException) { continue; }
                if (Math.Abs(known.X + delta.X - x) > 1 || Math.Abs(known.Y + delta.Y - y) > 1) continue;
                x = known.X + delta.X; y = known.Y + delta.Y; referenceIndex = known.Index;
                session.RecordMovement(new { Kind = "reference-reuse", Tile = known.Index, OriginX = x, OriginY = y });
                return false;
            }
        }
        using var anchor = session.Load(previous, false);
        Translation measured;
        try { measured = MapRegistration.Measure(anchor, image, x - previous.X, y - previous.Y); }
        catch (InvalidDataException error)
        {
            session.RecordDiagnostic("map-anchor", new { Reference = previous.Index, OriginX = x, OriginY = y, error.Message }, current);
            throw;
        }
        // Navigation can integrate many transient frames. A retained PNG gets
        // its own native measurement against a retained PNG, never that sum.
        var predictedX = x; var predictedY = y;
        x = previous.X + measured.X; y = previous.Y + measured.Y;
        var record = session.Add(image, x, y, repair,
            new(previous.Index, session.Manifest.Tiles.Count, measured.X, measured.Y, measured.Inliers));
        session.RecordMovement(new { Kind = "native-anchor", Reference = previous.Index, Tile = record.Index,
            PredictedX = predictedX, PredictedY = predictedY, OriginX = x, OriginY = y, measured.Error });
        referenceIndex = record.Index;
        ConnectNeighbors(image, record); session.Save();
        progress($"已采集 {session.Manifest.Tiles.Count} 张 · 新增 {added:N0} 像素");
        return true;
    }

}
