using CertDownloader.Core;
using System.Globalization;
namespace CertDownloader.Cli;

internal static class ProgressFormatter
{
    /// <summary>Whole-number percentage clamped to 0..100, or null when the total is null or not positive.</summary>
    public static int? Percentage(int completed, int? total)
    {
        if (total is not > 0) return null;
        long value = (long)completed * 100 / total.Value;
        return (int)Math.Clamp(value, 0L, 100L);
    }

    public static string Format(ProgressUpdate update)
    {
        var pct = Percentage(update.Completed, update.Total);
        var badge = pct is { } p ? string.Create(CultureInfo.InvariantCulture, $"[{p,3}%] ") : "";

        if (update.Phase == ProgressPhase.Download)
        {
            var count = update.Total is > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{update.Completed}/{update.Total}")
                : update.Completed.ToString(CultureInfo.InvariantCulture);
            var line = $"Downloading {badge}{count}";
            return string.IsNullOrEmpty(update.Message) ? line : $"{line}  {update.Message}";
        }

        var page = pct is null
            ? string.Create(CultureInfo.InvariantCulture, $"page {update.Completed}")
            : string.Create(CultureInfo.InvariantCulture, $"page {update.Completed}/{update.Total}");
        var listLine = $"Listing {badge}{page}";
        return string.IsNullOrEmpty(update.Message) ? listLine : $"{listLine}, {update.Message}";
    }
}
