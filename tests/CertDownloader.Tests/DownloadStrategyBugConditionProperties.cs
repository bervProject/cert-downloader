using CertDownloader.Providers.Microsoft;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>
/// Bug condition exploration for the certificate PDF download.
/// Property 1: a null, empty, or whitespace selector chooses PrintPage.
/// </summary>
public class DownloadStrategyBugConditionProperties
{
    private static readonly char[] WhitespaceChars = [' ', '\t', '\r', '\n', '\u00A0', '\u2003'];

    /// <summary>Null, empty, or whitespace-only selectors.</summary>
    private static Gen<string?> BlankSelectors() =>
        Gen.OneOf(
            Gen.Constant<string?>(null),
            Gen.Constant<string?>(string.Empty),
            Gen.Elements(WhitespaceChars).ArrayOf().Select(cs => (string?)new string(cs)));

    /// <summary>**Validates: Requirements 1.1, 2.1**</summary>
    [Property(MaxTest = 100)]
    public Property BlankSelectorChoosesPrintPage() =>
        Prop.ForAll(
            Arb.From(BlankSelectors()),
            selector => MicrosoftProvider.ChooseStrategy(selector) == DownloadStrategy.PrintPage);

    /// <summary>Selectors with at least one non-whitespace character.</summary>
    private static Gen<string> NonBlankSelectors() =>
        Gen.Elements("abcXYZ019 []=\"'#.>:-_".ToCharArray()).ArrayOf()
            .SelectMany(body => Gen.Elements("abcXYZ019#.-_".ToCharArray())
                .Select(last => new string(body) + last));

    /// <summary>**Validates: Requirements 3.1, 3.2**</summary>
    [Property(MaxTest = 100)]
    public Property NonBlankSelectorChoosesClickDownloadControl() =>
        Prop.ForAll(
            Arb.From(NonBlankSelectors()),
            selector => MicrosoftProvider.ChooseStrategy(selector) == DownloadStrategy.ClickDownloadControl);
}

