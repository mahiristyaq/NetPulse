using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Core.Services;

public interface IUpdateService : IDisposable
{
    string InstalledVersion { get; }
    UpdateCheckResult? LastResult { get; }
    event EventHandler<UpdateCheckResult>? UpdateAvailable;

    Task<UpdateCheckResult> CheckForUpdatesAsync(bool force = false, CancellationToken cancellationToken = default);
    bool IsValidDownloadUrl(string? url);
}

public sealed class UpdateService : IUpdateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TimeSpan MinimumAutoCheckInterval = TimeSpan.FromHours(6);

    private readonly HttpClient _http;
    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;
    private string? _cachedETag;
    private UpdateManifest? _cachedManifest;
    private DateTimeOffset _lastCheckUtc = DateTimeOffset.MinValue;

    public string InstalledVersion { get; }
    public UpdateCheckResult? LastResult { get; private set; }
    public event EventHandler<UpdateCheckResult>? UpdateAvailable;

    public UpdateService(
        ISettingsService settingsService,
        IAppLogger logger,
        string installedVersion = "1.0.0",
        HttpMessageHandler? handler = null)
    {
        _settingsService = settingsService;
        _logger = logger;
        InstalledVersion = installedVersion;

        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"NetPulse/{installedVersion}");
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.Current;
        var now = DateTimeOffset.UtcNow;

        if (!force && !settings.AutoCheckForUpdates)
        {
            return new UpdateCheckResult(UpdateCheckStatus.SkippedOrCached, InstalledVersion, _cachedManifest, "Automatic update checks are disabled.");
        }

        if (!force && _lastCheckUtc != DateTimeOffset.MinValue && (now - _lastCheckUtc) < MinimumAutoCheckInterval)
        {
            return LastResult ?? new UpdateCheckResult(UpdateCheckStatus.SkippedOrCached, InstalledVersion, _cachedManifest, "Using cached update check.");
        }

        var manifestUrl = settings.UpdateManifestUrl;
        if (!IsValidManifestUrl(manifestUrl))
        {
            var invalid = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, null, "Invalid update manifest URL.");
            LastResult = invalid;
            return invalid;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
            if (!string.IsNullOrWhiteSpace(_cachedETag))
            {
                request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(_cachedETag));
            }

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            _lastCheckUtc = now;

            if (response.StatusCode == HttpStatusCode.NotModified && _cachedManifest is not null)
            {
                return EvaluateManifest(_cachedManifest);
            }

            if (response.StatusCode == (HttpStatusCode)429 || response.StatusCode == HttpStatusCode.Forbidden)
            {
                _logger.Warn($"Update check rate-limited by server ({(int)response.StatusCode}).");
                var rateLimited = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, _cachedManifest, "Update server rate limit reached. Try again later.");
                LastResult = rateLimited;
                return rateLimited;
            }

            if (!response.IsSuccessStatusCode)
            {
                var err = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, _cachedManifest, $"Update server returned {(int)response.StatusCode}.");
                LastResult = err;
                return err;
            }

            if (response.Headers.ETag is not null)
            {
                _cachedETag = response.Headers.ETag.Tag;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions);
            if (manifest is null || !Version.TryParse(NormalizeVersion(manifest.LatestVersion), out _))
            {
                var invalidManifest = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, null, "Received invalid version manifest.");
                LastResult = invalidManifest;
                return invalidManifest;
            }

            if (!IsValidDownloadUrl(manifest.DownloadUrl))
            {
                var badUrl = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, null, "Update manifest contains an unverified download URL.");
                LastResult = badUrl;
                return badUrl;
            }

            _cachedManifest = manifest;
            var result = EvaluateManifest(manifest);
            LastResult = result;

            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                UpdateAvailable?.Invoke(this, result);
            }

            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.Warn($"Update check failed gracefully: {ex.Message}");
            var errResult = new UpdateCheckResult(UpdateCheckStatus.Error, InstalledVersion, _cachedManifest, "Unable to reach update server.");
            LastResult = errResult;
            return errResult;
        }
    }

    private UpdateCheckResult EvaluateManifest(UpdateManifest manifest)
    {
        if (Version.TryParse(NormalizeVersion(manifest.LatestVersion), out var latest) &&
            Version.TryParse(NormalizeVersion(InstalledVersion), out var installed) &&
            latest > installed)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                InstalledVersion,
                manifest,
                $"Version {manifest.LatestVersion} is available (installed: {InstalledVersion}).");
        }

        return new UpdateCheckResult(
            UpdateCheckStatus.UpToDate,
            InstalledVersion,
            manifest,
            $"You are up to date (v{InstalledVersion}).");
    }

    public bool IsValidDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidManifestUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps;
    }

    private static string NormalizeVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return "0.0.0";
        return v.Trim().TrimStart('v', 'V');
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
