namespace CertDownloader.Core;

public static class FileNameSanitizer
{
    public const int MaxLength = 100;
    private const string Fallback = "certification";

    private static readonly HashSet<char> InvalidChars = BuildInvalidChars();

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Sanitize(string title)
    {
        var chars = (title ?? string.Empty)
            .Select(c => InvalidChars.Contains(c) || char.IsControl(c) ? '_' : c)
            .ToArray();

        var name = Finish(new string(chars));
        if (name.Length == 0)
        {
            name = Fallback;
        }

        // Windows treats "CON" and "CON.txt" alike, so check the part before the first dot.
        var dot = name.IndexOf('.');
        var stem = (dot >= 0 ? name[..dot] : name).TrimEnd(' ');
        if (ReservedNames.Contains(stem))
        {
            name = Finish("_" + name);
        }

        return name;
    }

    // Trims, truncates to MaxLength, and removes trailing spaces/dots.
    private static string Finish(string value)
    {
        value = value.Trim();
        if (value.Length > MaxLength)
        {
            var length = MaxLength;
            if (char.IsHighSurrogate(value[length - 1]))
            {
                length--;
            }
            value = value[..length];
        }
        return value.TrimEnd(' ', '.');
    }

    private static HashSet<char> BuildInvalidChars()
    {
        var set = new HashSet<char>(Path.GetInvalidFileNameChars());
        foreach (var c in "<>:\"/\\|?*")
        {
            set.Add(c);
        }
        return set;
    }
}
