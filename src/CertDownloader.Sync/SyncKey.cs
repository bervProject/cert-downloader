namespace CertDownloader.Sync;

public static class SyncKey
{
    /// <summary>Returns "&lt;provider&gt;:&lt;certificationId&gt;".</summary>
    public static string For(string provider, string certificationId) => $"{provider}:{certificationId}";
}
