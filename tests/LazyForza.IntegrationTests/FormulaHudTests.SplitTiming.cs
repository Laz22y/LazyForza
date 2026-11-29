using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;

namespace LazyForza.IntegrationTests;

public sealed partial class FormulaHudTests
{
    [TestMethod]
    [DataRow(20d, 2d)]
    [DataRow(2d, 20d)]
    public void AShortNeighborRestoresTheTimerWhileTheSameSplitIsStillAvailable(double previous, double next)
    {
        var presentation = new FormulaLapPresentation();
        var state = SplitState(previous, next);
        presentation.Update(state with { CumulativeHistoricalDeltaSeconds = null }, 0, false);
        var reachedFull = false;
        FormulaLapVisual visual = default;
        for (var tick = 1; tick <= 40; tick++)
        {
            // Corrections to the same split must not restart its presentation window.
            visual = presentation.Update(state with { CumulativeHistoricalDeltaSeconds = -.2 - tick * .001 }, tick * .05, false);
            reachedFull |= visual.SplitAmount == 1;
            if (tick >= 24) Assert.AreEqual(0d, visual.SplitAmount);
        }
        Assert.IsTrue(reachedFull, "A short pulse must still finish its entry animation and be readable.");
        Assert.IsNull(visual.SplitDelta);
        presentation.Update(state with { CumulativeHistoricalDeltaSeconds = null }, 2.05, false);
        Assert.AreEqual(0d, presentation.Update(state, 2.10, false).SplitAmount,
            "The same event must not replay when its value briefly disappears and returns.");
        Assert.AreEqual(1d, presentation.Update(state with { CompetitionSessionId = Guid.NewGuid() }, 2.15, true).SplitAmount,
            "A new session must clear the old pulse and timer dwell.");
    }

    [TestMethod]
    public void LongerSectorsKeepTheirSplitReadableForLonger()
    {
        var shortPresentation = new FormulaLapPresentation();
        var longPresentation = new FormulaLapPresentation();
        var shortState = SplitState(2, 2);
        var longState = SplitState(12, 12);
        shortPresentation.Update(shortState with { CumulativeHistoricalDeltaSeconds = null }, 0, false);
        longPresentation.Update(longState with { CumulativeHistoricalDeltaSeconds = null }, 0, false);
        for (var tick = 1; tick <= 45; tick++)
        {
            var shortVisual = shortPresentation.Update(shortState, tick * .05, false);
            var longVisual = longPresentation.Update(longState, tick * .05, false);
            if (tick == 30)
            {
                Assert.AreEqual(0d, shortVisual.SplitAmount);
                Assert.AreEqual(1d, longVisual.SplitAmount);
            }
            if (tick == 45) Assert.AreEqual(0d, longVisual.SplitAmount, "Long segments must also release the timer.");
        }
    }

    [TestMethod]
    public void DenseBoundariesGuaranteeTimerDwellWithoutReplayingQueuedSplits()
    {
        var presentation = new FormulaLapPresentation();
        var state = Lap() with
        {
            CurrentSector = 1,
            Sectors = Lap().Sectors.Select(sector => sector with
            {
                CurrentSeconds = .4, CurrentCompetitionBestSeconds = .4, HistoricalBestSeconds = .4
            }).ToArray()
        };
        presentation.Update(state with { CumulativeHistoricalDeltaSeconds = null }, 0, false);
        var previousAmount = 0d;
        var timerSince = double.NegativeInfinity;
        var pulses = 0;
        for (var tick = 1; tick <= 120; tick++)
        {
            var now = tick * .05;
            var sector = 1 + tick / 8;
            var visual = presentation.Update(state with { CurrentSector = sector, CumulativeHistoricalDeltaSeconds = -sector * .1 }, now, false);
            if (visual.SplitAmount > 0 && previousAmount == 0)
            {
                Assert.IsTrue(now - timerSince >= .8 - .000001, "The full timer must have its own readable interval between pulses.");
                Assert.AreEqual(sector, visual.SplitSector, "A new pulse must describe the latest boundary, not an old queued one.");
                pulses++;
            }
            if (previousAmount > 0 && visual.SplitAmount == 0) timerSince = now;
            if (visual.SplitAmount > 0)
                Assert.AreEqual(-visual.SplitSector * .1, visual.SplitDelta,
                    "The exiting pulse must keep its own sector label and value when another boundary arrives.");
            previousAmount = visual.SplitAmount;
        }
        Assert.IsTrue(pulses >= 3 && pulses < 8, "Dense split events should not turn into an uninterrupted overlay.");
    }

    [TestMethod]
    public void LiveDeltaKeepsUpdatingWhenItsShortSplitDetailExpires()
    {
        var presentation = new FormulaLapPresentation();
        var state = SplitState(2, 2) with { ContinuousDeltaEnabled = true, ContinuousDeltaSeconds = -.2 };
        FormulaLapVisual visual = default;
        for (var tick = 0; tick <= 30; tick++)
        {
            visual = presentation.Update(state with { ContinuousDeltaSeconds = -.2 - tick * .01 }, tick * .05, false);
            Assert.AreEqual(0d, visual.SplitAmount);
        }
        Assert.AreEqual(1d, visual.LiveAmount);
        Assert.AreEqual(-.5, visual.LiveDelta);
        Assert.IsNull(visual.DetailDelta, "The small split detail must expire even while the module still exposes it.");
        var next = presentation.Update(state with { CurrentSector = 2, CumulativeHistoricalDeltaSeconds = -.4 }, 1.55, false);
        Assert.AreEqual(-.4, next.DetailDelta);
        Assert.AreEqual(1d, next.LiveAmount);
    }

    private static LapHudState SplitState(double previous, double next) => Lap() with
    {
        CurrentSector = 1,
        CumulativeHistoricalDeltaSeconds = -.2,
        Sectors =
        [
            new(0, previous, previous, previous, -.2, SectorColorState.Green, false),
            new(1, null, next, next, null, SectorColorState.Gray, true),
            new(2, null, next, next, null, SectorColorState.Gray, false)
        ]
    };
}
