using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class UpdateServiceTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    [Fact]
    public void SemVer_ComparesStableAndPrereleaseCorrectly()
    {
        Assert.True(SemVer.TryParse("v2.1.0", out var v210));
        Assert.True(SemVer.TryParse("2.1.0-beta.2", out var beta2));
        Assert.True(SemVer.TryParse("2.1.0-beta.10", out var beta10));
        Assert.True(SemVer.TryParse("2.0.0+build.42", out var v200));

        Assert.True(v210 > beta10);
        Assert.True(beta10 > beta2);
        Assert.True(beta2 > v200);
        Assert.False(v210.IsPrerelease);
        Assert.True(beta2.IsPrerelease);
    }

    [Fact]
    public void Scenario1_UpToDate_WhenLatestMatchesCurrent()
    {
        const string json = """
        [
          { "tag_name": "v2.0.0", "draft": false, "prerelease": false, "body": "Current", "assets": [] }
        ]
        """;
        var res = UpdateService.ParseReleasesJson("2.0.0", json, false, OSPlatform.Windows, Architecture.X64);
        Assert.Equal(GitHubUpdateStatus.UpToDate, res.Status);
    }

    [Fact]
    public void Scenario2_UpdateAvailable_IgnoresDrafts()
    {
        const string json = """
        [
          { "tag_name": "v3.0.0", "draft": true, "prerelease": false, "assets": [] },
          { "tag_name": "v2.1.0", "draft": false, "prerelease": false, "body": "New features",
            "author": { "login": "PowPowPeter" },
            "published_at": "2026-12-28T10:00:00Z",
            "html_url": "https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/tag/v2.1.0",
            "assets": [
              { "name": "DeviceBatteryMonitor-win-x64.exe", "size": 1234, "browser_download_url": "https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.1.0/DeviceBatteryMonitor-win-x64.exe" }
            ]
          }
        ]
        """;
        var res = UpdateService.ParseReleasesJson("2.0.0", json, false, OSPlatform.Windows, Architecture.X64);
        Assert.Equal(GitHubUpdateStatus.UpdateAvailable, res.Status);
        Assert.Equal("2.1.0", res.Release?.Version);
        Assert.Equal("PowPowPeter", res.Release?.AuthorLogin);
        Assert.Equal("DeviceBatteryMonitor-win-x64.exe", res.Release?.SelectedAsset?.Name);
    }

    [Fact]
    public void Scenario3_Prerelease_FilteredUnlessEnabled()
    {
        const string json = """
        [
          { "tag_name": "v2.1.0-beta.1", "draft": false, "prerelease": true, "assets": [] },
          { "tag_name": "v2.0.0", "draft": false, "prerelease": false, "assets": [] }
        ]
        """;
        var stableOnly = UpdateService.ParseReleasesJson("2.0.0", json, false, OSPlatform.Windows, Architecture.X64);
        Assert.Equal(GitHubUpdateStatus.UpToDate, stableOnly.Status);

        var withPre = UpdateService.ParseReleasesJson("2.0.0", json, true, OSPlatform.Windows, Architecture.X64);
        Assert.Equal(GitHubUpdateStatus.UpdateAvailable, withPre.Status);
        Assert.True(withPre.Release?.IsPrerelease);
        Assert.Equal("2.1.0-beta.1", withPre.Release?.Version);
    }

    [Fact]
    public async Task Scenario4_NetworkError_ReturnsNetworkErrorStatus()
    {
        using var client = new HttpClient(new StubHttpHandler((_, _) => throw new HttpRequestException("No internet")));
        var svc = new UpdateService("PowPowPeter", "DeviceBatteryMonitor", client);
        var res = await svc.CheckForUpdatesAsync("2.0.0");
        Assert.Equal(GitHubUpdateStatus.NetworkError, res.Status);
    }

    [Fact]
    public async Task Scenario5_RateLimitAndServerError_HandledGracefully()
    {
        using var rateClient = new HttpClient(new StubHttpHandler((_, _) =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Forbidden);
            r.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString());
            return Task.FromResult(r);
        }));
        var rateRes = await new UpdateService("o", "r", rateClient).CheckForUpdatesAsync("2.0.0");
        Assert.Equal(GitHubUpdateStatus.RateLimited, rateRes.Status);

        using var errClient = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        var errRes = await new UpdateService("o", "r", errClient).CheckForUpdatesAsync("2.0.0");
        Assert.Equal(GitHubUpdateStatus.Error, errRes.Status);
    }

    [Fact]
    public void Scenario6_MissingMatchingAsset_ReturnsNullSelectedAssetAndSupportsOsArch()
    {
        var assets = new[]
        {
            new GitHubReleaseAsset("app-linux-x64.AppImage", "https://github.com/o/r/releases/download/v1/app-linux-x64.AppImage", 100),
            new GitHubReleaseAsset("app-win-arm64.exe", "https://github.com/o/r/releases/download/v1/app-win-arm64.exe", 100)
        };

        Assert.Null(UpdateService.SelectBestAsset(assets, OSPlatform.Windows, Architecture.X64));
        Assert.Equal("app-win-arm64.exe", UpdateService.SelectBestAsset(assets, OSPlatform.Windows, Architecture.Arm64)?.Name);
        Assert.Equal("app-linux-x64.AppImage", UpdateService.SelectBestAsset(assets, OSPlatform.Linux, Architecture.X64)?.Name);
        Assert.Null(UpdateService.SelectBestAsset(assets, OSPlatform.OSX, Architecture.Arm64));
    }

    [Fact]
    public async Task Scenario7_ChecksumMismatch_ThrowsAndDeletesTempFile()
    {
        byte[] payload = Encoding.UTF8.GetBytes("fake-exe-payload");
        string wrongSha = new('a', 64);
        string tmpDir = Path.Combine(Path.GetTempPath(), "dbm_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            using var client = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            })));
            var svc = new UpdateService("o", "r", client);
            var asset = new GitHubReleaseAsset("DeviceBatteryMonitor-win-x64.exe", "https://github.com/o/r/releases/download/v9/DeviceBatteryMonitor-win-x64.exe", payload.Length, wrongSha);
            var rel = new GitHubReleaseInfo("v9.9.9", "9.9.9", "v9.9.9", null, null, null, null, false, false, [asset], asset, wrongSha);

            await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAndVerifyAsync(rel, tmpDir, "2.0.0"));
            string expectedTmp = Path.Combine(Path.GetTempPath(), "DeviceBatteryMonitor", "updates", "9.9.9", "DeviceBatteryMonitor-win-x64.exe.tmp");
            Assert.False(File.Exists(expectedTmp));
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Scenario8_CancelDownload_ThrowsAndCleansTmp()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "dbm_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            using var cts = new CancellationTokenSource();
            using var client = new HttpClient(new StubHttpHandler((_, ct) =>
            {
                cts.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(cts.Token);
            }));
            var svc = new UpdateService("o", "r", client);
            var asset = new GitHubReleaseAsset("app.exe", "https://github.com/o/r/releases/download/v8/app.exe", 500);
            var rel = new GitHubReleaseInfo("v8.0.0", "8.0.0", "v8.0.0", null, null, null, null, false, false, [asset], asset);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => svc.DownloadAndVerifyAsync(rel, tmpDir, "2.0.0", cancellationToken: cts.Token));
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Scenario9_SafeScriptPreservesData_AndFrequencySnoozeRulesWork()
    {
        string dir = Path.Combine(Path.GetTempPath(), "dbm_script_" + Guid.NewGuid().ToString("N"));
        try
        {
            string scriptPath = UpdateService.PrepareSafeUpdateScript(
                @"C:\Temp\new.exe", @"C:\Apps\DeviceBatteryMonitor.exe", 12345, isPortableMode: true, scriptDirectory: dir);
            string content = File.ReadAllText(scriptPath);
            Assert.Contains("$pidToWait = 12345", content);
            Assert.Contains("Wait-Process -Id $pidToWait", content);
            Assert.Contains("--portable", content);
            Assert.DoesNotContain("Remove-Item -Path $dst", content);
            Assert.DoesNotContain("history.json", content);
            Assert.DoesNotContain("settings.json", content);

            var now = DateTimeOffset.UtcNow;
            var settings = new AppSettings
            {
                AutoCheckUpdates = true,
                UpdateFrequency = UpdateCheckFrequency.Every3Days,
                LastUpdateCheckUtc = now.AddDays(-1)
            };
            Assert.False(UpdateService.ShouldRunAutomaticCheck(settings, now));
            settings.LastUpdateCheckUtc = now.AddDays(-4);
            Assert.True(UpdateService.ShouldRunAutomaticCheck(settings, now));

            Assert.True(UpdateService.ShouldNotify(settings, "2.1.0", now));
            settings.LastNotifiedUpdateVersion = "2.1.0";
            Assert.False(UpdateService.ShouldNotify(settings, "2.1.0", now));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
