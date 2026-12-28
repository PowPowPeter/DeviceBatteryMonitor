using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Providers;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class SmartBuyTests
{
    [Fact]
    public void MatchesTargetDevice_MatchesOnly1EA7_0064()
    {
        Assert.True(SmartBuyBatteryProvider.MatchesTargetDevice(0x1EA7, 0x0064));
        Assert.False(SmartBuyBatteryProvider.MatchesTargetDevice(0x1EA7, 0x0066));
        Assert.False(SmartBuyBatteryProvider.MatchesTargetDevice(0x046D, 0x0064));
        Assert.False(SmartBuyBatteryProvider.MatchesTargetDevice(0x3554, 0xFA09));
    }

    [Fact]
    public void IsStandardBatteryUsage_IdentifiesBatteryStrengthAndBatterySystem()
    {
        Assert.True(SmartBuyBatteryProvider.IsStandardBatteryUsage(0x0006, 0x0020));
        Assert.True(SmartBuyBatteryProvider.IsStandardBatteryUsage(0x0085, 0x0065));
        Assert.True(SmartBuyBatteryProvider.IsStandardBatteryUsage(0x0085, 0x0066));

        Assert.False(SmartBuyBatteryProvider.IsStandardBatteryUsage(0xFFB5, 0x0002));
        Assert.False(SmartBuyBatteryProvider.IsStandardBatteryUsage(0x0001, 0x0030));
        Assert.False(SmartBuyBatteryProvider.IsStandardBatteryUsage(0x0085, 0x0029));
    }

    [Fact]
    public void IsVendorB5Collection_MatchesExactSmartBuyDescriptor()
    {
        Assert.True(SmartBuyBatteryProvider.IsVendorB5Collection(0xFFB5, 0x0001, 8, 8, 0));

        Assert.False(SmartBuyBatteryProvider.IsVendorB5Collection(0xFFB5, 0x0001, 8, 8, 8));
        Assert.False(SmartBuyBatteryProvider.IsVendorB5Collection(0xFF00, 0x0001, 8, 8, 0));
        Assert.False(SmartBuyBatteryProvider.IsVendorB5Collection(0xFFB5, 0x0002, 8, 8, 0));
        Assert.False(SmartBuyBatteryProvider.IsVendorB5Collection(0xFFB5, 0x0001, 7, 0, 0));
    }

    [Fact]
    public void BuildDeviceId_MatchesHidStandardFallbackFormat()
    {
        var container = Guid.Parse("846734d7-bf32-11f1-80d1-806e6f6e6963");
        Assert.Equal("usb-rx:846734d7bf3211f180d1806e6f6e6963",
            SmartBuyBatteryProvider.BuildDeviceId(container, 0x1EA7, 0x0064));

        Assert.Equal("usb-rx:1EA7:0064",
            SmartBuyBatteryProvider.BuildDeviceId(null, 0x1EA7, 0x0064));
        Assert.Equal("usb-rx:1EA7:0064",
            SmartBuyBatteryProvider.BuildDeviceId(Guid.Empty, 0x1EA7, 0x0064));
    }

    [Theory]
    [InlineData(new byte[] { 0xB5, 0x05, 0x94, 0x04, 0x00, 0x00, 0x40, 0x00 })]
    [InlineData(new byte[] { 0xB5, 0x05, 0x94, 0x04, 0x00, 0x00, 0x55, 0x00 })]
    [InlineData(new byte[] { 0xB5, 0x67, 0x01, 0x00, 0x00, 0x00, 0x50, 0x00 })]
    [InlineData(new byte[] { 0xB5, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x01, 0x05, 0x94, 0x04, 0x00, 0x00, 0x40, 0x00 })]
    [InlineData(new byte[] { 0xB5, 0x05 })]
    public void EvaluateB5FrameSafely_NeverFabricatesPercentage(byte[] frame)
    {
        int? result = SmartBuyBatteryProvider.EvaluateB5FrameSafely(frame, out string reason);
        Assert.Null(result);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void CreateUnsupportedReading_HasExactRussianDiagnosticsAndNoPercentage()
    {
        var container = Guid.NewGuid();
        var reading = SmartBuyBatteryProvider.CreateUnsupportedReading(
            SmartBuyBatteryProvider.BuildDeviceId(container, 0x1EA7, 0x0064),
            container,
            "2.4G Mouse",
            null,
            DeviceCategory.Mouse,
            0x1EA7,
            0x0064);

        Assert.Equal($"usb-rx:{container:N}", reading.Id);
        Assert.Equal(25, reading.Priority);
        Assert.Null(reading.BatteryPercentage);
        Assert.Equal(BatteryDataSource.None, reading.Source);
        Assert.Equal(ConnectionKind.UsbReceiver, reading.ConnectionKind);
        Assert.Equal(DeviceCategory.Mouse, reading.CategoryHint);
        Assert.True(reading.IsConnected);
        Assert.Equal("Эта модель пока не поддерживается", reading.Diagnostics);
    }

    [Fact]
    public void DeviceAggregator_HigherPriorityDiagnosticsOverridesLowerPriority_RegardlessOfOrder()
    {
        var container = Guid.NewGuid();
        string sharedId = $"usb-rx:{container:N}";
        var aggregator = new DeviceAggregator();
        var now = DateTimeOffset.UtcNow;

        var low = new BatteryReading
        {
            Id = sharedId,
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

        var high = SmartBuyBatteryProvider.CreateUnsupportedReading(
            sharedId,
            container,
            "2.4G Mouse",
            null,
            DeviceCategory.Mouse,
            0x1EA7,
            0x0064);

        // Порядок 1: сначала низкий приоритет, затем высокий (включая сценарий с разными Id, но общим ContainerId)
        var lowDifferentId = new BatteryReading
        {
            Id = "usb-rx:other",
            ContainerId = container,
            Name = "2.4G Mouse",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = null,
            Source = BatteryDataSource.None,
            Priority = 10,
            VendorId = 0x1EA7,
            ProductId = 0x0064,
            Diagnostics = "Низкоприоритетная диагностика"
        };

        var mergedLowFirst = aggregator.Aggregate([lowDifferentId, high], [], null, now);
        Assert.Single(mergedLowFirst);
        Assert.Null(mergedLowFirst[0].BatteryPercentage);
        Assert.Equal("Эта модель пока не поддерживается", mergedLowFirst[0].Diagnostics);

        // Порядок 2: сначала высокий приоритет, затем низкий
        var mergedHighFirst = aggregator.Aggregate([high, low], [], null, now);
        Assert.Single(mergedHighFirst);
        Assert.Null(mergedHighFirst[0].BatteryPercentage);
        Assert.Equal("Эта модель пока не поддерживается", mergedHighFirst[0].Diagnostics);

        // Порядок 3: низкий приоритет в списке первым с тем же Id и уже существующей записью в storedRecords
        var stored = new[]
        {
            new StoredDeviceRecord { Id = sharedId, OriginalName = "2.4G Mouse", VendorId = 0x1EA7, ProductId = 0x0064 }
        };
        var mergedWithStored = aggregator.Aggregate([low, high], stored, null, now);
        Assert.Single(mergedWithStored);
        Assert.Equal("Эта модель пока не поддерживается", mergedWithStored[0].Diagnostics);
    }

    [Fact]
    public void DeviceAggregator_EqualPriorityDiagnostics_KeepsFirst()
    {
        var aggregator = new DeviceAggregator();
        var now = DateTimeOffset.UtcNow;

        var first = new BatteryReading
        {
            Id = "usb-rx:same",
            Name = "2.4G Mouse",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            Source = BatteryDataSource.None,
            Priority = 10,
            Diagnostics = "Первое сообщение"
        };

        var second = new BatteryReading
        {
            Id = "usb-rx:same",
            Name = "2.4G Mouse",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            Source = BatteryDataSource.None,
            Priority = 10,
            Diagnostics = "Второе сообщение"
        };

        var merged = aggregator.Aggregate([first, second], [], null, now);
        Assert.Single(merged);
        Assert.Equal("Первое сообщение", merged[0].Diagnostics);
    }

    [Fact]
    public void DeviceAggregator_BatteryReadingOverridesUnsupportedDiagnostics()
    {
        var container = Guid.NewGuid();
        string sharedId = $"usb-rx:{container:N}";
        var aggregator = new DeviceAggregator();
        var now = DateTimeOffset.UtcNow;

        var unsupported = SmartBuyBatteryProvider.CreateUnsupportedReading(
            sharedId, container, "2.4G Mouse", null, DeviceCategory.Mouse, 0x1EA7, 0x0064);

        var live = new BatteryReading
        {
            Id = sharedId,
            ContainerId = container,
            Name = "2.4G Mouse",
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = 75,
            Source = BatteryDataSource.HidStandard,
            Priority = 80,
            VendorId = 0x1EA7,
            ProductId = 0x0064
        };

        var merged = aggregator.Aggregate([unsupported, live], [], null, now);
        Assert.Single(merged);
        Assert.Equal(75, merged[0].BatteryPercentage);
        Assert.Equal(BatteryDataSource.HidStandard, merged[0].Source);
        Assert.Null(merged[0].Diagnostics);
    }

    [Fact]
    public void DiagnosticLogger_WritesStructuredEntriesAndRotates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_diag_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new DiagnosticLogger(tempDir, maxFileBytes: 4096, maxArchiveFiles: 2);
            logger.LogDeviceCollection(
                "SmartBuy",
                0x1EA7,
                0x0064,
                0x0200,
                "2.4G Mouse",
                null,
                Guid.Parse("846734d7-bf32-11f1-80d1-806e6f6e6963"),
                @"HID\VID_1EA7&PID_0064&COL01",
                0xFFB5,
                0x0001,
                8,
                8,
                0,
                ["IN RID=0xB5 UP=0xFFB5 U=0x0002 Bits=8x7 Log=0..255"]);
            logger.LogProbeOutcome("SmartBuy", 0x1EA7, 0x0064, "FFB5:0001/B5", false, "unsupported");

            Assert.True(File.Exists(logger.LogFilePath));
            string content = File.ReadAllText(logger.LogFilePath);
            Assert.Contains("VID=0x1EA7 PID=0x0064", content);
            Assert.Contains("UsagePage=0xFFB5 Usage=0x0001", content);
            Assert.Contains("InLen=8 OutLen=8 FeatLen=0", content);
            Assert.Contains("Status=UNSUPPORTED", content);

            // Записываем достаточно строк, чтобы сработала ротация.
            for (int i = 0; i < 40; i++)
                logger.LogInfo("RotationTest", new string('A', 200) + $" #{i}");

            Assert.True(File.Exists(logger.LogFilePath));
            Assert.True(File.Exists(logger.LogFilePath + ".1"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SmartBuyBatteryProvider_PollAsync_IsSafeAndNeverFabricatesPercentage()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "dbm_sb_poll_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new DiagnosticLogger(tempDir);
            var provider = new SmartBuyBatteryProvider(logger);
            var readings = await provider.PollAsync(CancellationToken.None);

            foreach (var r in readings)
            {
                Assert.Equal((ushort?)0x1EA7, r.VendorId);
                Assert.Equal((ushort?)0x0064, r.ProductId);
                Assert.StartsWith("usb-rx:", r.Id, StringComparison.OrdinalIgnoreCase);

                if (r.Source == BatteryDataSource.None)
                {
                    Assert.Null(r.BatteryPercentage);
                    Assert.Equal("Эта модель пока не поддерживается", r.Diagnostics);
                    Assert.Equal(25, r.Priority);
                }
            }

            if (readings.Count > 0)
            {
                Assert.True(File.Exists(logger.LogFilePath));
                string log = File.ReadAllText(logger.LogFilePath);
                Assert.Contains("VID=0x1EA7 PID=0x0064", log);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
