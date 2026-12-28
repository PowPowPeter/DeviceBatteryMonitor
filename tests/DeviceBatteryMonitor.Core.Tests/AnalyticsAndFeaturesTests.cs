using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class AnalyticsAndFeaturesTests
{
    [Fact]
    public void BatteryAnalytics_RecordsChangesAndDeduplicatesFlatSamples()
    {
        var svc = new BatteryAnalyticsService();
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        var dev = new DeviceInfo
        {
            Id = "bt:AA",
            OriginalName = "HOCO EW200",
            IsConnected = true,
            BatteryPercentage = 90,
            ChargingState = ChargingState.Discharging
        };

        Assert.True(svc.RecordSnapshot([dev], t0));
        // Через 5 минут с тем же зарядом — не пишем дубль
        Assert.False(svc.RecordSnapshot([dev], t0.AddMinutes(5)));
        // Через 35 минут — пишем периодическую опорную точку
        Assert.True(svc.RecordSnapshot([dev], t0.AddMinutes(35)));
        // При изменении процента — сразу пишем
        dev.BatteryPercentage = 85;
        Assert.True(svc.RecordSnapshot([dev], t0.AddMinutes(45)));
        // Отключение -> фиксируется событие
        dev.IsConnected = false;
        dev.BatteryPercentage = null;
        dev.LastKnownPercentage = 85;
        Assert.True(svc.RecordSnapshot([dev], t0.AddMinutes(50)));

        var log = svc.GetLogSnapshot("bt:AA");
        Assert.NotNull(log);
        Assert.Equal(3, log!.Points.Count);
        Assert.Equal(2, log.Events.Count);
        Assert.True(log.Events[0].IsConnected);
        Assert.False(log.Events[1].IsConnected);
    }

    [Fact]
    public void BatteryAnalytics_ComputesHonestRuntimeEstimateOnlyWithEnoughRealDrop()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

        // Мало точек / короткий интервал -> не выдумываем прогноз
        var shortPts = new[]
        {
            new BatteryHistoryPoint { TimestampUtc = t0, Percentage = 90, ChargingState = ChargingState.Discharging },
            new BatteryHistoryPoint { TimestampUtc = t0.AddMinutes(5), Percentage = 85, ChargingState = ChargingState.Discharging }
        };
        var shortEst = BatteryAnalyticsService.ComputeEstimateFromPoints(shortPts, 85);
        Assert.False(shortEst.IsReliable);
        Assert.Null(shortEst.EstimatedRemaining);

        // Реальный разряд 10% за 2 часа = 5%/ч -> при 80% осталось ~16 ч
        var realPts = new[]
        {
            new BatteryHistoryPoint { TimestampUtc = t0, Percentage = 90, ChargingState = ChargingState.Discharging },
            new BatteryHistoryPoint { TimestampUtc = t0.AddHours(2), Percentage = 80, ChargingState = ChargingState.Discharging }
        };
        var realEst = BatteryAnalyticsService.ComputeEstimateFromPoints(realPts, 80);
        Assert.True(realEst.IsReliable);
        Assert.Equal(5.0, realEst.DrainRatePercentPerHour!.Value, 2);
        Assert.Equal(16.0, realEst.EstimatedRemaining!.Value.TotalHours, 2);
    }

    [Fact]
    public void BatteryAnalytics_ExportsValidCsvAndJson()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var logs = new[]
        {
            new DeviceHistoryLog
            {
                DeviceId = "bt:11",
                DeviceName = "Мышь, \"Test\"",
                Points = [new BatteryHistoryPoint { TimestampUtc = t0, Percentage = 75, ChargingState = ChargingState.Discharging }],
                Events = [new ConnectionEventRecord { TimestampUtc = t0, IsConnected = true, BatteryPercentage = 75 }]
            }
        };

        string csv = BatteryAnalyticsService.ExportToCsv(logs);
        Assert.Contains("RecordType,DeviceId,DeviceName", csv);
        Assert.Contains("\"Мышь, \"\"Test\"\"\"", csv);
        Assert.Contains("75", csv);

        string json = BatteryAnalyticsService.ExportToJson(logs);
        Assert.Contains("Мышь", json);
        Assert.DoesNotContain("\\u041C", json);
    }

    [Fact]
    public void LowBatteryAlertTracker_RespectsCustomThresholdAndMute()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings { LowBatteryThreshold = 20, NotifyOnLowBattery = true };

        var mutedDev = new DeviceInfo
        {
            Id = "d1",
            OriginalName = "Muted",
            IsConnected = true,
            BatteryPercentage = 5,
            NotificationsMuted = true
        };
        var customDev = new DeviceInfo
        {
            Id = "d2",
            OriginalName = "Custom",
            IsConnected = true,
            BatteryPercentage = 28,
            CustomLowBatteryThreshold = 30
        };

        var alerts = tracker.Evaluate([mutedDev, customDev], settings);
        Assert.Single(alerts);
        Assert.Equal("Custom", alerts[0].DeviceName);
        Assert.Equal(AlertKind.LowBattery, alerts[0].Kind);
    }

    [Fact]
    public void JsonSettingsStore_PortableModeAndBackupRoundTrip()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "dbm_portable_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var normal = JsonSettingsStore.ResolveDefaultStorage([], tempRoot);
            Assert.False(normal.IsPortable);

            var byArg = JsonSettingsStore.ResolveDefaultStorage(["--portable"], tempRoot);
            Assert.True(byArg.IsPortable);
            Assert.Equal(Path.Combine(tempRoot, "Data"), byArg.Directory);

            Assert.True(JsonSettingsStore.SetPortableFlagFile(tempRoot, true));
            var byFile = JsonSettingsStore.ResolveDefaultStorage([], tempRoot);
            Assert.True(byFile.IsPortable);
            Assert.True(JsonSettingsStore.SetPortableFlagFile(tempRoot, false));

            var storeA = new JsonSettingsStore(Path.Combine(tempRoot, "A"));
            storeA.SaveSettings(new AppSettings { Language = AppLanguage.De, AccentPreset = AccentPreset.Violet, HudOpacity = 0.72 });
            storeA.SaveDevices([new StoredDeviceRecord { Id = "bt:1", OriginalName = "Test", CustomLowBatteryThreshold = 35, NotificationsMuted = true }]);
            storeA.SaveHistory([new DeviceHistoryLog { DeviceId = "bt:1", DeviceName = "Test", Points = [new BatteryHistoryPoint { TimestampUtc = DateTimeOffset.UtcNow, Percentage = 66 }] }]);

            string backupPath = Path.Combine(tempRoot, "backup.json");
            storeA.ExportBackupToFile(backupPath);

            var storeB = new JsonSettingsStore(Path.Combine(tempRoot, "B"));
            storeB.ImportBackupFromFile(backupPath);

            var s = storeB.LoadSettings();
            Assert.Equal(AppLanguage.De, s.Language);
            Assert.Equal(AccentPreset.Violet, s.AccentPreset);
            Assert.Equal(0.72, s.HudOpacity, 2);

            var d = Assert.Single(storeB.LoadDevices());
            Assert.Equal(35, d.CustomLowBatteryThreshold);
            Assert.True(d.NotificationsMuted);

            var h = Assert.Single(storeB.LoadHistory());
            Assert.Equal(66, h.Points[0].Percentage);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task UpdateCheckService_ParsesGitHubAndCustomJsonAndHandlesUnconfigured()
    {
        var unconf = await new UpdateCheckService().CheckAsync("1.1.0", null);
        Assert.Equal(UpdateCheckStatus.NotConfigured, unconf.Status);

        string gh = """{"tag_name":"v1.3.0","html_url":"https://example.com/rel","body":"Notes"}""";
        var avail = UpdateCheckService.ParseResponseJson("1.1.0", gh);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, avail.Status);
        Assert.Equal("1.3.0", avail.LatestVersion);

        var same = UpdateCheckService.ParseResponseJson("1.3.0", gh);
        Assert.Equal(UpdateCheckStatus.UpToDate, same.Status);
    }
}
