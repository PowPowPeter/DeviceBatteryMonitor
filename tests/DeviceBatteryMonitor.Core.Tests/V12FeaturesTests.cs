using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class V12FeaturesTests
{
    [Fact]
    public void SmartAlerts_ThreeTiersFireOnceEachAndRespectHysteresis()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings
        {
            NotifyOnWarningBattery = true,
            WarningBatteryThreshold = 30,
            NotifyOnLowBattery = true,
            LowBatteryThreshold = 20,
            NotifyOnCriticalBattery = true,
            CriticalBatteryThreshold = 10
        };

        var dev = new DeviceInfo { Id = "m1", OriginalName = "Mouse", IsConnected = true, BatteryPercentage = 28 };
        var w = tracker.Evaluate([dev], settings);
        Assert.Single(w);
        Assert.Equal(AlertKind.WarningBattery, w[0].Kind);

        // Повтор при 27% не спамит
        dev.BatteryPercentage = 27;
        Assert.Empty(tracker.Evaluate([dev], settings));

        // Падение до 18% -> LowBattery (не дублирует Warning)
        dev.BatteryPercentage = 18;
        var l = tracker.Evaluate([dev], settings);
        Assert.Single(l);
        Assert.Equal(AlertKind.LowBattery, l[0].Kind);

        // Падение до 9% -> CriticalBattery
        dev.BatteryPercentage = 9;
        var c = tracker.Evaluate([dev], settings);
        Assert.Single(c);
        Assert.Equal(AlertKind.CriticalBattery, c[0].Kind);

        // Повтор при 8% не спамит
        dev.BatteryPercentage = 8;
        Assert.Empty(tracker.Evaluate([dev], settings));

        // Зарядка выше 35% сбрасывает все уровни
        dev.BatteryPercentage = 40;
        Assert.Empty(tracker.Evaluate([dev], settings));

        dev.BatteryPercentage = 29;
        var wAgain = tracker.Evaluate([dev], settings);
        Assert.Single(wAgain);
        Assert.Equal(AlertKind.WarningBattery, wAgain[0].Kind);
    }

    [Fact]
    public void UpdateCheckService_ParsesReleaseAssetsAndRollbackBackup()
    {
        string gh = """
        {
          "tag_name": "v1.4.0",
          "html_url": "https://example.com/release",
          "body": "Added HUD improvements",
          "assets": [
            { "name": "DeviceBatteryMonitor.exe", "browser_download_url": "https://example.com/dl/DeviceBatteryMonitor.exe" }
          ]
        }
        """;

        var res = UpdateCheckService.ParseResponseJson("1.2.0", gh);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, res.Status);
        Assert.Equal("1.4.0", res.LatestVersion);
        Assert.Equal("https://example.com/dl/DeviceBatteryMonitor.exe", res.DownloadUrl);
        Assert.Equal("Added HUD improvements", res.Notes);

        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_rb_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string fakeExe = Path.Combine(tempDir, "app.exe");
            File.WriteAllText(fakeExe, "binary");
            Assert.False(UpdateCheckService.HasRollbackBackup(tempDir));
            Assert.True(UpdateCheckService.SaveCurrentExeForRollback(tempDir, "1.2.0", fakeExe));
            Assert.True(UpdateCheckService.HasRollbackBackup(tempDir));
            Assert.Equal("1.2.0", UpdateCheckService.GetRollbackVersion(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonSettingsStore_SeedsDefaultProfilesAndPreservesShowInHud()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_prof_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsStore(tempDir);
            store.SaveSettings(new AppSettings());
            var loaded = store.LoadSettings();
            Assert.True(loaded.Profiles.Count >= 3);
            Assert.Equal("default", loaded.ActiveProfileId);

            store.SaveDevices([new StoredDeviceRecord { Id = "bt:X", OriginalName = "Headset", ShowInHud = false }]);
            var dev = Assert.Single(store.LoadDevices());
            Assert.False(dev.ShowInHud);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
