using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Providers;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class ProtocolAndLogicTests
{
    [Fact]
    public void SonyDualShock4_Usb_ParsesDischargingAndCharging()
    {
        var report = new byte[64];
        report[0] = 0x01;
        report[30] = 0x04; // capacity 4, discharging
        var res = SonyDualShockBatteryProvider.ParseDualShock4Report(report);
        Assert.NotNull(res);
        Assert.Equal(45, res!.Value.Percentage);
        Assert.Equal(ChargingState.Discharging, res.Value.ChargingState);
        Assert.Equal(ConnectionKind.UsbWired, res.Value.Connection);

        report[30] = 0x1B; // cable connected + 11 => Full 100%
        var full = SonyDualShockBatteryProvider.ParseDualShock4Report(report);
        Assert.NotNull(full);
        Assert.Equal(100, full!.Value.Percentage);
        Assert.Equal(ChargingState.Full, full.Value.ChargingState);
    }

    [Fact]
    public void SonyDualShock4_Bluetooth_UsesOffset32()
    {
        var report = new byte[78];
        report[0] = 0x11;
        report[32] = 0x08;
        var res = SonyDualShockBatteryProvider.ParseDualShock4Report(report);
        Assert.NotNull(res);
        Assert.Equal(85, res!.Value.Percentage);
        Assert.Equal(ConnectionKind.Bluetooth, res.Value.Connection);
    }

    [Fact]
    public void SonyDualSense_UsbAndBluetooth_UseExactKernelOffsets()
    {
        var usb = new byte[64];
        usb[0] = 0x01;
        usb[53] = 0x17; // charging, step 7 => 75%
        var usbRes = SonyDualShockBatteryProvider.ParseDualSenseReport(usb);
        Assert.NotNull(usbRes);
        Assert.Equal(75, usbRes!.Value.Percentage);
        Assert.Equal(ChargingState.Charging, usbRes.Value.ChargingState);
        Assert.Equal(ConnectionKind.UsbWired, usbRes.Value.Connection);

        var bt = new byte[78];
        bt[0] = 0x31;
        bt[54] = 0x02; // discharging, step 2 => 25%
        var btRes = SonyDualShockBatteryProvider.ParseDualSenseReport(bt);
        Assert.NotNull(btRes);
        Assert.Equal(25, btRes!.Value.Percentage);
        Assert.Equal(ChargingState.Discharging, btRes.Value.ChargingState);
        Assert.Equal(ConnectionKind.Bluetooth, btRes.Value.Connection);
    }

    [Fact]
    public void LogitechHidpp_BuildsPacketAndParsesUnifiedBattery()
    {
        var req = LogitechHidppBatteryProvider.BuildRequestPacket(0x01, 0x07, 0x01, []);
        Assert.Equal(20, req.Length);
        Assert.Equal(0x11, req[0]);
        Assert.Equal(0x01, req[1]);
        Assert.Equal(0x07, req[2]);
        Assert.Equal(0x1A, req[3]); // func 1 + swId 0x0A

        var resp = new byte[20];
        resp[0] = 0x11;
        resp[4] = 63; // 63%
        resp[6] = 1;  // recharging
        var parsed = LogitechHidppBatteryProvider.ParseUnifiedBatteryResponse(resp);
        Assert.NotNull(parsed);
        Assert.Equal(63, parsed!.Value.Percentage);
        Assert.Equal(ChargingState.Charging, parsed.Value.ChargingState);
    }

    [Fact]
    public void LogitechHidpp_RejectsOutOfRangePercentage()
    {
        var resp = new byte[20];
        resp[0] = 0x11;
        resp[4] = 150;
        Assert.Null(LogitechHidppBatteryProvider.ParseUnifiedBatteryResponse(resp));
    }

    [Fact]
    public void HidStandard_ScalesBatteryValueCorrectly()
    {
        Assert.Equal(72, HidStandardBatteryProvider.ScaleHidBatteryValue(72, 0, 100));
        Assert.Equal(50, HidStandardBatteryProvider.ScaleHidBatteryValue(128, 0, 255));
        Assert.Null(HidStandardBatteryProvider.ScaleHidBatteryValue(120, 0, 100));
        Assert.Null(HidStandardBatteryProvider.ScaleHidBatteryValue(5, 10, 10));
    }

    [Fact]
    public void DeviceClassifier_IdentifiesAllCoreCategories()
    {
        Assert.Equal(DeviceCategory.Mouse, DeviceClassifier.Classify("Logitech MX Master 3S"));
        Assert.Equal(DeviceCategory.Keyboard, DeviceClassifier.Classify("Keychron K2 Wireless Keyboard"));
        Assert.Equal(DeviceCategory.Headphones, DeviceClassifier.Classify("Sony WH-1000XM5"));
        Assert.Equal(DeviceCategory.Earbuds, DeviceClassifier.Classify("AirPods Pro"));
        Assert.Equal(DeviceCategory.Gamepad, DeviceClassifier.Classify("Xbox Wireless Controller"));
        Assert.Equal(DeviceCategory.Mouse, DeviceClassifier.ClassifyFromClassOfDevice(0x000580));
        Assert.Equal(DeviceCategory.Keyboard, DeviceClassifier.ClassifyFromClassOfDevice(0x000540));
    }

    [Fact]
    public void DeviceAggregator_MergesByContainerAndPreservesHistoryWithoutFakePercent()
    {
        var container = Guid.NewGuid();
        var aggregator = new DeviceAggregator();
        var now = DateTimeOffset.UtcNow;

        var stored = new[]
        {
            new StoredDeviceRecord
            {
                Id = "bt:AABBCCDDEEFF",
                OriginalName = "Old Headphones",
                CustomName = "Мои наушники",
                LastKnownPercentage = 42,
                AutoCategory = DeviceCategory.Headphones
            }
        };

        var readings = new[]
        {
            new BatteryReading
            {
                Id = "bt:AABBCCDDEEFF",
                ContainerId = container,
                Name = "Sony WH-1000XM5",
                ConnectionKind = ConnectionKind.Bluetooth,
                IsConnected = true,
                BatteryPercentage = null,
                Source = BatteryDataSource.None,
                Priority = 20,
                BluetoothAddress = "AABBCCDDEEFF"
            },
            new BatteryReading
            {
                Id = "ble:other",
                ContainerId = container,
                Name = "Sony WH-1000XM5",
                ConnectionKind = ConnectionKind.BluetoothLe,
                IsConnected = true,
                BatteryPercentage = 81,
                Source = BatteryDataSource.BleGatt,
                Priority = 95
            }
        };

        var merged = aggregator.Aggregate(readings, stored, "bt:AABBCCDDEEFF", now);
        Assert.Single(merged);
        Assert.Equal("Мои наушники", merged[0].DisplayName);
        Assert.Equal(81, merged[0].BatteryPercentage);
        Assert.Equal(81, merged[0].LastKnownPercentage);
        Assert.True(merged[0].IsPinnedToTray);
        Assert.Equal(BatteryDataSource.BleGatt, merged[0].Source);
    }

    [Fact]
    public void LowBatteryAlertTracker_RespectsHysteresis()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings { LowBatteryThreshold = 20, NotifyOnLowBattery = true };

        var dev = new DeviceInfo
        {
            Id = "dev1",
            OriginalName = "Мышь",
            IsConnected = true,
            BatteryPercentage = 18,
            ChargingState = ChargingState.Discharging
        };

        var first = tracker.Evaluate([dev], settings);
        Assert.Single(first);
        Assert.True(first[0].IsWarning);

        // Повторно при 17% уведомление не спамит
        dev.BatteryPercentage = 17;
        Assert.Empty(tracker.Evaluate([dev], settings));

        // При 22% (ниже threshold+5) всё ещё не сбрасывается
        dev.BatteryPercentage = 22;
        Assert.Empty(tracker.Evaluate([dev], settings));

        // Поднялось выше 25% -> сброс гистерезиса
        dev.BatteryPercentage = 30;
        Assert.Empty(tracker.Evaluate([dev], settings));

        // Снова упало ниже 20% -> снова уведомляем
        dev.BatteryPercentage = 19;
        var again = tracker.Evaluate([dev], settings);
        Assert.Single(again);
    }

    [Fact]
    public void LowBatteryAlertTracker_DoesNotAlertWhenCharging()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings { LowBatteryThreshold = 20, NotifyOnLowBattery = true };
        var dev = new DeviceInfo
        {
            Id = "pad1",
            OriginalName = "DualSense",
            IsConnected = true,
            BatteryPercentage = 10,
            ChargingState = ChargingState.Charging
        };

        Assert.Empty(tracker.Evaluate([dev], settings));
    }

    [Fact]
    public void JsonSettingsStore_RoundTripsAtomically()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsStore(tempDir);
            var settings = new AppSettings
            {
                Theme = AppThemeMode.Light,
                LowBatteryThreshold = 15,
                RefreshIntervalSeconds = 60,
                PinnedTrayDeviceId = "bt:112233445566"
            };
            store.SaveSettings(settings);

            var loaded = store.LoadSettings();
            Assert.Equal(AppThemeMode.Light, loaded.Theme);
            Assert.Equal(15, loaded.LowBatteryThreshold);
            Assert.Equal(60, loaded.RefreshIntervalSeconds);
            Assert.Equal("bt:112233445566", loaded.PinnedTrayDeviceId);

            var records = new[]
            {
                new StoredDeviceRecord { Id = "bt:112233445566", OriginalName = "MX Keys", LastKnownPercentage = 77 }
            };
            store.SaveDevices(records);
            var loadedDevices = store.LoadDevices();
            Assert.Single(loadedDevices);
            Assert.Equal(77, loadedDevices[0].LastKnownPercentage);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
