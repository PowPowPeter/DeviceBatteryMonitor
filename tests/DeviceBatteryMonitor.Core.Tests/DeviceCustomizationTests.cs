using System.Text.Json;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class DeviceCustomizationTests
{
    [Fact]
    public void DeviceCategory_ControllerIsNine_AndExistingValuesUnchanged()
    {
        Assert.Equal(0, (int)DeviceCategory.Unknown);
        Assert.Equal(1, (int)DeviceCategory.Mouse);
        Assert.Equal(2, (int)DeviceCategory.Keyboard);
        Assert.Equal(3, (int)DeviceCategory.Headphones);
        Assert.Equal(4, (int)DeviceCategory.Gamepad);
        Assert.Equal(5, (int)DeviceCategory.Earbuds);
        Assert.Equal(6, (int)DeviceCategory.Speaker);
        Assert.Equal(7, (int)DeviceCategory.Stylus);
        Assert.Equal(8, (int)DeviceCategory.Other);
        Assert.Equal(9, (int)DeviceCategory.Controller);
    }

    [Theory]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("abc", "#AABBCC")]
    [InlineData("  #0fA  ", "#00FFAA")]
    [InlineData("#112233", "#112233")]
    [InlineData("ff00aa", "#FF00AA")]
    [InlineData("#DeAdBe", "#DEADBE")]
    public void NormalizeHexColor_ValidInputs_ReturnsUppercaseRrggbb(string raw, string expected)
    {
        Assert.Equal(expected, DeviceInfo.NormalizeHexColor(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("#")]
    [InlineData("#12")]
    [InlineData("#1234")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#12345678")]
    [InlineData("##abc")]
    [InlineData("#ggg")]
    [InlineData("ff00ag")]
    [InlineData("red")]
    [InlineData("rgb(1,2,3)")]
    public void NormalizeHexColor_InvalidInputs_ReturnsNull(string? raw)
    {
        Assert.Null(DeviceInfo.NormalizeHexColor(raw));
    }

    [Fact]
    public void StoredDeviceRecord_LegacyJsonWithoutNewFields_DeserializesWithSafeDefaults()
    {
        const string legacyJson = """
        {
          "Id": "bt:AABBCCDDEEFF",
          "OriginalName": "Legacy Headset",
          "CustomName": "Work Headset",
          "AutoCategory": 3,
          "ConnectionKind": 1,
          "LastKnownPercentage": 75,
          "IsHidden": false
        }
        """;

        var rec = JsonSerializer.Deserialize<StoredDeviceRecord>(legacyJson);

        Assert.NotNull(rec);
        Assert.Equal("bt:AABBCCDDEEFF", rec!.Id);
        Assert.Equal("Work Headset", rec.CustomName);
        Assert.Equal(75, rec.LastKnownPercentage);
        Assert.True(rec.ShowInHud);
        Assert.True(rec.ShowInTrayPanel);
        Assert.True(rec.ShowInCompactPanel);
        Assert.Equal(0, rec.SortOrder);
        Assert.Null(rec.CustomIconColorHex);
        Assert.Null(rec.CustomBatteryColorHex);
        Assert.Null(rec.CustomWarningThreshold);
        Assert.Null(rec.CustomLowBatteryThreshold);
        Assert.Null(rec.CustomCriticalThreshold);
        Assert.Null(rec.CustomGoodColorHex);
        Assert.Null(rec.CustomMediumColorHex);
        Assert.Null(rec.CustomLowZoneColorHex);
        Assert.Null(rec.CustomCriticalColorHex);
        Assert.False(rec.NotificationsMuted);
    }

    [Fact]
    public void AppSettings_LegacyJsonWithoutNewFields_DeserializesWithExpectedDefaults()
    {
        const string legacyJson = """
        {
          "Theme": 1,
          "Language": 0
        }
        """;

        var settings = JsonSerializer.Deserialize<AppSettings>(legacyJson);

        Assert.NotNull(settings);
        Assert.False(settings!.TrayCompactMode);
        Assert.True(settings.TrayHideDisconnected);
        Assert.True(settings.AnalyticsShowDrainRate);
        Assert.True(settings.AnalyticsShowRuntime);
        Assert.True(settings.AnalyticsShowEvents);
        Assert.True(settings.AnalyticsShowGridLines);
        Assert.Equal(HistoryTimeRange.All, settings.DefaultAnalyticsRange);
    }

    [Fact]
    public void DeviceAggregator_RoundTripsAllCustomizationFields()
    {
        var now = new DateTimeOffset(2026, 12, 28, 22, 0, 0, TimeSpan.Zero);
        var aggregator = new DeviceAggregator();
        var stored = new StoredDeviceRecord
        {
            Id = "usb-rx:ctrl1",
            OriginalName = "Pro Pad",
            CustomName = "Living Room Controller",
            AutoCategory = DeviceCategory.Gamepad,
            CustomCategory = DeviceCategory.Controller,
            ConnectionKind = ConnectionKind.UsbReceiver,
            LastKnownPercentage = 64,
            ShowInHud = false,
            ShowInTrayPanel = false,
            ShowInCompactPanel = true,
            SortOrder = 3,
            CustomWarningThreshold = 30,
            CustomLowBatteryThreshold = 20,
            CustomCriticalThreshold = 10,
            NotificationsMuted = true,
            CustomIconColorHex = "#38BDF8",
            CustomBatteryColorHex = "#22C55E",
            CustomGoodColorHex = "#10B981",
            CustomMediumColorHex = "#F59E0B",
            CustomLowZoneColorHex = "#F97316",
            CustomCriticalColorHex = "#EF4444"
        };

        var liveReading = new BatteryReading
        {
            Id = "usb-rx:ctrl1",
            Name = "Pro Pad",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = 62,
            Source = BatteryDataSource.HidStandard,
            Priority = 50,
            ObservedUtc = now
        };

        var aggregated = aggregator.Aggregate([liveReading], [stored], null, now);
        var dev = Assert.Single(aggregated);

        Assert.Equal("Living Room Controller", dev.CustomName);
        Assert.Equal(DeviceCategory.Controller, dev.CustomCategory);
        Assert.Equal(DeviceCategory.Controller, dev.EffectiveCategory);
        Assert.False(dev.ShowInHud);
        Assert.False(dev.ShowInTrayPanel);
        Assert.True(dev.ShowInCompactPanel);
        Assert.Equal(3, dev.SortOrder);
        Assert.Equal(30, dev.CustomWarningThreshold);
        Assert.Equal(20, dev.CustomLowBatteryThreshold);
        Assert.Equal(10, dev.CustomCriticalThreshold);
        Assert.True(dev.NotificationsMuted);
        Assert.Equal("#38BDF8", dev.CustomIconColorHex);
        Assert.Equal("#22C55E", dev.CustomBatteryColorHex);
        Assert.Equal("#10B981", dev.CustomGoodColorHex);
        Assert.Equal("#F59E0B", dev.CustomMediumColorHex);
        Assert.Equal("#F97316", dev.CustomLowZoneColorHex);
        Assert.Equal("#EF4444", dev.CustomCriticalColorHex);

        var persisted = Assert.Single(aggregator.ToStoredRecords(aggregated));
        Assert.Equal(DeviceCategory.Controller, persisted.CustomCategory);
        Assert.False(persisted.ShowInHud);
        Assert.False(persisted.ShowInTrayPanel);
        Assert.True(persisted.ShowInCompactPanel);
        Assert.Equal(3, persisted.SortOrder);
        Assert.Equal(30, persisted.CustomWarningThreshold);
        Assert.Equal(20, persisted.CustomLowBatteryThreshold);
        Assert.Equal(10, persisted.CustomCriticalThreshold);
        Assert.True(persisted.NotificationsMuted);
        Assert.Equal("#38BDF8", persisted.CustomIconColorHex);
        Assert.Equal("#22C55E", persisted.CustomBatteryColorHex);
        Assert.Equal("#10B981", persisted.CustomGoodColorHex);
        Assert.Equal("#F59E0B", persisted.CustomMediumColorHex);
        Assert.Equal("#F97316", persisted.CustomLowZoneColorHex);
        Assert.Equal("#EF4444", persisted.CustomCriticalColorHex);
    }

    [Theory]
    [InlineData(null, 30, 30)]
    [InlineData(null, 5, 10)]
    [InlineData(null, 95, 80)]
    [InlineData(5, 30, 10)]
    [InlineData(45, 30, 45)]
    [InlineData(99, 30, 80)]
    public void EffectiveWarningThreshold_ClampsSafely(int? custom, int global, int expected)
    {
        var dev = new DeviceInfo { Id = "d1", CustomWarningThreshold = custom };
        Assert.Equal(expected, dev.EffectiveWarningThreshold(global));
    }

    [Theory]
    [InlineData(null, 20, 20)]
    [InlineData(null, 1, 5)]
    [InlineData(null, 80, 50)]
    [InlineData(2, 20, 5)]
    [InlineData(35, 20, 35)]
    [InlineData(75, 20, 50)]
    public void EffectiveLowThreshold_ClampsSafely(int? custom, int global, int expected)
    {
        var dev = new DeviceInfo { Id = "d1", CustomLowBatteryThreshold = custom };
        Assert.Equal(expected, dev.EffectiveLowThreshold(global));
    }

    [Theory]
    [InlineData(null, 10, 10)]
    [InlineData(null, 1, 5)]
    [InlineData(null, 50, 30)]
    [InlineData(2, 10, 5)]
    [InlineData(18, 10, 18)]
    [InlineData(60, 10, 30)]
    public void EffectiveCriticalThreshold_ClampsSafely(int? custom, int global, int expected)
    {
        var dev = new DeviceInfo { Id = "d1", CustomCriticalThreshold = custom };
        Assert.Equal(expected, dev.EffectiveCriticalThreshold(global));
    }

    [Fact]
    public void LowBatteryAlertTracker_HonorsCustomWarningAndCriticalThresholds()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings
        {
            WarningBatteryThreshold = 30,
            LowBatteryThreshold = 20,
            CriticalBatteryThreshold = 10,
            NotifyOnWarningBattery = true,
            NotifyOnLowBattery = true,
            NotifyOnCriticalBattery = true
        };
        var dev = new DeviceInfo
        {
            Id = "bt:custom",
            OriginalName = "Custom Headset",
            IsConnected = true,
            BatteryPercentage = 42,
            CustomWarningThreshold = 45,
            CustomLowBatteryThreshold = 25,
            CustomCriticalThreshold = 15
        };

        var warn = Assert.Single(tracker.Evaluate([dev], settings));
        Assert.Equal(AlertKind.WarningBattery, warn.Kind);

        dev.BatteryPercentage = 14;
        var crit = Assert.Single(tracker.Evaluate([dev], settings));
        Assert.Equal(AlertKind.CriticalBattery, crit.Kind);
    }

    [Fact]
    public void BatteryMonitorService_UpdateDeviceCustomization_NormalizesPersistsAndRaisesEvent()
    {
        var store = new InMemorySettingsStore(
        [
            new StoredDeviceRecord { Id = "dev:1", OriginalName = "Mouse", AutoCategory = DeviceCategory.Mouse }
        ]);
        using var service = new BatteryMonitorService([], store, new NoOpNotificationService());

        int eventCount = 0;
        service.DevicesUpdated += (_, _) => eventCount++;

        var liveRef = service.CurrentDevices.Single();
        service.UpdateDeviceCustomization(new DeviceCustomizationUpdate
        {
            DeviceId = "dev:1",
            CustomName = "  Gaming Mouse  ",
            CustomCategory = DeviceCategory.Controller,
            CustomIconColorHex = "#abc",
            CustomBatteryColorHex = "not-a-color",
            ShowInHud = false,
            ShowInTrayPanel = false,
            ShowInCompactPanel = false,
            SortOrder = 7,
            CustomWarningThreshold = 95,
            CustomLowBatteryThreshold = 2,
            CustomCriticalThreshold = 50,
            NotificationsMuted = true,
            CustomGoodColorHex = "00ff88",
            CustomMediumColorHex = "#fa0",
            CustomLowZoneColorHex = "#123456",
            CustomCriticalColorHex = "#99"
        });

        Assert.Equal(1, eventCount);
        Assert.Same(liveRef, service.CurrentDevices.Single());
        Assert.Equal("Gaming Mouse", liveRef.CustomName);
        Assert.Equal(DeviceCategory.Controller, liveRef.CustomCategory);
        Assert.Equal("#AABBCC", liveRef.CustomIconColorHex);
        Assert.Null(liveRef.CustomBatteryColorHex);
        Assert.False(liveRef.ShowInHud);
        Assert.False(liveRef.ShowInTrayPanel);
        Assert.False(liveRef.ShowInCompactPanel);
        Assert.Equal(7, liveRef.SortOrder);
        Assert.Equal(80, liveRef.CustomWarningThreshold);
        Assert.Equal(5, liveRef.CustomLowBatteryThreshold);
        Assert.Equal(30, liveRef.CustomCriticalThreshold);
        Assert.True(liveRef.NotificationsMuted);
        Assert.Equal("#00FF88", liveRef.CustomGoodColorHex);
        Assert.Equal("#FFAA00", liveRef.CustomMediumColorHex);
        Assert.Equal("#123456", liveRef.CustomLowZoneColorHex);
        Assert.Null(liveRef.CustomCriticalColorHex);

        var saved = Assert.Single(store.SavedDevices);
        Assert.Equal("#AABBCC", saved.CustomIconColorHex);
        Assert.Equal(7, saved.SortOrder);
        Assert.Equal(80, saved.CustomWarningThreshold);
        Assert.Equal(5, saved.CustomLowBatteryThreshold);
        Assert.Equal(30, saved.CustomCriticalThreshold);

        // Legacy UpdateDevicePreferences preserves all new customization fields.
        service.UpdateDevicePreferences("dev:1", "Renamed", DeviceCategory.Mouse, 25, false, showInHud: true);
        Assert.Equal("#AABBCC", liveRef.CustomIconColorHex);
        Assert.False(liveRef.ShowInTrayPanel);
        Assert.False(liveRef.ShowInCompactPanel);
        Assert.Equal(7, liveRef.SortOrder);
        Assert.Equal(80, liveRef.CustomWarningThreshold);
        Assert.Equal(30, liveRef.CustomCriticalThreshold);
        Assert.Equal("#00FF88", liveRef.CustomGoodColorHex);
    }

    [Fact]
    public void BatteryMonitorService_MoveDeviceSortOrder_ReordersDeterministicallyAndPersists()
    {
        var store = new InMemorySettingsStore(
        [
            new StoredDeviceRecord { Id = "a", OriginalName = "Alpha", LastKnownPercentage = 90 },
            new StoredDeviceRecord { Id = "b", OriginalName = "Beta", LastKnownPercentage = 80 },
            new StoredDeviceRecord { Id = "c", OriginalName = "Gamma", LastKnownPercentage = 70 }
        ]);
        using var service = new BatteryMonitorService([], store, new NoOpNotificationService());

        int eventCount = 0;
        service.DevicesUpdated += (_, _) => eventCount++;

        Assert.Equal(["a", "b", "c"], service.CurrentDevices.Select(d => d.Id).ToArray());

        service.MoveDeviceSortOrder("c", -1);
        Assert.Equal(1, eventCount);
        Assert.Equal(["a", "c", "b"], service.CurrentDevices.Select(d => d.Id).ToArray());
        Assert.Equal([0, 1, 2], service.CurrentDevices.Select(d => d.SortOrder).ToArray());
        Assert.Equal(1, store.SavedDevices.Single(r => r.Id == "c").SortOrder);
        Assert.Equal(2, store.SavedDevices.Single(r => r.Id == "b").SortOrder);

        service.MoveDeviceSortOrder("c", -1);
        Assert.Equal(2, eventCount);
        Assert.Equal(["c", "a", "b"], service.CurrentDevices.Select(d => d.Id).ToArray());

        // Out-of-bounds, zero delta, and unknown device do not emit redundant events.
        service.MoveDeviceSortOrder("c", -1);
        service.MoveDeviceSortOrder("a", 0);
        service.MoveDeviceSortOrder("missing", 1);
        Assert.Equal(2, eventCount);
    }

    private sealed class InMemorySettingsStore(List<StoredDeviceRecord> initialDevices) : ISettingsStore
    {
        public string StorageDirectory => string.Empty;
        public bool IsPortableMode => false;
        public AppSettings Settings { get; private set; } = new();
        public List<StoredDeviceRecord> SavedDevices { get; private set; } = initialDevices.ToList();
        public List<DeviceHistoryLog> History { get; private set; } = [];

        public AppSettings LoadSettings() => Settings;
        public void SaveSettings(AppSettings settings) => Settings = settings;
        public List<StoredDeviceRecord> LoadDevices() => SavedDevices.ToList();
        public void SaveDevices(IReadOnlyCollection<StoredDeviceRecord> devices) => SavedDevices = devices.ToList();
        public List<DeviceHistoryLog> LoadHistory() => History.ToList();
        public void SaveHistory(IReadOnlyCollection<DeviceHistoryLog> history) => History = history.ToList();
        public BackupBundle CreateBackupBundle() => new() { Settings = Settings, Devices = SavedDevices, History = History };
        public void RestoreBackupBundle(BackupBundle bundle) { }
        public void ExportBackupToFile(string filePath) { }
        public BackupBundle ImportBackupFromFile(string filePath) => CreateBackupBundle();
    }

    private sealed class NoOpNotificationService : INotificationService
    {
        public void ShowNotification(string title, string message, bool isWarning = false) { }
    }
}
