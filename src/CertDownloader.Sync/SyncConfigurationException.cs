namespace CertDownloader.Sync;

/// <summary>Thrown when Supabase settings are missing or invalid.</summary>
public sealed class SyncConfigurationException : Exception
{
    public SyncConfigurationException(string message) : base(message)
    {
    }

    public SyncConfigurationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
