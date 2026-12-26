namespace CertDownloader.Core;

public sealed class ProviderRegistry
{
    private readonly Dictionary<string, ICertificationProvider> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    public ProviderRegistry(IEnumerable<ICertificationProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach (var provider in providers)
        {
            if (!_providers.TryAdd(provider.Name, provider))
                throw new ArgumentException($"Duplicate provider name '{provider.Name}'.", nameof(providers));
        }
    }

    public IReadOnlyList<string> Names =>
        _providers.Values.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <exception cref="UnknownProviderException">No provider is registered under <paramref name="name"/>.</exception>
    public ICertificationProvider Get(string name)
    {
        if (name is not null && _providers.TryGetValue(name, out var provider))
            return provider;
        throw new UnknownProviderException(name ?? string.Empty, Names);
    }
}
