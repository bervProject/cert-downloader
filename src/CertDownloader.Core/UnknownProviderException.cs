namespace CertDownloader.Core;

public sealed class UnknownProviderException : Exception
{
    public UnknownProviderException(string requestedName, IEnumerable<string> registeredProviders)
        : this(requestedName, registeredProviders.ToList())
    {
    }

    private UnknownProviderException(string requestedName, List<string> registered)
        : base(BuildMessage(requestedName, registered))
    {
        RequestedName = requestedName;
        RegisteredProviders = registered.AsReadOnly();
    }

    public string RequestedName { get; }

    public IReadOnlyList<string> RegisteredProviders { get; }

    private static string BuildMessage(string requested, List<string> registered)
    {
        var known = registered.Count > 0 ? string.Join(", ", registered) : "(none)";
        return $"Unknown provider '{requested}'. Registered providers: {known}.";
    }
}
