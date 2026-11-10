using LazyForza.Domain;

namespace LazyForza.Analysis.Tests;

[TestClass]
public sealed class FootprintTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 10, 4, 0, 0, TimeSpan.Zero);
    private static TelemetryFrame Frame(int i, Vector3F position, uint? timestamp = null) => new(i, Start.AddMilliseconds(i * 20), TelemetrySourceKind.Live,
        new() { IsRaceOn = 1, TimestampMS = timestamp ?? (uint)(i * 20), Position = position, Speed = 50, CarOrdinal = 123 },
        new(180, 0, 0, 0, 0, 0, 0, 0, default), ReadOnlyMemory<byte>.Empty);

    [TestMethod]
    public void OffRoadAndElevationMeasureEveryFrameWhileStoredPointsAreBounded()
    {
        var recorder = new FootprintAccumulator("fh6-japan");
        for (var i = 0; i <= 500; i++) recorder.Accept(Frame(i, new(i * .6f, i * .8f, 12000)));
        var chunk = recorder.Finish()!;
        Assert.AreEqual(500, chunk.Summary.DistanceMeters, .001);
        Assert.AreEqual(10, chunk.Summary.DrivingSeconds, .00001);
        Assert.AreEqual(51, chunk.Points.Count);
        Assert.AreEqual(new Vector3F(300, 400, 12000), chunk.Points[^1].Position);
    }
    [TestMethod]
    public void LongDrivesRetainDistanceAcrossStorageBoundaries()
    {
        var recorder = new FootprintAccumulator("fh6-japan"); double distance = 0;
        for (var i = 0; i <= 31_000; i++)
        {
            var complete = recorder.Accept(Frame(i, new(i, 0, 0)));
            if (complete is not null) { distance += complete.Summary.DistanceMeters; Assert.IsTrue(complete.Points.Count <= 1502); }
        }
        distance += recorder.Finish()!.Summary.DistanceMeters;
        Assert.AreEqual(31_000, distance, .0001);
    }
    [TestMethod]
    public void TeleportsGapsAndVehicleChangesDoNotJoinTrajectories()
    {
        var recorder = new FootprintAccumulator("fh6-japan");
        recorder.Accept(Frame(1, new(0, 0, 0))); recorder.Accept(Frame(2, new(1, 0, 0)));
        var chunk = recorder.Accept(Frame(3, new(5000, 0, 0)))!;
        Assert.AreEqual(1, chunk.Summary.DistanceMeters);
        recorder.Accept(Frame(4, new(5001, 0, 0)));
        chunk = recorder.Accept(Frame(200, new(5002, 0, 0)))!;
        Assert.AreEqual(1, chunk.Summary.DistanceMeters);
        Assert.AreEqual(0, recorder.Accept(Frame(201, new(5003, 0, 0)) with { Raw = Frame(201, new(5003, 0, 0)).Raw with { CarOrdinal = 456 } })!.Summary.DistanceMeters);
    }
    [TestMethod]
    public void ReplayDuplicatesInvalidCoordinatesAndTimestampWrapRespectSourceBoundaries()
    {
        var recorder = new FootprintAccumulator("fh6-japan");
        recorder.Accept(Frame(1, new(0, 0, 0), uint.MaxValue - 9));
        recorder.Accept(Frame(2, new(1, 0, 0), 10));
        recorder.Accept(Frame(2, new(50, 0, 0), 10));
        recorder.Accept(Frame(3, new(50, 0, 0), 30) with { Source = TelemetrySourceKind.Replay });
        var chunk = recorder.Accept(Frame(4, new(float.NaN, 0, 0), 50))!;
        Assert.AreEqual(1, chunk.Summary.DistanceMeters);
        Assert.AreEqual(.02, chunk.Summary.DrivingSeconds, .00001);
        Assert.IsNull(recorder.Snapshot);
    }
}
