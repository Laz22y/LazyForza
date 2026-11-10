using OpenCvSharp;

namespace LazyForza.MapCapture;

public sealed record OverviewProgress(int Received, int Tracked, int Saved, int Width, int Height,
    string State, string? Detail, bool Expanded);

// Every usable frame participates in motion tracking. Keyframes alone enlarge
// the atlas; neither step requires the player to stop moving the map.
public sealed class OverviewRecorder : IDisposable
{
    private readonly OverviewAtlas atlas;
    private Mat? previous, keyframe;
    private double x, y, keyX, keyY;
    private TimeSpan? lostSince;
    private bool lastCanSave;
    private int received, tracked, saved;
    public OverviewProgress Progress { get; private set; }
    public OverviewRecorder(OverviewAtlas atlas)
    {
        this.atlas = atlas;
        Progress = Snapshot("starting", null);
    }

    public OverviewProgress Push(Mat frame, TimeSpan timestamp, bool canSave = true, string? issue = null)
    {
        received++;
        if (previous is null)
        {
            if (!canSave) return Lost(timestamp, issue ?? "尚未识别到完整地图画面。");
            if (atlas.Image.Empty()) { x = y = 0; }
            else
            {
                try { (x, y) = Locate(frame); }
                catch (InvalidDataException error) { return Lost(timestamp, error.Message); }
            }
            Save(frame); Remember(frame); tracked++; lastCanSave = true; lostSince = null;
            return Progress = Snapshot("recording", null);
        }

        try
        {
            var delta = Vision.Register(previous, frame);
            x += delta.X; y += delta.Y;
        }
        catch (InvalidDataException error)
        {
            // A transient bad frame or a dropped interval can be recovered from
            // the already registered map, without restarting its origin.
            try { (x, y) = Locate(frame); }
            catch (InvalidDataException) { return Lost(timestamp, error.Message); }
        }

        tracked++;
        lastCanSave = canSave;
        if (canSave && (Math.Abs(x - keyX) >= frame.Width * .18 || Math.Abs(y - keyY) >= frame.Height * .18))
        {
            try { AnchorAndSave(frame); }
            catch (InvalidDataException error)
            {
                // Do not advance the tracking reference after an inconsistent
                // keyframe; restore the coordinates belonging to that reference.
                x = previousX; y = previousY;
                return Lost(timestamp, error.Message);
            }
        }
        Remember(frame);
        if (!canSave) return Lost(timestamp, issue ?? "正在重新识别地图光圈。");
        lostSince = null;
        return Progress = Snapshot("recording", null);
    }

    public OverviewProgress Reject(TimeSpan timestamp, string reason)
    { received++; return Lost(timestamp, reason); }

    public void Finish()
    {
        if (previous is not null && lastCanSave && lostSince is null &&
            (Math.Abs(x - keyX) >= .5 || Math.Abs(y - keyY) >= .5)) AnchorAndSave(previous);
        Progress = Snapshot("stopped", Progress.Detail);
    }

    private double previousX, previousY;
    private void Remember(Mat frame)
    { previous?.Dispose(); previous = frame.Clone(); previousX = x; previousY = y; }

    private (double X, double Y) Locate(Mat frame)
    {
        if (atlas.Image.Empty()) throw new InvalidDataException("尚无可定位的登记区域。");
        var location = OverviewMatcher.Match(atlas.Image, frame);
        if (Math.Abs(location.Scale - 1) > .01) throw new InvalidDataException("地图倍率已变化，请调回登记时的倍率。");
        return (location.X, location.Y);
    }

    private void AnchorAndSave(Mat frame)
    {
        if (keyframe is not null)
        {
            try
            {
                var measured = Vision.Register(keyframe, frame);
                var anchoredX = keyX + measured.X; var anchoredY = keyY + measured.Y;
                if (Math.Abs(anchoredX - x) > 6 || Math.Abs(anchoredY - y) > 6)
                    throw new InvalidDataException("连续移动的位置与重叠区域不一致。");
                x = anchoredX; y = anchoredY;
            }
            catch (InvalidDataException)
            {
                // Revisiting an earlier part of the atlas may no longer overlap
                // its latest keyframe. Require an independent atlas location.
                (x, y) = Locate(frame);
            }
        }
        Save(frame);
    }

    private void Save(Mat frame)
    {
        var shift = atlas.Place(frame, (int)Math.Round(x), (int)Math.Round(y));
        x += shift.X; y += shift.Y; previousX += shift.X; previousY += shift.Y;
        keyX = x; keyY = y;
        keyframe?.Dispose(); keyframe = frame.Clone(); saved++;
    }

    private OverviewProgress Lost(TimeSpan timestamp, string reason)
    {
        lostSince ??= timestamp;
        Progress = Snapshot("reconnecting", reason);
        if (timestamp - lostSince.Value >= TimeSpan.FromSeconds(2))
            throw new CaptureStoppedException("登记已暂停：" + reason + "\n已保留总览。回到青色框附近后可继续登记。");
        return Progress;
    }

    private OverviewProgress Snapshot(string state, string? detail) =>
        new(received, tracked, saved, atlas.Record.Width, atlas.Record.Height, state, detail, atlas.HasExpandedCoverage);

    public void Dispose() { previous?.Dispose(); keyframe?.Dispose(); }
}
