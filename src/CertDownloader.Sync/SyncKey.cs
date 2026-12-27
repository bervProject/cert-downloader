using CertDownloader.Core;

namespace CertDownloader.Sync;

public static class SyncKey
{
    /// <summary>Returns "&lt;source&gt;:&lt;sourceCertificationId&gt;", where source is <see cref="SourceMap.For"/> of the provider.</summary>
    public static string For(string provider, string sourceCertificationId) =>
        $"{SourceMap.For(provider)}:{sourceCertificationId}";

    /// <summary>Uses the entry's SourceCertificationId, falling back to its CertificationId when absent.</summary>
    public static string For(string provider, ManifestEntry entry) =>
        For(provider, SourceId(entry));

    public static string SourceId(ManifestEntry entry) =>
        string.IsNullOrWhiteSpace(entry.SourceCertificationId) ? entry.CertificationId : entry.SourceCertificationId;
}
