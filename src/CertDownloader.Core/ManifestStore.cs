using System.Text.Json;

namespace CertDownloader.Core;

public sealed class ManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Loads the manifest at <paramref name="path"/>; a missing file yields an empty manifest.</summary>
    public Manifest Load(string path, string provider = "")
    {
        if (!File.Exists(path))
        {
            return Manifest.Empty(provider);
        }

        using var stream = File.OpenRead(path);
        var data = JsonSerializer.Deserialize<ManifestData>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Manifest file '{path}' is empty or invalid.");
        return new Manifest(data.Provider ?? provider, data.Entries ?? new List<ManifestEntry>());
    }

    /// <summary>Writes the manifest atomically: temp file in the same directory, then move.</summary>
    public void Save(string path, Manifest manifest)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(directory, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new ManifestData(manifest.Provider, manifest.Entries.ToList()), JsonOptions);
                stream.Flush(true);
            }
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
            throw;
        }
    }

    private sealed record ManifestData(string? Provider, List<ManifestEntry>? Entries);
}
