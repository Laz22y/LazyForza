using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LazyForza.Seasonal;

internal enum SeasonalScope { Summer, Autumn, Winter, Spring, Series }

internal readonly record struct SeasonalActivityKey(int Series, SeasonalScope Scope, string Identity)
{
    internal string Token => ((int)Scope).ToString(CultureInfo.InvariantCulture) + ":" + Identity;

    internal static SeasonalActivityKey Create(int series, SeasonalScope scope, SeasonalEvent activity)
    {
        var name = string.IsNullOrWhiteSpace(activity.EnglishName) ? activity.Name : activity.EnglishName;
        var source = string.IsNullOrWhiteSpace(activity.ActivityId)
            ? activity.Type + "\0" + name.Trim()
            : "id\0" + activity.ActivityId.Trim();
        return new(series, scope, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))));
    }
}

internal readonly record struct SeasonalScore(long Points, long TotalPoints)
{
    internal bool Reaches(int? threshold) => threshold.HasValue && Points >= threshold;
}

internal sealed class SeasonalCompletionLedger(Func<int, string?> load, Action<int, string> save)
{
    private sealed record Snapshot(int Version, Dictionary<string, DateTimeOffset> Done);
    private readonly Dictionary<int, Snapshot?> seriesStates = [];
    internal event Action? Changed;

    internal static SeasonalCompletionLedger InMemory() => new(_ => null, (_, _) => { });
    internal static string SettingKey(int series) => "seasonal.progress." + series.ToString(CultureInfo.InvariantCulture);

    internal bool IsComplete(SeasonalActivityKey key) => Get(key.Series)?.Done.ContainsKey(key.Token) == true;

    internal bool Set(IEnumerable<SeasonalActivityKey> keys, bool completed, DateTimeOffset confirmedAt)
    {
        var activities = keys.Distinct().ToArray();
        if (activities.Length == 0) return false;
        var series = activities[0].Series;
        if (activities.Any(key => key.Series != series)) throw new ArgumentException("A progress update must belong to one series.", nameof(keys));
        var snapshot = Get(series) ?? throw new InvalidDataException("Seasonal progress data cannot be read.");
        var done = new Dictionary<string, DateTimeOffset>(snapshot.Done, StringComparer.Ordinal);
        var changed = false;
        foreach (var activity in activities)
            changed |= completed ? done.TryAdd(activity.Token, confirmedAt) : done.Remove(activity.Token);
        if (!changed) return false;
        var next = new Snapshot(1, done);
        save(series, JsonSerializer.Serialize(next));
        seriesStates[series] = next;
        Changed?.Invoke();
        return true;
    }

    private Snapshot? Get(int series)
    {
        if (seriesStates.TryGetValue(series, out var cached)) return cached;
        var json = load(series);
        if (string.IsNullOrEmpty(json)) return seriesStates[series] = new(1, new(StringComparer.Ordinal));
        try
        {
            return seriesStates[series] = JsonSerializer.Deserialize<Snapshot>(json) is { Version: 1, Done: not null } snapshot
                ? snapshot : null;
        }
        catch (JsonException) { return seriesStates[series] = null; }
    }
}

internal static class SeasonalProgress
{
    internal static bool IsActivity(this SeasonalEvent item) =>
        item.Type is not ("Season Reward" or "Series Reward" or "Badge" or "Community Gift" or "Playlist History");

    internal static IEnumerable<SeasonalEvent> Bind(
        IEnumerable<SeasonalEvent> events, int series, SeasonalScope scope, DateTimeOffset starts)
    {
        var daily = 0;
        var seen = new Dictionary<SeasonalActivityKey, int>();
        foreach (var item in events)
        {
            var start = item.Type == "Daily Challenge" ? starts.AddDays(daily++) : starts;
            if (!item.IsActivity()) { yield return item; continue; }
            var key = SeasonalActivityKey.Create(series, scope, item);
            var duplicate = seen.GetValueOrDefault(key);
            seen[key] = duplicate + 1;
            if (duplicate > 0) key = key with { Identity = key.Identity + "-" + duplicate.ToString(CultureInfo.InvariantCulture) };
            yield return item with { ProgressKey = key, AvailableFrom = start };
        }
    }

    internal static SeasonalScore Score(IEnumerable<SeasonalEvent> activities, SeasonalCompletionLedger ledger)
    {
        long score = 0;
        long total = 0;
        foreach (var entry in activities.DistinctBy(item => item.ProgressKey))
        {
            if (entry.ProgressKey is not { } key) continue;
            var points = entry.Points ?? throw new InvalidDataException($"Missing points for seasonal activity '{entry.Name}'.");
            total += points;
            if (ledger.IsComplete(key)) score += points;
        }
        return new(score, total);
    }

    internal static SeasonalScore ScoreWeek(SeasonBoard board, SeasonalCompletionLedger ledger)
    {
        var week = Score(board.Events, ledger);
        var rivals = Score(board.Shared.Where(item => item.Type == "Monthly Rivals"), ledger);
        return new(week.Points + rivals.Points / 4, week.TotalPoints + rivals.TotalPoints / 4);
    }

    internal static IEnumerable<SeasonalEvent> BindSeries(SeasonalSeries series) =>
        Bind(series.Shared, series.Number, SeasonalScope.Series, series.Seasons[0].Start).Concat(
            series.Seasons.SelectMany((week, index) => Bind(week.Events, series.Number, (SeasonalScope)index, week.Start)));

    internal static SeasonalScore ScoreSeries(SeasonalSeries series, SeasonalCompletionLedger ledger) => Score(BindSeries(series), ledger);
}
