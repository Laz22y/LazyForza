using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed partial class CaptureEngine
{
    private Mat PrepareZoomView(Mat frame, CancellationToken token)
    {
        RequireMap(frame);
        var masks = new List<PixelRect>();
        try { masks.Add(cursor.Locate(frame).Exclusion(profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y)); }
        catch (InvalidDataException) { }
        // The player template belongs to the target scale. It can become usable
        // only after zoom recovery; it must not gate the scale measurement itself.
        try { masks.Add(Vision.PlayerExclusion(playerMarker.Locate(frame, profile.Crop, token).Bounds, profile.Width).Offset(-profile.Crop.X, -profile.Crop.Y)); }
        catch (InvalidDataException) { }
        return Vision.CropAndMask(frame, profile.Crop, masks, 0, 0);
    }

    private async Task<Mat> RestoreCaptureZoomAsync(Mat initial, int preferredTile, Point2d? worldFocus, CancellationToken token)
    {
        var candidates = ResumeReferences(preferredTile);
        if (worldFocus is null && session.Manifest is { SurveyComplete: true, RepairComplete: true, CalibrationComplete: false } m)
        {
            // A stopped calibration may already be at its next destination.
            // These are search hints only: image matching still decides the pose.
            var pending = m.CalibrationTargets.Where(t => m.CalibrationPoints.All(p => p.TargetId != t.Id));
            candidates = candidates.Take(1).Concat(pending.SelectMany(target => m.Tiles.OrderBy(t =>
                    Math.Abs(t.X + profile.Crop.Width / 2d - target.X) + Math.Abs(t.Y + profile.Crop.Height / 2d - target.Y)).Take(3)))
                .Concat(candidates).DistinctBy(t => t.Index).ToArray();
        }
        using var references = new MapZoomReferences(candidates, tile => session.Load(tile, false), worldFocus);
        return await MapZoom.RestoreAsync(game, profile, initial, references, t => StableAsync(t),
            PrepareZoomView, progress, session.RecordMovement,
            (message, frame) => session.RecordDiagnostic("map-zoom", new { Index = references.TileIndex, Message = message }, frame, references.Image), token);
    }

    private TileRecord[] ResumeReferences(int preferredTile)
    {
        var target = session.Manifest.Composite is null ? null : session.Manifest.PendingViewTarget;
        return session.Manifest.Tiles.OrderBy(t => target is null ? 0 :
                Math.Abs(t.X + profile.Crop.Width / 2d - target.X - target.Width / 2d) +
                Math.Abs(t.Y + profile.Crop.Height / 2d - target.Y - target.Height / 2d))
            .ThenBy(t => t.Index == preferredTile ? 0 : 1).ThenByDescending(t => t.Index).ToArray();
    }
}
