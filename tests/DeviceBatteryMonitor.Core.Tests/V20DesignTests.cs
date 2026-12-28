using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Xunit;

namespace DeviceBatteryMonitor.Core.Tests;

public class V20DesignTests
{
    [Fact]
    public void BatteryAnalytics_FiltersByDayWeekMonthAll()
    {
        var now = new DateTimeOffset(2026, 12, 28, 22, 0, 0, TimeSpan.Zero);
        var log = new DeviceHistoryLog
        {
            DeviceId = "bt:1",
            DeviceName = "HOCO EW200",
            Points =
            [
                new BatteryHistoryPoint { TimestampUtc = now.AddDays(-60), Percentage = 90 },
                new BatteryHistoryPoint { TimestampUtc = now.AddDays(-15), Percentage = 80 },
                new BatteryHistoryPoint { TimestampUtc = now.AddDays(-3), Percentage = 70 },
                new BatteryHistoryPoint { TimestampUtc = now.AddHours(-4), Percentage = 60 }
            ],
            Events =
            [
                new ConnectionEventRecord { TimestampUtc = now.AddDays(-10), IsConnected = true },
                new ConnectionEventRecord { TimestampUtc = now.AddHours(-2), IsConnected = true }
            ]
        };

        var day = BatteryAnalyticsService.FilterByRange(log, HistoryTimeRange.Day, now);
        Assert.Single(day.Points);
        Assert.Single(day.Events);

        var week = BatteryAnalyticsService.FilterByRange(log, HistoryTimeRange.Week, now);
        Assert.Equal(2, week.Points.Count);

        var month = BatteryAnalyticsService.FilterByRange(log, HistoryTimeRange.Month, now);
        Assert.Equal(3, month.Points.Count);

        var all = BatteryAnalyticsService.FilterByRange(log, HistoryTimeRange.All, now);
        Assert.Equal(4, all.Points.Count);
        Assert.Equal(2, all.Events.Count);
    }

    [Fact]
    public void LowBatteryAlertTracker_EmitsDataUnavailableOnceWhenEnabled()
    {
        var tracker = new LowBatteryAlertTracker();
        var settings = new AppSettings { NotifyOnDataUnavailable = true, NotifyOnLowBattery = false };
        var dev = new DeviceInfo
        {
            Id = "usb-rx:1",
            OriginalName = "SmartBuy RUSH X14",
            IsConnected = true,
            BatteryPercentage = null,
            Diagnostics = "Модель обнаружена, но передача уровня заряда не поддерживается"
        };

        var first = tracker.Evaluate([dev], settings);
        Assert.Single(first);
        Assert.Equal(AlertKind.DataUnavailable, first[0].Kind);

        Assert.Empty(tracker.Evaluate([dev], settings));
    }

    [Fact]
    public void DiagnosticLogger_ReadRecentLines_ReturnsLatestFirst()
    {
        string temp = Path.Combine(Path.GetTempPath(), "dbm_log_" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new DiagnosticLogger(temp);
            logger.LogInfo("Test", "First");
            logger.LogWarning("Test", "Second");
            var lines = logger.ReadRecentLines(5);
            Assert.Equal(2, lines.Count);
            Assert.Contains("Second", lines[0]);
            Assert.Contains("First", lines[1]);
        }
        finally
        {
            if (Directory.Exists(temp))
                Directory.Delete(temp, recursive: true);
        }
    }
}
