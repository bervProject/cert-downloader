namespace CertDownloader.Core;

/// <summary>Validates PDF content by its leading signature.</summary>
public static class PdfValidator
{
    private static ReadOnlySpan<byte> Signature => "%PDF-"u8;

    /// <summary>True iff the content begins with the bytes <c>%PDF-</c>.</summary>
    public static bool IsPdf(ReadOnlySpan<byte> content) => content.StartsWith(Signature);

    /// <summary>True iff the file exists and begins with <c>%PDF-</c>.</summary>
    public static bool IsPdf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> header = stackalloc byte[5];
            var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            return IsPdf(header[..read]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
