using System.Net;
using System.Net.Http.Headers;
using NetPulse.Core.Models;
using NetPulse.Core.Services;
using NetPulse.Core.Utilities;

namespace NetPulse.Tests;

public sealed class UpdateServiceTests : IDisposable
{
    private sealed class NullLogger : IAppLogger
    {
        public bool Enabled { get; set; } = true;
        public string LogDirectory => Path.GetTempPath();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? ex = null) { }
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } =
            _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(Responder(request));
        }
    }

    private readonly string _tempDir;
    private readonly SettingsService _settingsService;

    public UpdateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NetPulseUpdateTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsService = new SettingsService(_tempDir, isPortableMode: true, new NullLogger());
        _settingsService.Load();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task CheckForUpdates_DetectsNewerVersionAndRaisesEvent()
    {
        var handler = new StubHttpHandler
        {
            Responder = _ =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {
                          "currentVersion": "1.1.0",
                          "latestVersion": "1.1.0",
                          "releaseDate": "2026-12-01",
                          "downloadUrl": "https://github.com/mahir-istyaq-raihan/NetPulse/releases/latest",
                          "releaseNotes": {
                            "summary": "Performance update",
                            "newFeatures": ["Auto update check"],
                            "improvements": [],
                            "bugFixes": []
                          }
                        }
                        """)
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"v1.1.0\"");
                return resp;
            }
        };

        using var service = new UpdateService(_settingsService, new NullLogger(), "1.0.0", handler);
        UpdateCheckResult? eventResult = null;
        service.UpdateAvailable += (_, r) => eventResult = r;

        var result = await service.CheckForUpdatesAsync(force: true);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.NotNull(eventResult);
        Assert.Equal("1.1.0", result.Manifest!.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdates_RejectsUnverifiedDownloadUrl()
    {
        var handler = new StubHttpHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "latestVersion": "2.0.0",
                      "downloadUrl": "http://evil.example.com/malware.exe"
                    }
                    """)
            }
        };

        using var service = new UpdateService(_settingsService, new NullLogger(), "1.0.0", handler);
        var result = await service.CheckForUpdatesAsync(force: true);

        Assert.Equal(UpdateCheckStatus.Error, result.Status);
    }

    [Fact]
    public async Task CheckForUpdates_HandlesServerUnavailableGracefully()
    {
        var handler = new StubHttpHandler
        {
            Responder = _ => throw new HttpRequestException("Network down")
        };

        using var service = new UpdateService(_settingsService, new NullLogger(), "1.0.0", handler);
        var result = await service.CheckForUpdatesAsync(force: true);

        Assert.Equal(UpdateCheckStatus.Error, result.Status);
        Assert.Null(result.Manifest);
    }

    [Fact]
    public async Task CheckForUpdates_RespectsCooldownCacheOnAutoCheck()
    {
        var handler = new StubHttpHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {
                      "latestVersion": "1.0.0",
                      "downloadUrl": "https://github.com/mahir-istyaq-raihan/NetPulse/releases/latest"
                    }
                    """)
            }
        };

        using var service = new UpdateService(_settingsService, new NullLogger(), "1.0.0", handler);
        var r1 = await service.CheckForUpdatesAsync(force: false);
        var r2 = await service.CheckForUpdatesAsync(force: false);

        Assert.Equal(UpdateCheckStatus.UpToDate, r1.Status);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(UpdateCheckStatus.UpToDate, r2.Status);
    }
}
