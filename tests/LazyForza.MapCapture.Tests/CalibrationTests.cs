using LazyForza.Domain;
using LazyForza.MapCapture;
using LazyForza.Telemetry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LazyForza.MapCapture.Tests;

[TestClass]
public sealed class CalibrationTests
{
    internal static CaptureManifest KnownCalibration()
    {
        var m = new CaptureManifest { CalibrationRequired = true };
        m.Tiles.Add(new(0, "tile-000000.png", "", -200, -300, false));
        var pixels = new[] { (100, 100), (1500, 100), (100, 1100), (1500, 1100), (800, 100), (800, 1100), (100, 600), (1500, 600), (800, 600) };
        var worldToLocal = new AffineTransform(.5, .1, -1500, -.05, -.4, 3500).Inverse();
        for (var id = 0; id < pixels.Length; id++)
        {
            var (px, py) = pixels[id]; var world = worldToLocal.Apply(px, py);
            var now = DateTimeOffset.Parse("2026-11-04T10:00:00Z").AddSeconds(id * 10);
            var position = new PositionSample(world.X, 42 + id, world.Y, id * 100, id * 100 + 60, (uint)(id * 1000), now, now.AddSeconds(1), 60, .01);
            m.CalibrationTargets.Add(new(id, 0, px - 200, py - 300, id >= 6));
            m.CalibrationPoints.Add(new(id, 0, px, py, id >= 6, position, .99, "", ""));
        }
        return m;
    }

    [TestMethod]
    public void FitsWorldToFinalImageAndInverseWithHeldOutPoints()
    {
        var m = KnownCalibration(); var fit = CoordinateCalibration.Fit(m, -250, -350);
        Assert.AreEqual(6, fit.FitPointCount); Assert.AreEqual(3, fit.ValidationPointCount);
        Assert.IsTrue(fit.MaximumErrorPixels < 1e-8);
        foreach (var p in m.CalibrationPoints)
        {
            var pixel = fit.WorldToPixel.Apply(p.Position.X, p.Position.Z);
            Assert.AreEqual(p.LocalPixelX + 50, pixel.X, 1e-8); Assert.AreEqual(p.LocalPixelY + 50, pixel.Y, 1e-8);
            var world = fit.PixelToWorld.Apply(pixel.X, pixel.Y);
            Assert.AreEqual(p.Position.X, world.X, 1e-8); Assert.AreEqual(p.Position.Z, world.Y, 1e-8);
        }
    }

    [TestMethod]
    public void HeldOutFailureCannotBeHiddenByRefittingOrCleanup()
    {
        var m = KnownCalibration(); m.CalibrationPoints[8] = m.CalibrationPoints[8] with { LocalPixelX = 820 };
        Assert.ThrowsExactly<InvalidDataException>(() => CoordinateCalibration.Fit(m, 0, 0));
        m = KnownCalibration(); m.CalibrationPoints[0] = m.CalibrationPoints[0] with { LocalPixelX = 170 };
        Assert.ThrowsExactly<InvalidDataException>(() => CoordinateCalibration.Fit(m, 0, 0));
    }

    [TestMethod]
    public void RejectsDuplicateCollinearAndNonFiniteCalibration()
    {
        var m = KnownCalibration(); m.CalibrationPoints[8] = m.CalibrationPoints[8] with { Position = m.CalibrationPoints[0].Position };
        Assert.ThrowsExactly<InvalidDataException>(() => CoordinateCalibration.Fit(m, 0, 0));
        m = KnownCalibration();
        m.CalibrationPoints = m.CalibrationPoints.Select(p => p with { Position = p.Position with { Z = p.Position.X * 2 } }).ToList();
        Assert.ThrowsExactly<InvalidDataException>(() => CoordinateCalibration.Fit(m, 0, 0));
        m = KnownCalibration(); m.CalibrationPoints[8] = m.CalibrationPoints[8] with { LocalPixelX = double.NaN };
        Assert.ThrowsExactly<InvalidDataException>(() => CoordinateCalibration.Fit(m, 0, 0));
    }

