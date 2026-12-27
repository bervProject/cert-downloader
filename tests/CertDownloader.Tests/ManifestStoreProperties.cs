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

    public static Gen<DateOnly?> OptionalDate() =>
        Gen.Frequency(
            (1, Gen.Constant<DateOnly?>(null)),
            (4, Gen.Choose(0, DateOnly.MaxValue.DayNumber).Select(d => (DateOnly?)DateOnly.FromDayNumber(d))));

    private static Gen<ManifestEntry> Entry() =>
        from id in Text(20)
        from title in Text(40)
        from path in Text(40)
        from sha in Hex()
        from hasLink in Gen.Elements(true, false)
        from link in Text(40)
        from at in Date()
        from start in OptionalDate()
        from expiry in OptionalDate()
        select new ManifestEntry(id, title, path, sha, hasLink ? link : null, at, start, expiry);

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
    public bool SaveThenLoadYieldsEqualManifest(Manifest manifest) => RoundTrips(manifest);

    // Feature: certification-validity-dates, Property 1: Manifest save and load round trip preserves dates
    // **Validates: Requirements 1.8, 1.9**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ManifestGenerators) })]
    public bool SaveThenLoadPreservesStartAndExpirationDates(Manifest manifest) =>
        RoundTrips(manifest);

    // Feature: certification-validity-dates, Property 2: Serialized dates have a fixed shape
    // **Validates: Requirements 1.3, 1.4, 1.5, 1.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ManifestGenerators) })]
    public bool SerializedDatesHaveFixedShape(Manifest manifest)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "manifest.json");
            new ManifestStore().Save(path, manifest);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var entries = doc.RootElement.GetProperty("Entries");
            if (entries.GetArrayLength() != manifest.Entries.Count)
            {
                return false;
            }

            var i = 0;
            foreach (var json in entries.EnumerateArray())
            {
                var e = manifest.Entries[i++];
                if (!ShapeMatches(json, "StartDate", e.StartDate) || !ShapeMatches(json, "ExpirationDate", e.ExpirationDate))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static bool ShapeMatches(System.Text.Json.JsonElement entry, string name, DateOnly? expected)
    {
        if (!entry.TryGetProperty(name, out var value))
        {
            return false;
        }

        return expected is null
            ? value.ValueKind == System.Text.Json.JsonValueKind.Null
            : value.ValueKind == System.Text.Json.JsonValueKind.String
              && value.GetString() == expected.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool RoundTrips(Manifest manifest)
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
