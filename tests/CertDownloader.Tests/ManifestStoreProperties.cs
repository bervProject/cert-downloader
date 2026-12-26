using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public static class ManifestGenerators
{
    // Elements are whole strings so surrogate pairs (emoji) are never split.
    private static readonly string[] Alphabet =
        ["a", "b", "c", "X", "Y", "Z", "0", "1", "9", " ", "-", "_", ".", ",", ":", ";", "/", "\\", "\"", "'",
         "<", ">", "&", "{", "}", "[", "]", "%", "#", "é", "ü", "ß", "漢", "字", "😀", "\t", "\n"];

    private static Gen<string> Text(int maxLen) =>
        Gen.Choose(0, maxLen).SelectMany(n =>
            Gen.ArrayOf(Gen.Elements(Alphabet), n).Select(parts => string.Concat(parts)));

    private static Gen<string> Hex() =>
        Gen.ArrayOf(Gen.Elements("0123456789abcdef".ToCharArray()), 64).Select(c => new string(c));

    private static Gen<DateTimeOffset> Date() =>
        Gen.Choose(0, 1_000_000_000).SelectMany(secs =>
            Gen.Choose(-14 * 60, 14 * 60).Select(offMin =>
                new DateTimeOffset(new DateTime(2000, 1, 1).AddSeconds(secs).Ticks, TimeSpan.FromMinutes(offMin))));

    private static Gen<ManifestEntry> Entry() =>
        from id in Text(20)
        from title in Text(40)
        from path in Text(40)
        from sha in Hex()
        from hasLink in Gen.Elements(true, false)
        from link in Text(40)
        from at in Date()
        select new ManifestEntry(id, title, path, sha, hasLink ? link : null, at);

    public static Arbitrary<Manifest> Manifests() =>
        (from provider in Text(15)
         from n in Gen.Choose(0, 8)
         from entries in Gen.ArrayOf(Entry(), n)
         select new Manifest(provider, entries)).ToArbitrary();
}

public class ManifestStoreProperties
{
    // Feature: cert-downloader, Property 3: Manifest round trip
    // **Validates: Requirements 5.1**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ManifestGenerators) })]
    public bool SaveThenLoadYieldsEqualManifest(Manifest manifest)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "sub", "manifest.json");
            var store = new ManifestStore();
            store.Save(path, manifest);
            var loaded = store.Load(path);
            return manifest.Equals(loaded);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
