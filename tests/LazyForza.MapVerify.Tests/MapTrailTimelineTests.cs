using LazyForza.Maps;

namespace LazyForza.MapVerify.Tests;

[TestClass]
public sealed class MapTrailTimelineTests
{
    [TestMethod]
    public void PlaybackTimingAdaptsToVisibleDensityAndRecordedPeriodsWithinABriefBudget()
    {
        var line = new[] { new MapPoint(0, 0), new MapPoint(1000, 0) };
        var simple = new MapTrailTimeline([new(0, line)]);
        var densePoints = Enumerable.Range(0, 200).Select(i => new MapPoint(i % 2 * 1000, i * 5)).ToArray();
        var dense = new MapTrailTimeline([new(0, densePoints)]);
        var year = new MapTrailTimeline(Enumerable.Range(0, 12).Select(i => new MapTimedTrail(i, line)));
        Assert.IsTrue(simple.PlaybackDuration().TotalSeconds is >= 2.2 and < 3);
        Assert.IsTrue(dense.PlaybackDuration() > simple.PlaybackDuration());
        Assert.IsTrue(year.PlaybackDuration() > year.PlaybackDuration(5));
        Assert.AreEqual(simple.PlaybackDuration(), year.PlaybackDuration(5));
        var scaled = new MapTrailTimeline([new(0, line.Select(p => new MapPoint(p.X * 4, p.Y * 4)).ToArray())]);
        Assert.AreEqual(simple.PlaybackDuration(), scaled.PlaybackDuration());
        var sparse = new MapTrailTimeline([new(50, line)]);
        Assert.AreEqual(simple.PlaybackDuration(), sparse.PlaybackDuration());
        var busy = new MapTrailTimeline(Enumerable.Range(0, 366).Select(i => new MapTimedTrail(i, densePoints)));
        Assert.IsTrue(busy.PlaybackDuration().TotalSeconds <= 4.8);
    }
    [TestMethod]
    public void SparseAdjacentMonthsOverlapAndAllStrokesAdvanceMonotonically()
    {
        var timeline = new MapTrailTimeline([new(5, [new(0, 0), new(100, 100)]), new(6, [new(800, 500), new(1200, 700)]), new(7, [new(0, 200), new(80, 250)])]);
        var crossing = 1.05 / timeline.End;
        Assert.IsTrue(timeline.Frame(timeline.Strokes[0], crossing).Fraction is > 0 and < 1);
        Assert.IsTrue(timeline.Frame(timeline.Strokes[1], crossing).Fraction is > 0 and < 1);
        for (var step = 1; step < 1000; step++)
        {
            var at = step / 1000d;
            Assert.IsTrue(timeline.Strokes.Any(s => timeline.Frame(s, at).Fraction is > 0 and < 1), $"Playback gap at {at}");
            foreach (var stroke in timeline.Strokes)
                Assert.IsTrue(timeline.Frame(stroke, at).Fraction >= timeline.Frame(stroke, at - .001).Fraction);
        }
        foreach (var stroke in timeline.Strokes)
        { Assert.AreEqual(1, timeline.Frame(stroke, 1).Fraction); Assert.AreEqual(0, timeline.Frame(stroke, 1).Highlight); }
    }
    [TestMethod]
    public void LanesAreBoundedAndDisconnectedOffroadSegmentsNeverAcquireConnectingDistance()
    {
        var trails = Enumerable.Range(0, 64).Select(i => new MapTimedTrail(0, new[] { new MapPoint(i * 10000, 77), new MapPoint(i * 10000 + 50, 77) })).ToArray();
        var timeline = new MapTrailTimeline(trails.Concat(trails));
        Assert.AreEqual(16, timeline.Strokes.Count);
        Assert.AreEqual(64 * 50d, timeline.Strokes.Sum(s => s.Length), 1e-8);
        Assert.AreEqual(64, timeline.Strokes.Sum(s => s.Vertices.Count(v => v.StartsFigure)));
        Assert.AreEqual(128, timeline.Strokes.Sum(s => s.Vertices.Count));
    }
    [TestMethod]
    public void DisplayReductionRetainsOffroadBendsBreaksAndOriginalDistances()
    {
        var vertices = Enumerable.Range(0, 10000).Select(i => new MapTrailVertex(new(i, i % 2 * .04), i == 0, i * 1.001)).ToList();
        vertices.Add(new(new(30000, 5000), true, vertices[^1].Distance));
        vertices.Add(new(new(30050, 5050), false, vertices[^1].Distance + 70));
        vertices.Add(new(new(30100, 5000), false, vertices[^1].Distance + 70));
        var reduced = MapTrailSimplifier.Reduce(vertices, .1);
        Assert.HasCount(5, reduced); Assert.AreEqual(vertices[0], reduced[0]); Assert.AreEqual(vertices[9999], reduced[1]);
        Assert.AreEqual(vertices[10000], reduced[2]); Assert.AreEqual(vertices[10001], reduced[3]); Assert.AreEqual(vertices[^1], reduced[^1]);
        Assert.HasCount(10003, vertices);
    }
    [TestMethod]
    public void PauseResumeAndCompletionUseTheSameMonotonicClock()
    {
        var clock = new MapPlaybackClock(TimeSpan.FromSeconds(9)); clock.Play(); clock.Advance(TimeSpan.FromSeconds(3));
        var progress = clock.Progress; clock.Pause(); clock.Advance(TimeSpan.FromHours(1)); Assert.AreEqual(progress, clock.Progress);
        clock.Play(); clock.Advance(TimeSpan.FromSeconds(2)); Assert.AreEqual(5d / 9, clock.Progress, 1e-9);
        clock.Advance(TimeSpan.FromSeconds(-1)); Assert.AreEqual(5d / 9, clock.Progress, 1e-9);
        clock.Advance(TimeSpan.FromDays(1)); Assert.AreEqual(1d, clock.Progress); Assert.IsFalse(clock.IsPlaying);
        clock.Play(); Assert.AreEqual(0d, clock.Progress); Assert.IsTrue(clock.IsPlaying);
        clock.Seek(.6); Assert.AreEqual(.6, clock.Progress, 1e-9); Assert.IsFalse(clock.IsPlaying);
    }
}
