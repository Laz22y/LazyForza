namespace LazyForza.Domain;

/// <summary>Local library partitions. FH6 Data Out does not supply a world identifier.</summary>
public static class TrackWorld
{
    public const string Japan = "fh6-japan";
    public const string Dlc1 = "fh6-dlc1";
    public const string Dlc2 = "fh6-dlc2";
    public const string JapanCoordinateRevision = "fh6-japan-20261110";

    public static string CoordinateRevision(string id) =>
        Require(id) == Japan ? JapanCoordinateRevision : $"{id}-raw-v1";

    public static bool IsKnown(string? id) => id is Japan or Dlc1 or Dlc2;

    public static string Require(string id) => IsKnown(id) ? id :
        throw new ArgumentException("Unknown track world.", nameof(id));

    public static string Key(string key, string id) => Require(id) == Japan ? key : $"{key}.{id}";
}
