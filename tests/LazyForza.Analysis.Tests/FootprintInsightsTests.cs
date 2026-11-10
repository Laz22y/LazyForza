using LazyForza.Domain;

namespace LazyForza.Analysis.Tests;

[TestClass]
public sealed class FootprintInsightsTests
{
    private static FootprintSummary Sample(DateTimeOffset start, int car = 1) => new(Guid.NewGuid(), "fh6-japan", start, start.AddMinutes(5),
        (int)start.Offset.TotalMinutes, car, 7, 999, 2, 2, 1000, 300, 240, 50, "fixture.lfzfoot");
    private static FootprintReport Report(params FootprintSummary[] records) => FootprintReport.Create(records,
        FootprintRange.Create(FootprintPeriod.Year, new(2026, 1, 1)), new(2026, 12, 31));

    [TestMethod]
    public void SessionsMergeStorageChunksButKeepPausesAndVehicleChangesSeparate()
    {
        var first = Sample(new(2026, 11, 1, 9, 0, 0, TimeSpan.FromHours(8)));
        var next = Sample(first.EndedAt); var change = Sample(next.EndedAt, 2); var later = Sample(change.EndedAt.AddSeconds(3), 2);
        var insight = FootprintInsights.Create(Report(first, next, change, later));
        Assert.HasCount(3, insight.Sessions); Assert.AreEqual(2000, insight.Sessions[0].DistanceMeters);
        Assert.AreEqual(480, insight.Sessions[0].MovingSeconds); Assert.AreEqual(960, insight.HourlySeconds.Sum(), 1e-8);
        Assert.AreEqual(7, insight.Classes.Single().Key, "FH6's X class must be retained.");
    }
    [TestMethod]
    public void StreaksUseRecordedLocalDatesAndHourlyTimeSplitsAtMidnight()
    {
        var a = Sample(new(2026, 11, 1, 23, 58, 0, TimeSpan.FromHours(14)));
        var b = Sample(new(2026, 11, 2, 12, 0, 0, TimeSpan.FromHours(-12)));
        var c = Sample(new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero));
        var insight = FootprintInsights.Create(Report(a, b, c));
        Assert.AreEqual(2, insight.LongestStreak!.Days); Assert.AreEqual(new DateOnly(2026, 11, 1), insight.LongestStreak.Start);
        Assert.AreEqual(96, insight.HourlySeconds[23], 1e-8); Assert.AreEqual(144, insight.HourlySeconds[0], 1e-8);
        Assert.AreEqual(720, insight.HourlySeconds.Sum(), 1e-8);
    }
    [TestMethod]
    public void CalendarAvailabilityIncludesCrossYearWeeksAndExcludesInvalidReplayAndFutureRecords()
    {
        var good = Sample(new(2026, 1, 1, 0, 5, 0, TimeSpan.FromHours(14)));
        var index = new FootprintDateIndex([good, Sample(good.StartedAt.AddMonths(1)) with { Source = TelemetrySourceKind.Replay },
            Sample(good.StartedAt.AddMonths(2)) with { DistanceMeters = double.NaN }, Sample(good.StartedAt.AddYears(1))], new(2026, 12, 31));
        Assert.IsTrue(index.HasRecords(new(2025, 12, 29), 0, true)); Assert.IsFalse(index.HasRecords(new(2025, 12, 29), 0));
        Assert.IsTrue(index.HasRecords(new(2026, 1, 20), 1)); Assert.IsTrue(index.HasRecords(new(2026, 8, 1), 2));
        Assert.IsFalse(index.HasRecords(new(2026, 2, 1), 1)); Assert.IsFalse(index.HasRecords(new(2026, 3, 1), 1)); Assert.IsFalse(index.HasRecords(new(2027, 1, 1), 2));
    }
    [TestMethod]
    public void MetadataPrecisionAndUnknownVehicleFieldsDoNotProduceInventedPreferences()
    {
        var sample = Sample(new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)) with { CarClass = -1, DrivetrainType = 99, MaximumSpeed = double.NaN, DistanceMeters = 1000.123456 };
        var report = Report(sample, sample with { EndedAt = sample.StartedAt.AddMinutes(1), DistanceMeters = 20 });
        var insight = FootprintInsights.Create(report);
        Assert.IsEmpty(insight.Classes); Assert.IsEmpty(insight.Drivetrains); Assert.IsNull(insight.FastestRecord);
        Assert.AreEqual(sample.DistanceMeters, insight.Days.Single().DistanceMeters, 1e-10);
    }
    [TestMethod]
    public void ElevationRejectsNoiseAndBreaksAtTeleportsWithoutSnappingToRoads()
    {
        FootprintPoint Point(uint time, float height) => new(time, new(time / 1000f, height, 9000), 20);
        var values = new[] { Point(0, 10), Point(1000, 10.25f), Point(2000, 9.75f), Point(3000, 10), Point(4000, 20), Point(5000, 30), Point(6000, 25), Point(7000, 35) };
        var result = FootprintElevation.Measure(values)!;
        Assert.AreEqual(30, result.ClimbMeters, .3); Assert.AreEqual(9.75, result.Minimum); Assert.AreEqual(35, result.Maximum);
        var teleport = FootprintElevation.Measure([Point(0, 0), Point(1000, 10), Point(2000, 10000), Point(3000, 10010)])!;
        Assert.AreEqual(20, teleport.ClimbMeters);
        var noise = FootprintElevation.Measure(Enumerable.Range(0, 100).Select(i => Point((uint)i * 1000, 20 + (i % 2 == 0 ? .25f : -.25f))).ToArray())!;
        Assert.AreEqual(0, noise.ClimbMeters);
    }
}
