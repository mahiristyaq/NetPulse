namespace NetPulse.Core.Models;

public sealed class ReleaseNotesInfo
{
    public string Summary { get; set; } = string.Empty;
    public List<string> NewFeatures { get; set; } = [];
    public List<string> Improvements { get; set; } = [];
    public List<string> BugFixes { get; set; } = [];
}

public sealed class ReleaseHistoryEntry
{
    public string Version { get; set; } = string.Empty;
    public string ReleaseDate { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
}

public sealed class UpdateManifest
{
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseDate { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public ReleaseNotesInfo ReleaseNotes { get; set; } = new();
    public List<ReleaseHistoryEntry> ReleaseHistory { get; set; } = [];
}

public enum UpdateCheckStatus
{
    UpToDate = 0,
    UpdateAvailable = 1,
    SkippedOrCached = 2,
    Error = 3
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string InstalledVersion,
    UpdateManifest? Manifest,
    string Message);
