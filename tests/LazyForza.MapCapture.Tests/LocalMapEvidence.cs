namespace LazyForza.MapCapture.Tests;

internal static class LocalMapEvidence
{
    public static string PathFor(params string[] parts)
    {
        var configured = Environment.GetEnvironmentVariable("LAZYFORZA_MAP_TEST_EVIDENCE");
        if (!string.IsNullOrWhiteSpace(configured)) return Path.Combine([Path.GetFullPath(configured), .. parts]);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) directory = directory.Parent;
        return Path.Combine([directory?.FullName ?? AppContext.BaseDirectory, "artifacts", .. parts]);
    }
}
