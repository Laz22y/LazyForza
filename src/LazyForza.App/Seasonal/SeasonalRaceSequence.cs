using LazyForza.Domain;

namespace LazyForza.Seasonal;

internal readonly record struct SeasonalRaceVehicle(int Ordinal, int PerformanceIndex);

internal sealed record SeasonalRaceStage(Guid SessionId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    string? FinishedRoute, bool? ReturnedToFreeDriving, SeasonalRaceVehicle Vehicle, string WorldId = TrackWorld.Japan,
    Guid? RouteId = null, RaceStageTiming? Timing = null);

internal sealed record SeasonalMatchedStage(int RouteIndex, RaceStageTiming? Timing);

internal sealed record SeasonalRaceMatch(SeasonalEvent Activity, IReadOnlyList<SeasonalMatchedStage> Stages, DateTimeOffset SeasonEndsAt)
{
    internal int FinishedStages => Stages.Count;

    internal string RouteName(int index, bool english)
    {
        var route = Stages[index].RouteIndex;
        return english && Activity.EnglishRoutes is { } names && route < names.Length && !string.IsNullOrWhiteSpace(names[route])
            ? names[route] : Activity.Routes[route];
    }
}

internal sealed class SeasonalRaceSequence
{
    private sealed record Stage(string Route, bool? ReturnedToFreeDriving, SeasonalRaceVehicle Vehicle, Guid? RouteId, RaceStageTiming? Timing);
    private static readonly TimeSpan MaximumStageGap = TimeSpan.FromMinutes(20);
    private static readonly StringComparer RouteNames = StringComparer.OrdinalIgnoreCase;
    private readonly List<Stage> stages = [];
    private Guid lastSession;
    private DateTimeOffset lastEnd;
    private (int Series, int Season, string WorldId)? scope;

    internal SeasonalRaceMatch? Observe(SeasonalCatalog catalog, SeasonalRaceStage finish, DateTimeOffset now)
    {
        if (catalog.ActiveAt(now) is not { } active) { Reset(); return null; }
        var (series, season) = active;
        var week = series.Seasons[season];
        if (scope != (series.Number, season, finish.WorldId))
        {
            Reset();
            scope = (series.Number, season, finish.WorldId);
        }
        if (finish.StartedAt < week.Start || finish.EndedAt < finish.StartedAt || finish.EndedAt > now ||
            finish.SessionId == lastSession || finish.EndedAt < lastEnd) return null;
        if (finish.EndedAt - lastEnd > MaximumStageGap || finish.FinishedRoute is null) stages.Clear();
        lastSession = finish.SessionId;
        lastEnd = finish.EndedAt;
        if (finish.FinishedRoute is not { } finishedRoute) return null;

        // Replaying a solo route leaves the other completed routes available.
        if (finish.ReturnedToFreeDriving == true && stages.All(stage => stage.ReturnedToFreeDriving == true) &&
            stages.Any(stage => stage.RouteId.HasValue && finish.RouteId.HasValue ? stage.RouteId == finish.RouteId : RouteNames.Equals(stage.Route, finishedRoute))) return null;

        stages.Add(new(finishedRoute, finish.ReturnedToFreeDriving, finish.Vehicle, finish.RouteId, finish.Timing));
        if (stages.Count > 3) stages.RemoveAt(0);
        var eligible = SeasonalProgress.Bind(week.Events, series.Number, (SeasonalScope)season, week.Start)
            .Where(e => e.Type is "Horizon Life - The Trial" or "Championship")
            .Where(e => e.WorldId == finish.WorldId && e.Routes.Length == 3).ToArray();
        if (finish.ReturnedToFreeDriving == true &&
            (stages.Count == 3 || stages.Count == 2 && stages[0].ReturnedToFreeDriving == false))
        {
            var candidates = eligible.Where(e => Matches(e, stages.Count - 1)).ToArray();
            if (candidates.Length == 1)
            {
                var activity = candidates[0];
                var results = stages.Select(stage => new SeasonalMatchedStage(RouteIndex(activity, stage), stage.Timing)).ToArray();
                var match = new SeasonalRaceMatch(activity, results, week.End);
                stages.Clear();
                return match;
            }
        }

        // The same exit must be plausible between all known stages of a candidate.
        while (stages.Count > 0 && (stages.Count == 3 || !eligible.Any(e => Matches(e, stages.Count))))
            stages.RemoveAt(0);
        return null;
    }

    private static int RouteIndex(SeasonalEvent activity, Stage stage) =>
        activity.RouteIds is { } ids
            ? stage.RouteId is { } id ? Array.IndexOf(ids, id) : -1
            : Array.FindIndex(activity.Routes, name => RouteNames.Equals(name, stage.Route));

    private bool Matches(SeasonalEvent activity, int intermediateStages)
    {
        if (activity.RouteIds is null && activity.Routes.Distinct(RouteNames).Count() != activity.Routes.Length) return false;
        var matched = new HashSet<int>();
        bool sawFreeDriving = false, sawDirectTransition = false;
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            var index = RouteIndex(activity, stage);
            if (index < 0 || index >= activity.Routes.Length || !matched.Add(index)) return false;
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
