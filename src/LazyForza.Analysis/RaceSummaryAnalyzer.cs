using LazyForza.Domain;

namespace LazyForza.Analysis;

public static class RaceSummaryAnalyzer
{
    public static RaceTimingSummary? Create(TrackTemplate track, int sectorCount, Guid sessionId,
        IEnumerable<LapSummary> session, IReadOnlyList<LapSummary> history, LapDeltaComparison comparison)
    {
        var valid = session.Where(lap => lap.SessionId == sessionId && lap.TrackId == track.Id &&
            lap.Direction == track.Direction && lap.IsValid && double.IsFinite(lap.TotalSeconds) && lap.TotalSeconds > 0)
            .OrderBy(lap => lap.StartedAt).ToArray();
        if (valid.Length == 0) return null;

        var best = valid.MinBy(lap => lap.TotalSeconds)!;
        var run = track.LayoutKind == TrackLayoutKind.PointToPoint ? valid[^1] : best;
        var reference = history.Count == 0 ? null : LapDeltaAnalysis.SelectReference(track, sectorCount,
            history.Where(lap => lap.SessionId != sessionId), run.Vehicle, comparison);
        double? theoretical = null;
        RaceSectorLoss? loss = null;
        if (HasSplits(run))
        {
            // A theoretical lap combines only splits actually driven in this circuit session.
            // For a single run compare against the same real lap as the headline delta.
            var peers = track.LayoutKind == TrackLayoutKind.Circuit
                ? valid.Where(lap => lap.TrackRevision == run.TrackRevision &&
                    lap.SectorSchemaVersion == run.SectorSchemaVersion && HasSplits(lap)).ToArray()
                : [];
            if (peers.Length >= 2)
            {
                var review = RaceReviewAnalyzer.Analyze(peers);
                theoretical = review.TheoreticalBestSeconds;
                foreach (var sector in review.Sectors) Compare(sector.Index, sector.BestSeconds, false);
            }
            else if (reference is not null && HasSplits(reference))
            {
                foreach (var sector in reference.Segments) Compare(sector.Index, sector.TimeSeconds, true);
            }
        }
        return new(track.Name, track.LayoutKind, valid.Length, valid[^1].TotalSeconds, best.TotalSeconds,
            run.Vehicle.CarClass, run.Vehicle.PerformanceIndex, comparison, reference?.TotalSeconds, theoretical,
            valid.TakeLast(3).Select(lap => lap.TotalSeconds).ToArray(), loss);

        bool HasSplits(LapSummary lap)
        {
            if (sectorCount < 1 || lap.Segments.Count != sectorCount) return false;
            double sum = 0;
            for (var i = 0; i < sectorCount; i++)
            {
                var split = lap.Segments[i];
                if (split.Index != i || !split.IsValid || !double.IsFinite(split.TimeSeconds) || split.TimeSeconds <= 0)
                    return false;
                sum += split.TimeSeconds;
            }
            return Math.Abs(sum - lap.TotalSeconds) <= .001;
        }

        void Compare(int index, double baseline, bool againstHistory)
        {
            var difference = run.Segments[index].TimeSeconds - baseline;
            if (difference >= .0005 && difference > (loss?.Seconds ?? 0))
                loss = new(index, sectorCount, difference, againstHistory);
        }
    }
}
