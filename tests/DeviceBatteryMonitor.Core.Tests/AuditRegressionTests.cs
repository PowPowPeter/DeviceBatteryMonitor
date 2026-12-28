using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class AuditRegressionTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class NullNotificationService : INotificationService
    {
        public void ShowNotification(string title, string message, bool isWarning = false) { }
    }

    private sealed class EmptyProvider : IBatteryProvider
    {
        public string Name => "Empty";
        public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BatteryReading>>([]);
    }

    [Theory]
    [InlineData("http://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe")]
    [InlineData("https://evil.example/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe")]
    [InlineData("https://attacker@github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe")]
    [InlineData("https://github.com:8443/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe")]
    [InlineData("https://github.com/OtherOwner/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe")]
    [InlineData("https://github.com/PowPowPeter/OtherRepo/releases/download/v2.0.0/app.exe")]
    [InlineData("https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/../../evil/app.exe")]
    [InlineData("https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.0.0/app.exe\r\nX-Injected: 1")]
    public void UpdateService_RejectsUntrustedRepoReleaseUrls(string url)
    {
        Assert.False(UpdateService.IsTrustedGitHubHttpsUrl(url, "PowPowPeter", "DeviceBatteryMonitor"));
    }

    [Theory]
    [InlineData("https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.1.0/DeviceBatteryMonitor-win-x64.exe")]
    [InlineData("https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/tag/v2.1.0")]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset-123/file")]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset-123/file")]
    public void UpdateService_AllowsTrustedRepoReleaseUrls(string url)
    {
        Assert.True(UpdateService.IsTrustedGitHubHttpsUrl(url, "PowPowPeter", "DeviceBatteryMonitor"));
    }

    [Theory]
    [InlineData("../evil", "repo")]
    [InlineData("owner", "..")]
    [InlineData("owner/sub", "repo")]
    [InlineData("owner", "repo?per_page=1")]
    [InlineData("owner", "repo#frag")]
    public void UpdateService_RejectsInvalidOwnerOrRepo(string owner, string repo)
    {
        Assert.Throws<ArgumentException>(() => new UpdateService(owner, repo));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../evil.exe")]
    [InlineData(@"foo\bar.exe")]
    [InlineData("app.exe:stream")]
    [InlineData("CON.exe")]
    [InlineData("NUL")]
    [InlineData("COM1.exe")]
    [InlineData("lpt9.msi")]
    [InlineData("app.exe ")]
    [InlineData("app.exe.")]
    [InlineData("app\n.exe")]
    public void UpdateService_RejectsUnsafeFileNames(string fileName)
    {
        Assert.False(UpdateService.IsSafeFileName(fileName));
    }

    [Fact]
    public void UpdateService_ParseReleasesJson_FiltersUntrustedUrlsAndPicksMatchingChecksum()
    {
        const string json = """
        [
          {
            "tag_name": "v2.2.0",
            "draft": false,
            "prerelease": false,
            "html_url": "https://evil.example/fake",
            "assets": [
              {
                "name": "evil.exe",
                "size": 100,
                "browser_download_url": "https://github.com/other/repo/releases/download/v2.2.0/evil.exe"
              },
              {
                "name": "DeviceBatteryMonitor-win-x64.exe",
                "size": 100,
                "digest": "sha256:not-valid-hex",
                "browser_download_url": "https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.2.0/DeviceBatteryMonitor-win-x64.exe"
              },
              {
                "name": "DeviceBatteryMonitor-win-x64.exe.sha256",
                "size": 80,
                "browser_download_url": "https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.2.0/DeviceBatteryMonitor-win-x64.exe.sha256"
              },
              {
                "name": "DeviceBatteryMonitor-linux-x64.AppImage.sha256",
                "size": 80,
                "browser_download_url": "https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/download/v2.2.0/DeviceBatteryMonitor-linux-x64.AppImage.sha256"
              }
            ]
          }
        ]
        """;

        var res = UpdateService.ParseReleasesJson(
            "2.0.0",
            json,
            includePrereleases: false,
            OSPlatform.Windows,
            Architecture.X64,
            "PowPowPeter",
            "DeviceBatteryMonitor");

        Assert.Equal(GitHubUpdateStatus.UpdateAvailable, res.Status);
        Assert.NotNull(res.Release);
        Assert.Null(res.Release!.HtmlUrl);
        Assert.Equal("DeviceBatteryMonitor-win-x64.exe", res.Release.SelectedAsset?.Name);
        Assert.Null(res.Release.SelectedAsset?.Sha256Digest);
        Assert.EndsWith("DeviceBatteryMonitor-win-x64.exe.sha256", res.Release.ChecksumAssetUrl);
    }

    [Fact]
    public async Task UpdateService_DownloadBlocksTraversalUntrustedRedirectAndMalformedChecksum()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "dbm_audit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("test-binary");
            using var okClient = new HttpClient(new StubHttpHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) })));
            var svc = new UpdateService("o", "r", okClient);

            var badVersionAsset = new GitHubReleaseAsset("app.exe", "https://github.com/o/r/releases/download/v1/app.exe", payload.Length);
            var badVersionRel = new GitHubReleaseInfo("v1", "../../escape", "bad", null, null, null, null, false, false, [badVersionAsset], badVersionAsset);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadAndVerifyAsync(badVersionRel, tmpDir, "2.0.0"));

            var badNameAsset = new GitHubReleaseAsset("../evil.exe", "https://github.com/o/r/releases/download/v1/app.exe", payload.Length);
            var badNameRel = new GitHubReleaseInfo("v1.0.0", "1.0.0", "bad", null, null, null, null, false, false, [badNameAsset], badNameAsset);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadAndVerifyAsync(badNameRel, tmpDir, "2.0.0"));

            var badShaRel = new GitHubReleaseInfo("v9.1.0", "9.1.0", "bad", null, null, null, null, false, false, [badVersionAsset], badVersionAsset, ExpectedSha256: "deadbeef");
            await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAndVerifyAsync(badShaRel, tmpDir, "2.0.0"));

            using var redirectClient = new HttpClient(new StubHttpHandler((_, _) =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.Found);
                r.Headers.Location = new Uri("https://evil.example/payload.exe");
                return Task.FromResult(r);
            }));
            var redirectSvc = new UpdateService("o", "r", redirectClient);
            var validRel = new GitHubReleaseInfo("v9.2.0", "9.2.0", "ok", null, null, null, null, false, false, [badVersionAsset], badVersionAsset);
            await Assert.ThrowsAsync<InvalidOperationException>(() => redirectSvc.DownloadAndVerifyAsync(validRel, tmpDir, "2.0.0"));

            string validSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            using var csFailClient = new HttpClient(new StubHttpHandler((req, _) =>
            {
                if (req.RequestUri!.AbsoluteUri.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("corrupted-checksum-file") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
            }));
            var csRel = new GitHubReleaseInfo(
                "v9.3.0",
                "9.3.0",
                "ok",
                null,
                null,
                null,
                null,
                false,
                false,
                [badVersionAsset],
                badVersionAsset,
                ChecksumAssetUrl: "https://github.com/o/r/releases/download/v9.3.0/app.exe.sha256");
            await Assert.ThrowsAsync<InvalidDataException>(() => new UpdateService("o", "r", csFailClient).DownloadAndVerifyAsync(csRel, tmpDir, "2.0.0"));
            Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "DeviceBatteryMonitor", "updates", "9.3.0", "app.exe.tmp")));

            Assert.Null(UpdateService.TryExtractSha256FromNotes($"{validSha}  my-app.exe.sig", "app.exe"));
            Assert.Equal(validSha, UpdateService.TryExtractSha256FromNotes($"{validSha}  *app.exe", "app.exe"));
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void UpdateService_PrepareSafeUpdateScript_EscapesQuotesAndRejectsControlChars()
    {
        string dir = Path.Combine(Path.GetTempPath(), "dbm_ps_" + Guid.NewGuid().ToString("N"));
        try
        {
            string scriptPath = UpdateService.PrepareSafeUpdateScript(
                @"C:\Temp\user's\new’app.exe",
                @"C:\Apps\DeviceBatteryMonitor.exe",
                42,
                isPortableMode: false,
                scriptDirectory: dir);

            string content = File.ReadAllText(scriptPath);
            Assert.Contains("user''s", content);
            Assert.Contains("new\u2019\u2019app.exe", content);
            Assert.Contains("Copy-Item -LiteralPath $src -Destination $dst -Force", content);
            Assert.Contains("Remove-Item -LiteralPath $MyInvocation.MyCommand.Path", content);

            Assert.Throws<ArgumentException>(() => UpdateService.PrepareSafeUpdateScript(
                "C:\\Temp\\bad\npath.exe", @"C:\Apps\app.exe", 42, false, dir));
            Assert.Throws<ArgumentException>(() => UpdateService.PrepareSafeUpdateScript(
                @"C:\Temp\bad""quote.exe", @"C:\Apps\app.exe", 42, false, dir));
            Assert.Throws<ArgumentOutOfRangeException>(() => UpdateService.PrepareSafeUpdateScript(
                @"C:\Temp\app.exe", @"C:\Apps\app.exe", 0, false, dir));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SemVer_HandlesOverflowAndNumericPrereleaseCorrectly()
    {
        Assert.False(SemVer.TryParse("1.99999999999999999999.0", out _));
        Assert.False(SemVer.TryParse("1.0.99999999999999999999", out _));

        Assert.True(SemVer.TryParse("1.0.0-alpha.01", out var a01));
        Assert.True(SemVer.TryParse("1.0.0-alpha.1", out var a1));
        Assert.Equal(a01, a1);
        Assert.Equal(a01.GetHashCode(), a1.GetHashCode());

        Assert.True(SemVer.TryParse("1.0.0-alpha.999999999999999999999", out var big));
        Assert.True(SemVer.TryParse("1.0.0-alpha.1000000000000000000000", out var bigger));
        Assert.True(bigger > big);
    }

    [Fact]
    public async Task JsonSettingsStore_PreservesCorruptFileAndIsThreadSafe()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_store_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, "{ broken json");

            var store = new JsonSettingsStore(tempDir);
            var loaded = store.LoadSettings();
            Assert.NotNull(loaded);
            Assert.True(File.Exists(settingsPath + ".corrupt.bak"));

            // WarningBatteryThreshold 75 должен сохраняться (ранее ошибочно обрезался до 60).
            store.SaveSettings(new AppSettings { WarningBatteryThreshold = 75 });
            Assert.Equal(75, store.LoadSettings().WarningBatteryThreshold);

            var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                store.SaveSettings(new AppSettings { RefreshIntervalSeconds = 15 + i });
                _ = store.LoadSettings();
            }));
            await Task.WhenAll(tasks);

            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void AnalyticsCsv_NeutralizesFormulaInjection_AndLoggerSanitizesHeader()
    {
        var logs = new[]
        {
            new DeviceHistoryLog
            {
                DeviceId = "id1",
                DeviceName = "=CMD|'/C calc'!A0",
                Points = [new BatteryHistoryPoint { TimestampUtc = DateTimeOffset.UtcNow, Percentage = 50 }]
            }
        };
        string csv = BatteryAnalyticsService.ExportToCsv(logs);
        Assert.Contains("'=CMD|'/C calc'!A0", csv);

        string logDir = Path.Combine(Path.GetTempPath(), "dbm_log_san_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new DiagnosticLogger(logDir);
            logger.Write("INFO\r\nFAKE", "Cat\nInjection", "msg");
            var lines = logger.ReadRecentLines(5);
            Assert.Single(lines);
            Assert.DoesNotContain("\n", lines[0]);
            Assert.Contains("[INFOFAKE]", lines[0]);
            Assert.Contains("[Cat Injection]", lines[0]);
        }
        finally
        {
            try { Directory.Delete(logDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void AlertTracker_ResetsErrorFlag_AndMonitorPreservesShowInHudOnRename()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings { NotifyOnConnectionError = true, NotifyOnLowBattery = false };
        var dev = new DeviceInfo { Id = "d1", OriginalName = "Pad", IsConnected = true, ChargingState = ChargingState.Error };

        Assert.Single(tracker.Evaluate([dev], settings));
        dev.ChargingState = ChargingState.Discharging;
        Assert.Empty(tracker.Evaluate([dev], settings));
        dev.ChargingState = ChargingState.Error;
        Assert.Single(tracker.Evaluate([dev], settings));

        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_mon_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsStore(tempDir);
            store.SaveDevices([new StoredDeviceRecord { Id = "dev1", OriginalName = "Mouse", ShowInHud = false }]);
            using var monitor = new BatteryMonitorService([new EmptyProvider()], store, new NullNotificationService());

            monitor.RenameOrCategorizeDevice("dev1", "My Mouse", DeviceCategory.Mouse);
            Assert.False(store.LoadDevices().Single().ShowInHud);

            for (int i = 0; i < 5; i++)
                monitor.ScheduleDebouncedRefresh(TimeSpan.FromMilliseconds(20));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
