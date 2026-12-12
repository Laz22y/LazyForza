using LazyForza.Domain;

namespace LazyForza.Analysis.Tests;

[TestClass]
public sealed class RaceSummaryAnalyzerTests
{
    private readonly Guid session = Guid.NewGuid();
    private readonly TrackTemplate track = TrackAlgorithms.BuildTemplate("Circuit",
        [new(0, 0, 0, 0, 1, 0), new(100, 0, 0, 100, 1, 0)]);

    [TestMethod]
    public void FastestLapIsComparedWithThePreRaceRecordAndRealSessionSplits()
    {
        var previous = Lap(-1, [31, 34, 35]) with { SessionId = Guid.NewGuid() };
        var first = Lap(0, [32, 34, 35]);
        var fastest = Lap(1, [30.4, 33.4, 34.9]);
        var last = Lap(2, [30.7, 33.1, 35.3]);
        var invalid = Lap(3, [20, 20, 20]) with { IsValid = false };
        var other = invalid with { SessionId = Guid.NewGuid(), IsValid = true };
        var result = RaceSummaryAnalyzer.Create(track, 3, session, [last, first, invalid, fastest, other],
            [fastest, previous, invalid], LapDeltaComparison.ClassBest);
        Assert.IsNotNull(result);
        Assert.AreEqual(3, result.ValidLaps);
        Assert.AreEqual(98.7, result.TimeSeconds, .0001);
        Assert.AreEqual(99.1, result.LastSeconds, .0001);
        Assert.AreEqual(100, result.ReferenceSeconds);
        Assert.AreEqual(-1.3, result.DeltaSeconds);
        Assert.IsTrue(result.NewRecord);
        Assert.AreEqual(98.4, result.TheoreticalSeconds!.Value, .0001);
        Assert.IsNotNull(result.LargestLoss);
        Assert.AreEqual(1, result.LargestLoss.Index);
        Assert.AreEqual(3, result.LargestLoss.Count);
        Assert.AreEqual(.3, result.LargestLoss.Seconds, .0001);
        Assert.IsFalse(result.LargestLoss.AgainstHistory);
        CollectionAssert.AreEqual(new[] { first.TotalSeconds, fastest.TotalSeconds, last.TotalSeconds }, result.RecentSeconds.ToArray());
    }

    [TestMethod]
    public void SprintUsesItsRealReferenceAndNeverCombinesTwoRuns()
    {
        var sprint = track with { LayoutKind = TrackLayoutKind.PointToPoint };
        var lap = Lap(0, [30, 30, 31]) with { TrackRevision = LapTrackRevision.Create(sprint) };
        var previous = Lap(-1, [29.5, 31, 30]) with { TrackRevision = lap.TrackRevision, SessionId = Guid.NewGuid() };
        var otherCar = previous with { Vehicle = previous.Vehicle with { CarOrdinal = 7 }, TotalSeconds = 85 };
        var result = RaceSummaryAnalyzer.Create(sprint, 3, session, [lap], [previous, otherCar], LapDeltaComparison.CarBest);
        Assert.IsNotNull(result);
        Assert.IsTrue(result.PointToPoint);
        Assert.AreEqual(.5, result.DeltaSeconds);
        Assert.IsFalse(result.NewRecord);
        Assert.IsNull(result.TheoreticalSeconds);
        Assert.AreEqual(new RaceSectorLoss(2, 3, 1, true), result.LargestLoss);
        var noMatch = RaceSummaryAnalyzer.Create(sprint, 3, session, [lap], [otherCar], LapDeltaComparison.CarBest);
        Assert.IsNotNull(noMatch);
        Assert.IsNull(noMatch.DeltaSeconds);
        Assert.IsNull(noMatch.LargestLoss);
        Assert.IsFalse(noMatch.NewRecord);
    }

    [TestMethod]
    public void MissingSplitsAndMillisecondTiesDoNotInventLossesOrRecords()
    {
        var lap = Lap(0, [25, 25, 25]);
        var old = Lap(-1, [24, 25, 26.0004]) with { SessionId = Guid.NewGuid() };
        var broken = lap with { Segments = [new(1, 25, true), new(1, 25, true), new(2, 25, true)] };
        var result = RaceSummaryAnalyzer.Create(track, 3, session, [broken], [old], LapDeltaComparison.TrackBest);
        Assert.IsNotNull(result);
        Assert.AreEqual(0, result.DeltaSeconds);
        Assert.IsFalse(result.NewRecord);
        Assert.IsNull(result.LargestLoss);
        Assert.IsNull(result.TheoreticalSeconds);
        Assert.IsNull(RaceSummaryAnalyzer.Create(track, 3, session,
            [lap with { IsValid = false }, lap with { TotalSeconds = double.NaN }], [old], LapDeltaComparison.TrackBest));
    }

    [TestMethod]
    public void RecentTimesAreBoundedButAnEarlierBestIsKept()
    {
        var laps = Enumerable.Range(0, 6).Select(i => Lap(i, [25 + i, 25, 25])).ToArray();
        var result = RaceSummaryAnalyzer.Create(track, 3, session, laps, laps, LapDeltaComparison.PerformanceIndexBest);
        Assert.IsNotNull(result);
        Assert.AreEqual(6, result.ValidLaps);
        Assert.AreEqual(75, result.TimeSeconds);
        Assert.IsNull(result.ReferenceSeconds);
        Assert.IsNull(result.LargestLoss);
        CollectionAssert.AreEqual(new double[] { 78, 79, 80 }, result.RecentSeconds.ToArray());
    }

    private LapSummary Lap(int minute, double[] sectors) => new(Guid.NewGuid(), track.Id, track.Direction,
        TrackAlgorithms.SectorSchemaVersion, session, new(1, 4, 800, 1, 6, 8000, "g", "c"),
        DateTimeOffset.UnixEpoch.AddMinutes(minute), sectors.Sum(), true, null,
        sectors.Select((time, i) => new LapSegment(i, time, true)).ToArray())
        { TrackRevision = LapTrackRevision.Create(track) };
}
