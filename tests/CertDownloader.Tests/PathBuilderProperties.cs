using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

// Small alphabets force collisions: identical titles, ids that sanitize equally
// (e.g. "a/b" and "a:b"), and ids that differ only by case.
public sealed record CertInputs((string Title, string Id)[] Items, string Provider);

public static class PathBuilderGenerators
{
    private static readonly string[] TitleParts =
        { "AZ-900", "az-900", "a/b", "a:b", "a?b", "CON", "con", "", " ", "...", "x" };

    private static readonly string[] IdParts =
        { "a/b", "a:b", "a?b", "A", "a", "B", "b", "", " ", ".", "..", "CON", "x" };

    private static Gen<string> Join(string[] parts) =>
        Gen.Elements(parts).ArrayOf().Select(a => string.Concat(a.Take(4)));

    public static Arbitrary<CertInputs> CertInputsArb() =>
        Gen.Zip(Join(TitleParts), Join(IdParts)).ArrayOf()
            .SelectMany(items => Gen.Elements("microsoft", "aws", "a/b")
                .Select(p => new CertInputs(items, p)))
            .ToArbitrary();
}

public class PathBuilderProperties
{
    // Feature: cert-downloader, Property 2: Distinct certifications get distinct paths
    // **Validates: Requirements 4.2**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(PathBuilderGenerators) })]
    public bool DistinctIds_YieldPairwiseDistinctPaths(CertInputs input)
    {
        var certs = input.Items
            .GroupBy(i => i.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .Select(i => new Certification(i.Id, i.Title, null, null))
            .ToList();

        var paths = certs.Select(c => PathBuilder.RelativePdfPath(input.Provider, c)).ToList();

        // Case-insensitive comparison: Windows file systems treat case variants as one path.
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == paths.Count;
    }

    [Fact]
    public void IdenticalTitles_AndEquallySanitizedIds_GetDistinctPaths()
    {
        var a = PathBuilder.RelativePdfPath("microsoft", new Certification("a/b", "Same", null, null));
        var b = PathBuilder.RelativePdfPath("microsoft", new Certification("a:b", "Same", null, null));
        var c = PathBuilder.RelativePdfPath("microsoft", new Certification("A/B", "Same", null, null));

        Assert.Equal(3, new[] { a, b, c }.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
