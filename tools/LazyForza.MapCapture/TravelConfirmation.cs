using OpenCvSharp;

namespace LazyForza.MapCapture;

internal static class TravelConfirmation
{
    internal static async Task ConfirmAsync(IGameDesktop game, CaptureProfile profile, Mat guard, Mat buttonTemplate,
        Action<string, Mat> diagnostic, CancellationToken token)
    {
        PixelRect? previous = null;
        var stable = 0; var attempts = 0; var lastInput = -1000; var departed = 0; var mapFrames = 0;
        for (var elapsed = 0; elapsed < 10000; elapsed += 250)
        {
            await game.DelayAsync(250, token);
            using var frame = game.Capture(token);
            var map = Vision.MatchesAt(frame, profile.MapGuard, guard);
            var button = map ? null : Vision.FindTemplate(frame, buttonTemplate);
            if (button is not null)
            {
                departed = 0; mapFrames = 0;
                stable = button == previous ? stable + 1 : 1; previous = button;
                if (stable < 3 || elapsed - lastInput < 1000) continue;
                if (attempts == 3) Fail("快速移动确认未生效，已保留任务。", frame);
                // The calibrated template includes the selected confirmation
                // button. Submit only while that same button remains visible.
                await game.HoldAsync("Enter", 120, token);
                attempts++; lastInput = elapsed;
            }
            else
            {
                previous = null; stable = 0;
                if (attempts == 0) continue;
                if (map)
                {
                    departed = 0;
                    if (++mapFrames >= 8) Fail("快速移动后仍停在地图上，已保留任务。", frame);
                }
                else
                {
                    mapFrames = 0;
                    if (++departed >= 3) return;
                }
            }
        }
        using var last = game.Capture(token);
        Fail("未能确认快速移动状态，已保留任务。", last);

        void Fail(string message, Mat frame)
        {
            diagnostic(message, frame);
            throw new CaptureStoppedException(message);
        }
    }
}
