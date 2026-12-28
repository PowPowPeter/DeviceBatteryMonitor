using System.Text.Json;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Providers;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class SmartBuyRushX14Tests
{
    [Fact]
    public void CreateUnsupportedReading_HasExactModelManufacturerAndDiagnostics()
    {
        var container = Guid.Parse("846734d7-bf32-11f1-80d1-806e6f6e6963");
        var reading = SmartBuyRushX14BatteryProvider.CreateUnsupportedReading(container);

        Assert.Equal("usb-rx:846734d7bf3211f180d1806e6f6e6963", reading.Id);
        Assert.Equal("SmartBuy RUSH X14 (SBM724AGK)", reading.Name);
        Assert.Equal("SmartBuy", reading.Manufacturer);
        Assert.Equal(DeviceCategory.Mouse, reading.CategoryHint);
        Assert.Equal(ConnectionKind.UsbReceiver, reading.ConnectionKind);
        Assert.True(reading.IsConnected);
        Assert.Null(reading.BatteryPercentage);
        Assert.Equal(BatteryDataSource.None, reading.Source);
        Assert.Equal(30, reading.Priority);
        Assert.Equal((ushort?)0x1EA7, reading.VendorId);
        Assert.Equal((ushort?)0x0064, reading.ProductId);
        Assert.Equal("SBM724AGK (VID:1EA7 PID:0064)", reading.ExtraInfo);
        Assert.Equal("Модель обнаружена, но передача уровня заряда не поддерживается", reading.Diagnostics);
    }

    [Fact]
    public void ParseVidPid_ExtractsHexIdentifiers()
    {
        var (vid, pid) = SmartBuyRushX14BatteryProvider.ParseVidPid(@"USB\VID_1EA7&PID_0064\6&3AC8B9DA&0&2");
        Assert.Equal((ushort?)0x1EA7, vid);
        Assert.Equal((ushort?)0x0064, pid);

        var (missingVid, missingPid) = SmartBuyRushX14BatteryProvider.ParseVidPid(@"USB\ROOT_HUB30\4&1A408FEE&0&0");
        Assert.Null(missingVid);
        Assert.Null(missingPid);
    }

    [Fact]
    public void DeviceAggregator_ReplacesCachedGenericNameAndManufacturerWithSmartBuyRushX14()
    {
        var container = Guid.Parse("846734d7-bf32-11f1-80d1-806e6f6e6963");
        string id = $"usb-rx:{container:N}";
        var aggregator = new DeviceAggregator();
        var now = DateTimeOffset.UtcNow;

        var cached = new[]
        {
            new StoredDeviceRecord
            {
                Id = id,
                OriginalName = "2.4G Mouse",
                Manufacturer = "Microsoft",
                AutoCategory = DeviceCategory.Mouse,
                ConnectionKind = ConnectionKind.UsbReceiver,
                VendorId = 0x1EA7,
                ProductId = 0x0064
            }
        };

        var hidFallback = new BatteryReading
        {
            Id = id,
            ContainerId = container,
            Name = "2.4G Mouse",
            Manufacturer = "Microsoft",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = null,
            Source = BatteryDataSource.None,
            Priority = 10,
            VendorId = 0x1EA7,
            ProductId = 0x0064,
            Diagnostics = "USB-приёмник обнаружен, но Windows не предоставляет стандартные данные о батарее."
        };

        var rush = SmartBuyRushX14BatteryProvider.CreateUnsupportedReading(container);

        // Порядок 1: hidFallback, затем rush
        var merged1 = aggregator.Aggregate([hidFallback, rush], cached, null, now);
        Assert.Single(merged1);
        Assert.Equal("SmartBuy RUSH X14 (SBM724AGK)", merged1[0].OriginalName);
        Assert.Equal("SmartBuy", merged1[0].Manufacturer);
        Assert.Equal("SBM724AGK (VID:1EA7 PID:0064)", merged1[0].ExtraInfo);
        Assert.Null(merged1[0].BatteryPercentage);
        Assert.Equal("Модель обнаружена, но передача уровня заряда не поддерживается", merged1[0].Diagnostics);

        // Порядок 2: rush, затем hidFallback
        var merged2 = aggregator.Aggregate([rush, hidFallback], cached, null, now);
        Assert.Single(merged2);
        Assert.Equal("SmartBuy RUSH X14 (SBM724AGK)", merged2[0].OriginalName);
        Assert.Equal("SmartBuy", merged2[0].Manufacturer);
        Assert.Equal("Модель обнаружена, но передача уровня заряда не поддерживается", merged2[0].Diagnostics);
    }

    [Fact]
    public void SmartBuyDiagnosticsReport_ExportsRussianTextAndJson()
    {
        var report = new SmartBuyDiagnosticsReport
        {
            IsDeviceFound = true,
            VendorId = 0x1EA7,
            ProductId = 0x0064,
            BcdVersion = 0x0200,
            ContainerId = Guid.Parse("846734d7-bf32-11f1-80d1-806e6f6e6963"),
            InstanceId = @"HID\VID_1EA7&PID_0064&COL01\7&2F61BAD9&0&0000",
            ChipsetHint = "HS6209",
            UsbIndexedStrings = ["[1] \"2.4G Mouse\"", "[2] \"HS6209\""],
            ReportDescriptorStatus = "Заблокировано Windows hidclass.sys (Win32 err=1)",
            HasBatteryData = false,
            BatteryPercentage = null,
            ReasonNoBattery = SmartBuyRushX14BatteryProvider.UnsupportedDiagnosticsMessage,
            HidCollections =
            [
                new SmartBuyHidCollectionInfo
                {
                    InstanceId = @"HID\VID_1EA7&PID_0064&COL01\7&2F61BAD9&0&0000",
                    UsagePage = 0xFFB5,
                    Usage = 0x0001,
                    InputReportByteLength = 8,
                    OutputReportByteLength = 8,
                    FeatureReportByteLength = 0,
                    ReportIds = [0xB5]
                }
            ],
            ProbeChecks =
            [
                new SmartBuyProbeCheck
                {
                    Name = "Стандартные HID Battery Usages",
                    Supported = false,
                    Result = "Отсутствуют"
                }
            ]
        };

        string txt = report.ToTextReport();
        Assert.Contains("SmartBuy RUSH X14", txt);
        Assert.Contains("SBM724AGK", txt);
        Assert.Contains("3044564233", txt);
        Assert.Contains("HS6209", txt);
        Assert.Contains("0xFFB5", txt);
        Assert.Contains("0xB5", txt);
        Assert.Contains("Модель обнаружена, но передача уровня заряда не поддерживается", txt);

        string json = report.ToJsonReport();
        Assert.Contains("SmartBuy RUSH X14", json);
        Assert.Contains("Модель обнаружена, но передача уровня заряда не поддерживается", json); // не экранируется в \u041c
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("SBM724AGK", doc.RootElement.GetProperty("FactoryCode").GetString());
        Assert.Equal("3044564233", doc.RootElement.GetProperty("Sku").GetString());
        Assert.False(doc.RootElement.GetProperty("HasBatteryData").GetBoolean());
    }

    [Fact]
    public void SmartBuyDiagnosticsReport_CompareWithBaseline_DetectsChargeOnlyAndAddedDevices()
    {
        var baseline = new SmartBuyDiagnosticsReport
        {
            UsbSnapshot =
            [
                new SmartBuyUsbDeviceEntry { InstanceId = @"USB\VID_1EA7&PID_0064\1", Class = "HIDClass", FriendlyName = "USB Input Device" }
            ]
        };

        // Без новых устройств -> только зарядка
        var same = new SmartBuyDiagnosticsReport
        {
            UsbSnapshot =
            [
                new SmartBuyUsbDeviceEntry { InstanceId = @"USB\VID_1EA7&PID_0064\1", Class = "HIDClass", FriendlyName = "USB Input Device" }
            ]
        };
        var chargeOnlyDiff = SmartBuyDiagnosticsReport.CompareWithBaseline(baseline, same);
        Assert.True(chargeOnlyDiff.HasBaseline);
        Assert.Empty(chargeOnlyDiff.AddedDevices);
        Assert.Empty(chargeOnlyDiff.RemovedDevices);
        Assert.Contains("только для зарядки", chargeOnlyDiff.StatusText, StringComparison.OrdinalIgnoreCase);

        // Появилось новое устройство при подключении Type-C
        var withCable = new SmartBuyDiagnosticsReport
        {
            UsbSnapshot =
            [
                new SmartBuyUsbDeviceEntry { InstanceId = @"USB\VID_1EA7&PID_0064\1", Class = "HIDClass", FriendlyName = "USB Input Device" },
                new SmartBuyUsbDeviceEntry { InstanceId = @"USB\VID_1234&PID_5678\2", Class = "HIDClass", FriendlyName = "Wired Mouse" }
            ]
        };
        var addedDiff = SmartBuyDiagnosticsReport.CompareWithBaseline(baseline, withCable);
        Assert.Single(addedDiff.AddedDevices);
        Assert.Equal(@"USB\VID_1234&PID_5678\2", addedDiff.AddedDevices[0].InstanceId);
        Assert.Contains("новые USB/HID-устройства", addedDiff.StatusText, StringComparison.OrdinalIgnoreCase);

        // Без базового снимка
        var noBase = SmartBuyDiagnosticsReport.CompareWithBaseline(null, withCable);
        Assert.False(noBase.HasBaseline);
    }

    [Fact]
    public async Task SmartBuyRushX14BatteryProvider_PollAndRunDiagnostics_AreSafeAndReadOnly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_rush_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new DiagnosticLogger(tempDir);
            var provider = new SmartBuyRushX14BatteryProvider(logger);

            var readings = await provider.PollAsync(CancellationToken.None);
            foreach (var r in readings)
            {
                Assert.Equal("SmartBuy RUSH X14 (SBM724AGK)", r.Name);
                Assert.Equal("SmartBuy", r.Manufacturer);
                if (r.Source == BatteryDataSource.None)
                {
                    Assert.Null(r.BatteryPercentage);
                    Assert.Equal("Модель обнаружена, но передача уровня заряда не поддерживается", r.Diagnostics);
                    Assert.Equal(30, r.Priority);
                }
            }

            var baseline = await provider.RunDiagnosticsAsync(null, CancellationToken.None);
            Assert.NotNull(baseline);
            Assert.NotEmpty(baseline.UsbSnapshot);

            var second = await provider.RunDiagnosticsAsync(baseline, CancellationToken.None);
            Assert.NotNull(second.UsbTypeCComparison);
            Assert.True(second.UsbTypeCComparison!.HasBaseline);

            if (baseline.IsDeviceFound)
            {
                Assert.Equal((ushort?)0x1EA7, baseline.VendorId);
                Assert.Equal((ushort?)0x0064, baseline.ProductId);
                Assert.NotEmpty(baseline.HidCollections);
                Assert.NotEmpty(baseline.ProbeChecks);
                Assert.True(File.Exists(logger.LogFilePath));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
