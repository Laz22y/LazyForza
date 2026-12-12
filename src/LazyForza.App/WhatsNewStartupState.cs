using System.Collections.Immutable;
using System.Text.Json;
using LazyForza.Domain;
using LazyForza.Update;

namespace LazyForza.App;

internal sealed record WhatsNewStartupState(string HighestVersion, string PendingVersion, ImmutableHashSet<string> ShownIds,
    string HistoryStartVersion)
{
    private static readonly UpdateSemanticVersion FullHistoryUpgradeVersion = UpdateSemanticVersion.Parse("1.6.1");

    internal const string HighestVersionKey = "whatsNew.highestVersion";
    internal const string PendingVersionKey = "whatsNew.pendingVersion";
    internal const string AutoShowKey = "whatsNew.autoShow";
    internal const string ShownIdsKey = "whatsNew.shownIds";
    internal const string HistoryStartVersionKey = "whatsNew.historyStartVersion";

    internal static WhatsNewStartupState Restore(string? highest, string? pending, string? shownIds, string? historyStartVersion = null)
    {
        highest ??= "";
        pending ??= "";
        historyStartVersion ??= "";
        if (shownIds is null)
            return new(highest, pending, pending.Length == 0
                ? WhatsNewCatalog.LegacyShownIds(highest).ToImmutableHashSet(StringComparer.Ordinal)
                : ImmutableHashSet<string>.Empty, historyStartVersion);
        try
        {
            return new(highest, pending, (JsonSerializer.Deserialize<string[]>(shownIds) ?? [])
                .Where(id => !string.IsNullOrWhiteSpace(id)).ToImmutableHashSet(StringComparer.Ordinal), historyStartVersion);
        }
        catch (JsonException)
        {
            return new(highest, pending, ImmutableHashSet<string>.Empty, historyStartVersion);
        }
    }

    internal WhatsNewStartupState Observe(UpdateSemanticVersion current, bool existingInstallation)
    {
        var hasHighest = UpdateSemanticVersion.TryParse(HighestVersion, out var highest);
        if (!hasHighest && !existingInstallation)
            return this with { HighestVersion = current.Value, PendingVersion = "", HistoryStartVersion = current.Value };
        var comparison = current.CompareTo(hasHighest ? highest : null);
        if (comparison < 0) return this;
        if (comparison == 0)
            return IsPending(current) && !HasUnshownHighlights(current) ? this with { PendingVersion = "" } : this;

        // Older installations may predate the version marker. Give them the same one-time history.
        var fullHistory = current.CompareTo(FullHistoryUpgradeVersion) >= 0 &&
            (!hasHighest || highest.CompareTo(FullHistoryUpgradeVersion) < 0);
        var next = fullHistory ? this with { HistoryStartVersion = "", ShownIds = ImmutableHashSet<string>.Empty } : this;
        return next with { HighestVersion = current.Value, PendingVersion = next.HasUnshownHighlights(current) ? current.Value : "" };
    }

    internal IReadOnlyList<WhatsNewPage> Pages(UpdateSemanticVersion current, SeasonalFinishHudSettings notifications, bool unseenOnly = false) =>
        WhatsNewCatalog.PagesThrough(current, notifications, unseenOnly ? ShownIds : null,
            UpdateSemanticVersion.TryParse(HistoryStartVersion, out var first) ? first : null);

    private bool HasUnshownHighlights(UpdateSemanticVersion current) => Pages(current, new(), unseenOnly: true).Count > 0;

    internal bool IsPending(UpdateSemanticVersion current) =>
        current.Value == HighestVersion && current.Value == PendingVersion;

    internal WhatsNewStartupState RecordShown(UpdateSemanticVersion current, IReadOnlySet<string> shown)
    {
        if (shown.Count == 0) return this;
        return this with { ShownIds = ShownIds.Union(shown), PendingVersion = IsPending(current) ? "" : PendingVersion };
    }
}
