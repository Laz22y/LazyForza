namespace LazyForza.Seasonal;

internal readonly record struct SeasonalRaceVehicle(int Ordinal, int PerformanceIndex);

internal sealed record SeasonalRaceStage(Guid SessionId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    string? FinishedRoute, bool? ReturnedToFreeDriving, SeasonalRaceVehicle Vehicle);

internal sealed record SeasonalRaceMatch(SeasonalEvent Activity, int FinishedStages, DateTimeOffset SeasonEndsAt);

internal sealed class SeasonalRaceSequence
{
    private sealed record Stage(string Route, bool? ReturnedToFreeDriving, SeasonalRaceVehicle Vehicle);
    private static readonly TimeSpan MaximumStageGap = TimeSpan.FromMinutes(20);
    private static readonly StringComparer RouteNames = StringComparer.OrdinalIgnoreCase;
    private readonly List<Stage> stages = [];
    private Guid lastSession;
    private DateTimeOffset lastEnd;
    private (int Series, int Season)? scope;

    internal SeasonalRaceMatch? Observe(SeasonalCatalog catalog, SeasonalRaceStage finish, DateTimeOffset now)
    {
        if (catalog.ActiveAt(now) is not { } active) { Reset(); return null; }
        var (series, season) = active;
        var week = series.Seasons[season];
        if (scope != (series.Number, season))
        {
            Reset();
            scope = (series.Number, season);
        }
        if (finish.StartedAt < week.Start || finish.EndedAt < finish.StartedAt || finish.EndedAt > now ||
            finish.SessionId == lastSession || finish.EndedAt < lastEnd) return null;
        if (finish.EndedAt - lastEnd > MaximumStageGap || finish.FinishedRoute is null) stages.Clear();
        lastSession = finish.SessionId;
        lastEnd = finish.EndedAt;
        if (finish.FinishedRoute is not { } finishedRoute) return null;

        // Replaying a solo route leaves the other completed routes available.
        if (finish.ReturnedToFreeDriving == true && stages.All(stage => stage.ReturnedToFreeDriving == true) &&
            stages.Any(stage => RouteNames.Equals(stage.Route, finishedRoute))) return null;

        stages.Add(new(finishedRoute, finish.ReturnedToFreeDriving, finish.Vehicle));
        if (stages.Count > 3) stages.RemoveAt(0);
        var eligible = SeasonalProgress.Bind(week.Events, series.Number, (SeasonalScope)season, week.Start)
            .Where(e => e.Type is "Horizon Life - The Trial" or "Championship")
            .Where(e => e.Routes.Length == 3).ToArray();
        if (finish.ReturnedToFreeDriving == true &&
            (stages.Count == 3 || stages.Count == 2 && stages[0].ReturnedToFreeDriving == false))
        {
            var candidates = eligible.Where(e => Matches(e, stages.Count - 1)).ToArray();
            if (candidates.Length == 1)
            {
                var match = new SeasonalRaceMatch(candidates[0], stages.Count, week.End);
                stages.Clear();
                return match;
            }
        }

        // The same exit must be plausible between all known stages of a candidate.
        while (stages.Count > 0 && (stages.Count == 3 || !eligible.Any(e => Matches(e, stages.Count))))
            stages.RemoveAt(0);
        return null;
    }

    private bool Matches(SeasonalEvent activity, int intermediateStages)
    {
        var remainingRoutes = new HashSet<string>(activity.Routes, RouteNames);
        if (remainingRoutes.Count != activity.Routes.Length) return false;
        bool sawFreeDriving = false, sawDirectTransition = false;
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            if (!remainingRoutes.Remove(stage.Route)) return false;
            if (i >= intermediateStages) continue;
            sawFreeDriving |= stage.ReturnedToFreeDriving == true;
            sawDirectTransition |= stage.ReturnedToFreeDriving == false;
        }
        var trial = activity.Type == "Horizon Life - The Trial";
        if (sawFreeDriving) return !sawDirectTransition && !trial;
        if (!sawDirectTransition && !trial) return true;
        var vehicle = stages[0].Vehicle;
        return vehicle.Ordinal > 0 && vehicle.PerformanceIndex > 0 && stages.All(stage => stage.Vehicle == vehicle);
    }

    internal void Reset()
    {
        stages.Clear();
        lastSession = Guid.Empty;
        lastEnd = default;
        scope = null;
    }
}
