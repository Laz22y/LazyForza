using OpenCvSharp;

namespace LazyForza.MapCapture;

internal sealed record DrivingMapFrame(Mat Image, PositionSample? Position) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

internal static class DrivingMap
{
    internal static async Task<DrivingMapFrame> OpenAsync(IGameDesktop game, CaptureProfile profile, Mat guard,
        Mat travelButton, ICalibrationTelemetry? telemetry, Action<object> record, Action<string, Mat> diagnostic,
        CancellationToken token)
    {
        PositionSample? position = null;
        using var brakeCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task? brake = null;
        var maximumAttempts = telemetry is null ? 1 : 3;
        try
        {
            for (var attempt = 1; attempt <= maximumAttempts; attempt++)
            {
                using (var frame = game.Capture(token))
                {
                    if (IsMap(frame))
                    {
                        if (telemetry is not null && position is null) Fail("尚未返回驾驶画面，未采集坐标。", frame);
                        return new(frame.Clone(), position);
                    }
                    RequireNoConfirmation(frame);
                }
                if (telemetry is not null)
                {
                    brake ??= game.HoldAsync(profile.HandBrake, ((profile.TelemetryTimeoutSeconds + 6) * 3 + 5) * 1000,
                        brakeCancellation.Token);
                    Mat? openedWhileSampling = null;
                    try
                    {
                        var nextCheck = DateTimeOffset.MinValue;
                        position = await telemetry.SampleAsync(DateTimeOffset.UtcNow, () =>
                        {
                            game.Check(token);
                            if (brake.IsFaulted) brake.GetAwaiter().GetResult();
                            if (position is null) return;
                            if (DateTimeOffset.UtcNow < nextCheck) return;
                            nextCheck = DateTimeOffset.UtcNow.AddMilliseconds(250);
                            using var frame = game.Capture(token);
                            if (IsMap(frame))
                            {
                                openedWhileSampling = frame.Clone();
                                throw new MapOpenedWhileSamplingException();
                            }
                        }, token);
                    }
                    catch (MapOpenedWhileSamplingException) when (openedWhileSampling is not null)
                    {
                        var frame = openedWhileSampling; openedWhileSampling = null;
                        return new(frame, position);
                    }
                    finally { openedWhileSampling?.Dispose(); }
                    record(new { Kind = "coordinate-sample", Attempt = attempt, Position = position });
                }
                // Check again after sampling: a delayed first key may have opened
                // the map while the retry was waiting for fresh driving telemetry.
                using (var frame = game.Capture(token))
                {
                    if (IsMap(frame)) return new(frame.Clone(), position);
                    RequireNoConfirmation(frame);
                }
                record(new { Kind = "open-map", Attempt = attempt, Key = profile.OpenMap, HoldMilliseconds = 250 });
                await game.HoldAsync(profile.OpenMap, 250, token);
                var polls = telemetry is null ? 60 : 20;
                for (var poll = 0; poll < polls; poll++)
                {
                    await game.DelayAsync(250, token);
                    using var frame = game.Capture(token);
                    if (IsMap(frame)) return new(frame.Clone(), position);
                }
            }
            using var last = game.Capture(token);
            Fail("未能重新打开地图，已停止输入。", last);
            throw new InvalidOperationException();
        }
        finally
        {
            brakeCancellation.Cancel();
            if (brake is not null)
                try { await brake; } catch (OperationCanceledException) when (brakeCancellation.IsCancellationRequested) { }
        }

        bool IsMap(Mat frame) => Vision.MatchesAt(frame, profile.MapGuard, guard);
        void RequireNoConfirmation(Mat frame)
        {
            if (Vision.FindTemplate(frame, travelButton) is not null) Fail("快速移动确认仍未关闭，已停止。", frame);
        }
        void Fail(string message, Mat frame)
        {
            diagnostic(message, frame);
            throw new CaptureStoppedException(message);
        }
    }

    private sealed class MapOpenedWhileSamplingException : Exception { }
}
