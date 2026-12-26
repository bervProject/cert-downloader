namespace CertDownloader.Core;

/// <summary>Optional provider capability: open the site headed with an inspector to capture selectors.</summary>
public interface IExplorableProvider
{
    Task ExploreAsync(CancellationToken ct);
}
