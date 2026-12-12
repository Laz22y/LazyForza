using LazyForza.Domain;

namespace LazyForza.Analysis.Tests;

[TestClass]
public sealed class FootprintReportTests
{
    [TestMethod]
    public void OverlappingWorldsHaveIndependentReportsAndCalendars()
    {
        var date = new DateOnly(2026, 12, 10);
        var period = FootprintRange.Create(FootprintPeriod.Day, date);
        var start = new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);
        FootprintSummary[] recordings = [Sample(start, 50), Sample(start, 200) with { MapId = TrackWorld.Dlc1 },
            Sample(start.AddDays(1), 400) with { MapId = TrackWorld.Dlc2 }];
        Assert.AreEqual(50d, FootprintReport.Create(recordings, period, date).DistanceMeters);
        Assert.AreEqual(200d, FootprintReport.Create(recordings, period, date, TrackWorld.Dlc1).DistanceMeters);
        var index = new FootprintDateIndex(recordings, date.AddDays(1), TrackWorld.Dlc2);
        Assert.IsFalse(index.HasRecords(date, 0));
        Assert.IsTrue(index.HasRecords(date.AddDays(1), 0));
    }

    private static FootprintSummary Sample(DateTimeOffset start, double distance = 1234.567, int car = 123, double seconds = 240)
    {
        var id = Guid.NewGuid();
        return new(id, "fh6-japan", start, start.AddMinutes(5), (int)start.Offset.TotalMinutes, car, 4, 800, 2,
            2, distance, 300, seconds, 50, $"{start:yyyy-MM-dd}/{id:N}.lfzfoot");
    }

    [TestMethod]
    public void TotalsUseRecordedPrecisionAndLocalCalendarEvenAfterTimezoneChanges()
    {
        var east = Sample(new(2026, 11, 1, 0, 10, 0, TimeSpan.FromHours(14)));
        var west = Sample(new(2026, 11, 30, 23, 50, 0, TimeSpan.FromHours(-12)), 7654.321, 456);
        var outside = Sample(new(2026, 10, 31, 23, 59, 0, TimeSpan.FromHours(-12)));
        var range = FootprintRange.Create(FootprintPeriod.Month, new(2026, 11, 10));
        var report = FootprintReport.Create([east, west, outside], range, new(2026, 12, 1));
        Assert.AreEqual(8888.888, report.DistanceMeters, 1e-9);
        Assert.AreEqual(480, report.MovingSeconds);
        Assert.AreEqual(2, report.ActiveDays);
        Assert.AreEqual(30, report.Buckets.Count);
        Assert.IsTrue(east.StartedAt >= range.QueryFrom && west.EndedAt < range.QueryTo);
        Assert.AreEqual(456, report.Vehicles[0].Ordinal);
    }

    [TestMethod]
    public void CalendarRangesHandleMondayLeapDayAndYearBoundary()
    {
        var week = FootprintRange.Create(FootprintPeriod.Week, new(2027, 1, 3));
        Assert.AreEqual(new DateOnly(2026, 12, 28), week.Start);
        Assert.AreEqual(new DateOnly(2027, 1, 4), week.End);
        var leap = FootprintRange.Create(FootprintPeriod.Month, new(2028, 2, 29));
        Assert.AreEqual(29, leap.End.DayNumber - leap.Start.DayNumber);
        var year = FootprintRange.Create(FootprintPeriod.Year, new(2026, 8, 1));
        var report = FootprintReport.Create([], year, new(2026, 11, 10));
        Assert.AreEqual(12, report.Buckets.Count);
        Assert.IsTrue(report.Buckets[^1].IsFuture);
        Assert.IsFalse(report.Buckets[10].IsFuture);
        Assert.IsFalse(report.Buckets.Any(b => b.HasRecords));
        Assert.AreEqual(new DateOnly(2026, 11, 10), report.Through);
    }

    [TestMethod]
    public void ReplayFutureStationaryAndCheckpointDuplicatesDoNotInflateResults()
    {
        var original = Sample(new(2026, 11, 9, 10, 0, 0, TimeSpan.Zero));
        var checkpoint = original with { EndedAt = original.StartedAt.AddMinutes(1), DistanceMeters = 100 };
        var replay = original with { Id = Guid.NewGuid(), Source = TelemetrySourceKind.Replay };
        var future = original with { Id = Guid.NewGuid(), StartedAt = original.StartedAt.AddDays(10), EndedAt = original.EndedAt.AddDays(10) };
        var stationary = original with { Id = Guid.NewGuid(), DistanceMeters = 0, MovingSeconds = 0 };
        var report = FootprintReport.Create([checkpoint, original, replay, future, stationary],
            FootprintRange.Create(FootprintPeriod.Year, new(2026, 1, 1)), new(2026, 11, 10));
        Assert.HasCount(1, report.Records);
        Assert.AreEqual(original.DistanceMeters, report.DistanceMeters);
        Assert.AreEqual(1, report.ActiveDays);
        Assert.AreEqual(1, report.Vehicles.Count);
    }

    [TestMethod]
    public void FiveMinuteFilesMergeIntoSessionsButPausesRemainVisible()
    {
        var first = Sample(new(2026, 11, 9, 9, 20, 0, TimeSpan.FromHours(8)));
        var second = Sample(first.EndedAt);
        var afternoon = Sample(new(2026, 11, 9, 13, 8, 0, TimeSpan.FromHours(8)));
        var report = FootprintReport.Create([afternoon, second, first],
            FootprintRange.Create(FootprintPeriod.Day, new(2026, 11, 9)), new(2026, 11, 10));
        Assert.HasCount(2, report.Intervals);
        Assert.AreEqual(new DateTime(2026, 11, 9, 9, 20, 0), report.Intervals[0].Start);
        Assert.AreEqual(new DateTime(2026, 11, 9, 9, 30, 0), report.Intervals[0].End);
        Assert.AreEqual(720, report.MovingSeconds);
    }

    [TestMethod]
    public void CustomRangeIsInclusiveToUserAndBucketsStayInsideIt()
    {
        var range = FootprintRange.Create(FootprintPeriod.Custom, new(2026, 6, 18), new(2026, 11, 9));
        var first = Sample(new(2026, 6, 18, 12, 0, 0, TimeSpan.Zero));
        var last = Sample(new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero));
        var excluded = Sample(new(2026, 11, 10, 0, 0, 0, TimeSpan.Zero));
        var report = FootprintReport.Create([first, last, excluded], range, new(2026, 11, 10));
        Assert.AreEqual(2, report.ActiveDays);
        Assert.AreEqual(range.Start, report.Buckets[0].Start);
        Assert.AreEqual(range.End, report.Buckets[^1].End);
        Assert.AreEqual(report.DistanceMeters, report.Buckets.Sum(b => b.DistanceMeters));
    }
}
