using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

// Feature: cert-downloader, Property 7: PDF validation by signature
public class PdfValidatorProperties
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("%PDF-");

    private static bool ReferenceStartsWith(byte[] bytes) =>
        bytes.Length >= Signature.Length && bytes.AsSpan(0, Signature.Length).SequenceEqual(Signature);

    /// <summary>**Validates: Requirements 6.3** - arbitrary bytes.</summary>
    [Property(MaxTest = 200)]
    public bool IsPdf_MatchesSignaturePrefix_ForArbitraryBytes(byte[] bytes)
    {
        bytes ??= [];
        return PdfValidator.IsPdf(bytes) == ReferenceStartsWith(bytes);
    }

    /// <summary>**Validates: Requirements 6.3** - signature followed by any bytes is a PDF.</summary>
    [Property(MaxTest = 200)]
    public bool IsPdf_True_WhenSignaturePrepended(byte[] tail)
    {
        tail ??= [];
        return PdfValidator.IsPdf([.. Signature, .. tail]);
    }

    /// <summary>**Validates: Requirements 6.3** - a corrupted signature byte is rejected.</summary>
    [Property(MaxTest = 200)]
    public bool IsPdf_False_WhenSignatureCorrupted(byte[] tail, NonNegativeInt index, byte replacement)
    {
        tail ??= [];
        var i = index.Get % Signature.Length;
        if (replacement == Signature[i]) return true;
        var bytes = new byte[Signature.Length + tail.Length];
        Signature.CopyTo(bytes, 0);
        tail.CopyTo(bytes, Signature.Length);
        bytes[i] = replacement;
        return !PdfValidator.IsPdf(bytes);
    }

    /// <summary>**Validates: Requirements 6.3** - proper prefixes shorter than the signature are rejected.</summary>
    [Property(MaxTest = 100)]
    public bool IsPdf_False_ForTruncatedSignature(NonNegativeInt length)
    {
        var n = length.Get % Signature.Length;
        return !PdfValidator.IsPdf(Signature.AsSpan(0, n));
    }
}
