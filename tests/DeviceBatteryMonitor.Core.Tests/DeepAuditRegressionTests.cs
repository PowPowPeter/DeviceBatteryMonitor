using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Providers;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class DeepAuditRegressionTests
{
    [Fact]
    public void ColorContrastHelper_LuminanceAndRatio_MatchWcagReference()
    {
        Assert.Equal(0.0, ColorContrastHelper.RelativeLuminance(0, 0, 0), 6);
        Assert.Equal(1.0, ColorContrastHelper.RelativeLuminance(255, 255, 255), 6);
        Assert.Equal(21.0, ColorContrastHelper.ContrastRatio(0, 0, 0, 255, 255, 255), 3);
        Assert.Equal(1.0, ColorContrastHelper.ContrastRatio(255, 255, 255, 255, 255, 255), 6);
    }

    [Theory]
    [InlineData("#fff", 255, 255, 255)]
    [InlineData("1e293b", 0x1E, 0x29, 0x3B)]
    [InlineData("  #34D399 ", 0x34, 0xD3, 0x99)]
    public void ColorContrastHelper_TryParseHexRgb_ParsesValidColors(string raw, byte er, byte eg, byte eb)
    {
        Assert.True(ColorContrastHelper.TryParseHexRgb(raw, out byte r, out byte g, out byte b));
        Assert.Equal((er, eg, eb), (r, g, b));
    }

    [Fact]
    public void ColorContrastHelper_WhiteOnLightTheme_DarkensToReadableSlateGray()
    {
        var bg = ColorContrastHelper.LightCardBackground;
        var adapted = ColorContrastHelper.EnsureContrastForTheme(255, 255, 255, isDarkTheme: false, ColorContrastHelper.CustomAccentMinContrast);
        double ratio = ColorContrastHelper.ContrastRatio(adapted.R, adapted.G, adapted.B, bg.R, bg.G, bg.B);

        Assert.True(ratio >= ColorContrastHelper.CustomAccentMinContrast, $"Expected >= 4.0, got {ratio:0.00}");
        Assert.Equal(adapted.R, adapted.G);
        Assert.Equal(adapted.G, adapted.B);

        // On Dark theme, white already has very high contrast and stays untouched.
        var darkAdapted = ColorContrastHelper.EnsureContrastForTheme(255, 255, 255, isDarkTheme: true, ColorContrastHelper.CustomAccentMinContrast);
        Assert.Equal((255, 255, 255), darkAdapted);
    }

    [Fact]
    public void ColorContrastHelper_DarkSlateOnDarkTheme_LightensPreservingHue()
    {
        var bg = ColorContrastHelper.DarkCardBackground;
        var (origH, origS, _) = ColorContrastHelper.RgbToHsl(0x1E, 0x29, 0x3B);
        var adapted = ColorContrastHelper.EnsureContrastForTheme(0x1E, 0x29, 0x3B, isDarkTheme: true, ColorContrastHelper.CustomAccentMinContrast);
        double ratio = ColorContrastHelper.ContrastRatio(adapted.R, adapted.G, adapted.B, bg.R, bg.G, bg.B);
        var (newH, newS, _) = ColorContrastHelper.RgbToHsl(adapted.R, adapted.G, adapted.B);

        Assert.True(ratio >= ColorContrastHelper.CustomAccentMinContrast, $"Expected >= 4.0, got {ratio:0.00}");
        Assert.InRange(Math.Abs(newH - origH), 0, 5.0);
        Assert.InRange(Math.Abs(newS - origS), 0, 0.05);

        // On Light theme, #1E293B already has high contrast and stays untouched.
        var lightAdapted = ColorContrastHelper.EnsureContrastForTheme(0x1E, 0x29, 0x3B, isDarkTheme: false, ColorContrastHelper.CustomAccentMinContrast);
        Assert.Equal((0x1E, 0x29, 0x3B), lightAdapted);
    }

    [Fact]
    public void ColorContrastHelper_BlackOnDarkTheme_LightensToReadableNeutralGray()
    {
        var bg = ColorContrastHelper.DarkCardBackground;
        var adapted = ColorContrastHelper.EnsureContrastForTheme(0, 0, 0, isDarkTheme: true, ColorContrastHelper.CustomIconMinContrast);
        double ratio = ColorContrastHelper.ContrastRatio(adapted.R, adapted.G, adapted.B, bg.R, bg.G, bg.B);

        Assert.True(ratio >= ColorContrastHelper.CustomIconMinContrast, $"Expected >= 3.5, got {ratio:0.00}");
        Assert.Equal(adapted.R, adapted.G);
        Assert.Equal(adapted.G, adapted.B);
    }

    [Theory]
    [InlineData(5, 150, 105, false)]   // GoodLight #059669
    [InlineData(217, 119, 6, false)]   // MedLight #D97706
    [InlineData(220, 38, 38, false)]   // LowLight #DC2626
    [InlineData(2, 132, 199, false)]   // ChargingLight #0284C7
    [InlineData(128, 138, 156, false)] // UnknownColor #808A9C
    [InlineData(52, 211, 153, true)]   // GoodDark #34D399
    [InlineData(251, 191, 36, true)]   // MedDark #FBBF24
    [InlineData(248, 113, 113, true)]  // LowDark #F87171
    [InlineData(56, 189, 248, true)]   // ChargingDark #38BDF8
    public void ColorContrastHelper_BuiltInThemeColors_StayUntouchedAtDefaultThreshold(byte r, byte g, byte b, bool isDark)
    {
        var adapted = ColorContrastHelper.EnsureContrastForTheme(r, g, b, isDark, ColorContrastHelper.DefaultMinContrast);
        Assert.Equal((r, g, b), adapted);
    }

    [Fact]
    public void DeviceAggregator_DisconnectedHigherPriorityReading_DoesNotWipeLiveBattery()
    {
        var now = new DateTimeOffset(2026, 12, 29, 2, 0, 0, TimeSpan.Zero);
        var aggregator = new DeviceAggregator();
        var container = Guid.NewGuid();

        var liveConnected = new BatteryReading
        {
            Id = "hid-bat:live",
            ContainerId = container,
            Name = "Wireless Headset",
            ConnectionKind = ConnectionKind.Bluetooth,
            IsConnected = true,
            BatteryPercentage = 40,
            LevelCategory = BatteryLevelCategory.Unknown,
            ChargingState = ChargingState.Discharging,
            Source = BatteryDataSource.HidStandard,
            Priority = 80,
            ObservedUtc = now
        };

        var staleDisconnected = new BatteryReading
        {
            Id = "bt:AABBCCDDEEFF",
            ContainerId = container,
            Name = "Wireless Headset",
            BluetoothAddress = "AABBCCDDEEFF",
            ConnectionKind = ConnectionKind.Bluetooth,
            IsConnected = false,
            BatteryPercentage = 55,
            Source = BatteryDataSource.BluetoothPnp,
            Priority = 90,
            LastConnectedUtc = now.AddHours(-2),
            ObservedUtc = now
        };

        var stored = new StoredDeviceRecord
        {
            Id = "bt:AABBCCDDEEFF",
            OriginalName = "Wireless Headset",
            BluetoothAddress = "AABBCCDDEEFF",
            LastKnownPercentage = 55,
            LastKnownLevelCategory = BatteryLevelCategory.Full
        };

        // Pass live first, then higher-priority disconnected.
        var dev = Assert.Single(aggregator.Aggregate([liveConnected, staleDisconnected], [stored], null, now));
        Assert.True(dev.IsConnected);
        Assert.Equal(40, dev.BatteryPercentage);
        Assert.Equal(40, dev.LastKnownPercentage);
        Assert.False(dev.IsBatteryFromCache);
        Assert.Equal(BatteryDataSource.HidStandard, dev.Source);
        Assert.Equal(BatteryLevelCategory.Unknown, dev.LevelCategory);
    }

    [Fact]
    public void HidStandardBatteryProvider_ScaleHidBatteryValue_DoesNotOverflowWideSignedRange()
    {
        Assert.Equal(50, HidStandardBatteryProvider.ScaleHidBatteryValue(0, int.MinValue, int.MaxValue));
        Assert.Equal(100, HidStandardBatteryProvider.ScaleHidBatteryValue(int.MaxValue, int.MinValue, int.MaxValue));
        Assert.Equal(0, HidStandardBatteryProvider.ScaleHidBatteryValue(0, 0, 255));
        Assert.Equal(100, HidStandardBatteryProvider.ScaleHidBatteryValue(255, 0, 255));
        Assert.Null(HidStandardBatteryProvider.ScaleHidBatteryValue(101, 0, 100));
    }

    [Fact]
    public async Task BatteryMonitorService_ColorAndHudUpdates_DoNotRefireLowBatteryAlert()
    {
        var store = new TestStore();
        var notifications = new RecordingNotifications();
        var provider = new StaticProvider(
        [
            new BatteryReading
            {
                Id = "bt:lowmouse",
                Name = "Mouse",
                ConnectionKind = ConnectionKind.Bluetooth,
                IsConnected = true,
                BatteryPercentage = 15,
                ChargingState = ChargingState.Discharging,
                Source = BatteryDataSource.BluetoothPnp,
                Priority = 90
            }
        ]);

        using var service = new BatteryMonitorService([provider], store, notifications);
        service.UpdateSettings(s =>
        {
            s.UseCustomToastNotifications = false;
            s.NotifyOnLowBattery = true;
            s.LowBatteryThreshold = 20;
            s.NotifyOnConnectionChange = false;
        });

        await service.RefreshNowAsync();
        Assert.Equal(1, notifications.Count);

        // Changing name, icon color, or HUD visibility must not reset the alert tracker.
        service.UpdateDevicePreferences("bt:lowmouse", "My Mouse", DeviceCategory.Mouse, null, notificationsMuted: false, showInHud: false);
        service.UpdateDeviceCustomization(new DeviceCustomizationUpdate
        {
            DeviceId = "bt:lowmouse",
            CustomName = "My Mouse",
            CustomCategory = DeviceCategory.Mouse,
            CustomIconColorHex = "#FFFFFF",
            CustomBatteryColorHex = "#FFFFFF",
            ShowInHud = true,
            NotificationsMuted = false
        });

        await service.RefreshNowAsync();
        Assert.Equal(1, notifications.Count);

        // Changing threshold explicitly resets the alert tracker.
        service.UpdateDevicePreferences("bt:lowmouse", "My Mouse", DeviceCategory.Mouse, 25, notificationsMuted: false, showInHud: true);
        await service.RefreshNowAsync();
        Assert.Equal(2, notifications.Count);
    }

    private sealed class StaticProvider(IReadOnlyList<BatteryReading> readings) : IBatteryProvider
    {
        public string Name => "Static";
        public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken) => Task.FromResult(readings);
    }

    private sealed class RecordingNotifications : INotificationService
    {
        public int Count { get; private set; }
        public void ShowNotification(string title, string message, bool isWarning = false) => Count++;
    }

    private sealed class TestStore : ISettingsStore
    {
        public string StorageDirectory => string.Empty;
        public bool IsPortableMode => false;
        private AppSettings _settings = new();
        private List<StoredDeviceRecord> _devices = [];
        private List<DeviceHistoryLog> _history = [];

        public AppSettings LoadSettings() => _settings;
        public void SaveSettings(AppSettings settings) => _settings = settings;
        public List<StoredDeviceRecord> LoadDevices() => _devices.ToList();
        public void SaveDevices(IReadOnlyCollection<StoredDeviceRecord> devices) => _devices = devices.ToList();
        public List<DeviceHistoryLog> LoadHistory() => _history.ToList();
        public void SaveHistory(IReadOnlyCollection<DeviceHistoryLog> history) => _history = history.ToList();
        public BackupBundle CreateBackupBundle() => new() { Settings = _settings, Devices = _devices, History = _history };
        public void RestoreBackupBundle(BackupBundle bundle) { }
        public void ExportBackupToFile(string filePath) { }
        public BackupBundle ImportBackupFromFile(string filePath) => CreateBackupBundle();
    }
}
