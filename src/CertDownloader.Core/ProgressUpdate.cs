namespace CertDownloader.Core;

public enum ProgressPhase
{
    List,
    Download
}

/// <summary>
/// A progress notification. For List, Completed is pages read and Message is the running
/// certification count. For Download, Completed is finished certifications and Message is
/// the title of the certification in progress. Total is null when unknown.
/// </summary>
public sealed record ProgressUpdate(
    ProgressPhase Phase,
    int Completed,
    int? Total,
    string? Message);