    [TestMethod]
    public void FreshStationaryWindowRejectsCachedReplayDuplicateAndMovingData()
    {
        var start = DateTimeOffset.Parse("2026-11-04T10:00:00Z");
        var window = new StationaryPositionWindow(start);
        Assert.IsNull(window.Add(Frame(1, start.AddSeconds(-2)), start));
        Assert.IsNull(window.Add(Frame(2, start) with { Source = TelemetrySourceKind.Replay }, start));
        var duplicate = Frame(3, start);
        for (var i = 0; i < 30; i++) Assert.IsNull(window.Add(duplicate, start.AddMilliseconds(i * 30)));
        for (var i = 0; i < 15; i++)
        {
            var at = start.AddSeconds(2).AddMilliseconds(i * 50); var frame = Frame(100 + i, at);
            if (i == 8) frame = frame with { Raw = frame.Raw with { Speed = 5 } };
            Assert.IsNull(window.Add(frame, at));
        }
        PositionSample? sample = null;
        for (var i = 0; i < 25 && sample is null; i++)
        { var at = start.AddSeconds(3).AddMilliseconds(i * 50); sample = window.Add(Frame(200 + i, at), at); }
        Assert.IsNotNull(sample); Assert.IsTrue(sample.PacketCount >= 12); Assert.AreEqual(1000, sample.X, 1e-6);
        Assert.IsTrue(sample.FirstReceivedAt >= start.AddSeconds(2.45));
    }

    [TestMethod]
    public void StationaryWindowResetsAfterGapsAndAcceptsTimestampWrap()
    {
        var start = DateTimeOffset.Parse("2026-11-04T10:00:00Z"); var window = new StationaryPositionWindow(start);
        for (var i = 0; i < 8; i++)
        { var at = start.AddMilliseconds(i * 50); Assert.IsNull(window.Add(Frame(i, at), at)); }
        PositionSample? sample = null;
        for (var i = 0; i < 20; i++)
        {
            var at = start.AddSeconds(2).AddMilliseconds(i * 50); var frame = Frame(i + 100, at);
            frame = frame with { Raw = frame.Raw with { TimestampMS = unchecked(uint.MaxValue - 300 + (uint)i * 50) } };
            sample = window.Add(frame, at); if (sample is not null) break;
        }
        Assert.IsNotNull(sample); Assert.IsTrue(sample.FirstReceivedAt >= start.AddSeconds(2));
    }

    [TestMethod]
    public async Task CalibrationReceiverUsesHubForFreshOfficialPacketsAndReleasesPort()
    {
        int port;
        using (var reservation = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            port = ((System.Net.IPEndPoint)reservation.Client.LocalEndPoint!).Port;
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using (var receiver = await CalibrationTelemetry.StartAsync(new CaptureProfile { TelemetryPort = port }, lifetime.Token))
        {
            using var sender = new System.Net.Sockets.UdpClient();
            using var sending = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var source = Task.Run(async () =>
            {
                for (var i = 0; ; i++)
                {
                    sending.Token.ThrowIfCancellationRequested();
                    var packet = Fh6PacketBuilder.BuildDemoPacket(i, 50);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), (uint)(i * 20));
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(244, 4), 1234);
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(248, 4), 40);
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(252, 4), -789);
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(256, 4), 0); packet[315] = 0;
                    await sender.SendAsync(packet, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port), sending.Token);
                    await Task.Delay(20, sending.Token);
                }
            }, sending.Token);
            try
            {
                var sample = await receiver.SampleAsync(DateTimeOffset.UtcNow, () => { }, lifetime.Token);
                Assert.AreEqual(1234, sample.X); Assert.AreEqual(-789, sample.Z); Assert.IsTrue(sample.PacketCount >= 12);
            }
            finally { sending.Cancel(); try { await source; } catch (OperationCanceledException) { } }
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => receiver.SampleAsync(DateTimeOffset.UtcNow, () => { }, cancelled.Token));
        }
        using var rebound = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
        Assert.AreEqual(port, ((System.Net.IPEndPoint)rebound.Client.LocalEndPoint!).Port);
    }

    private static TelemetryFrame Frame(long sequence, DateTimeOffset at)
    {
        var parser = new Fh6PacketParser();
        Assert.IsTrue(parser.TryParse(Fh6PacketBuilder.BuildDemoPacket(sequence, 60), sequence, at, TelemetrySourceKind.Live, out var frame, out _));
        return frame! with { Raw = frame.Raw with { IsRaceOn = 1, Speed = 0, Accel = 0, Position = new(1000, 40, -700), TimestampMS = (uint)(sequence * 50) } };
    }
}
