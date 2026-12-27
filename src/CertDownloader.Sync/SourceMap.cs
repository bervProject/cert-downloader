namespace CertDownloader.Sync;

/// <summary>Maps a provider name to the Source label stored in Back4App.</summary>
public static class SourceMap
{
    private static readonly IReadOnlyDictionary<string, string> Sources =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["microsoft"] = "Azure" };

    /// <summary>Returns the mapped Source, or the input unchanged when no mapping exists. Idempotent.</summary>
    public static string For(string provider) => Sources.TryGetValue(provider, out var source) ? source : provider;
}
