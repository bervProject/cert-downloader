namespace CertDownloader.Core;

/// <summary>
/// Thrown by providers to flag an error as transient, so the orchestrator retries it.
/// </summary>
public sealed class TransientProviderException : Exception
{
    public TransientProviderException()
    {
    }

    public TransientProviderException(string message) : base(message)
    {
    }

    public TransientProviderException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Decides whether a failed download attempt is worth retrying.
/// Transient: <see cref="TransientProviderException"/>, <see cref="TimeoutException"/>,
/// <see cref="HttpRequestException"/>, and <see cref="IOException"/> (except missing file/directory
/// and path-too-long, which cannot succeed on retry). Everything else is permanent.
/// </summary>
public static class TransientErrorClassifier
{
    public static bool IsTransient(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);

        return ex switch
        {
            TransientProviderException => true,
            TimeoutException => true,
            HttpRequestException => true,
            FileNotFoundException => false,
            DirectoryNotFoundException => false,
            PathTooLongException => false,
            IOException => true,
            // HttpClient timeouts surface as TaskCanceledException wrapping a TimeoutException.
            OperationCanceledException => ex.InnerException is TimeoutException,
            _ => false,
        };
    }
}
