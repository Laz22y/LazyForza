using LazyForza.Domain;

namespace LazyForza.Overlay;

public sealed record TelemetryHudThemeDefinition(string Id, string Name);

public static class TelemetryHudThemes
{
    public static IReadOnlyList<TelemetryHudThemeDefinition> Definitions { get; } = Array.AsReadOnly(
        new[] { new TelemetryHudThemeDefinition(TelemetryHudThemeIds.Classic, "经典"), new(TelemetryHudThemeIds.Formula, "FORMULA") });
}
