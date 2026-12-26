using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class FileNameSanitizerProperties
{
    private static readonly string[] Reserved =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Mixes arbitrary text with the inputs most likely to break sanitizing.
    private static Arbitrary<string> Titles()
    {
        var special = Gen.Elements(
            "con", "NUL.txt", "Com1 ", "lpt9.", "...", "   ", "", ". .", "a/b\\c:d*e?f\"g<h>i|j",
            "tab\there\r\n", new string('x', 250), new string('.', 150), "name" + new string(' ', 120));
        var arbitrary = Gen.OneOf(
            ArbMap.Default.GeneratorFor<string>(),
            special,
            Gen.Elements(Reserved).Select(r => r + " "),
            Gen.Elements(Reserved).Select(r => r + ".pdf"));
        return Arb.From(arbitrary);
    }

    // Feature: cert-downloader, Property 1: Sanitized names are filesystem-safe
    // **Validates: Requirements 4.1**
    [Property(MaxTest = 200)]
    public Property SanitizedNamesAreFilesystemSafe()
    {
        return Prop.ForAll(Titles(), title =>
        {
            var name = FileNameSanitizer.Sanitize(title);
            var dot = name.IndexOf('.');
            var stem = (dot >= 0 ? name[..dot] : name).TrimEnd(' ');

            return (!string.IsNullOrEmpty(name)).Label("non-empty")
                .And((name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0).Label("no invalid chars"))
                .And((name.Length <= 100).Label("max 100 chars"))
                .And((!name.EndsWith(' ') && !name.EndsWith('.')).Label("no trailing space/dot"))
                .And((!Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)).Label("not reserved"));
        });
    }
}
