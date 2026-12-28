using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Хранит историю реальных изменений заряда и подключений (без выдуманных данных),
/// рассчитывает честную приблизительную оценку времени работы и экспортирует статистику в CSV/JSON.
/// </summary>
public sealed class BatteryAnalyticsService
{
    public const int MaxPointsPerDevice = 500;
    public const int MaxEventsPerDevice = 200;
    private static readonly TimeSpan PeriodicFlatSampleInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MinWindowForEstimate = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaxGapInSegment = TimeSpan.FromHours(12);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly Dictionary<string, DeviceHistoryLog> _logs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _lastConnected = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public void Load(IEnumerable<DeviceHistoryLog> initialLogs)
    {
        if (initialLogs is null)
            return;

        lock (_lock)
        {
            _logs.Clear();
            foreach (var log in initialLogs)
            {
                if (log is not null && !string.IsNullOrWhiteSpace(log.DeviceId))
                {
                    log.Points ??= [];
                    log.Events ??= [];
                    TrimList(log.Points, MaxPointsPerDevice);
                    TrimList(log.Events, MaxEventsPerDevice);
                    _logs[log.DeviceId] = log;
                }
            }
        }
    }

    /// <summary>
    /// Обновляет историю на основе свежего снимка устройств. Возвращает true, если данные изменились и их нужно сохранить.
    /// </summary>
    public bool RecordSnapshot(IReadOnlyCollection<DeviceInfo> devices, DateTimeOffset nowUtc)
    {
        bool changed = false;

        lock (_lock)
        {
            foreach (var device in devices)
            {
                if (device.IsHidden)
                    continue;

                if (!_logs.TryGetValue(device.Id, out var log))
                {
                    // Создаём запись только когда есть реальное подключение или реальный заряд
                    if (!device.IsConnected && !device.BatteryPercentage.HasValue)
                        continue;

                    log = new DeviceHistoryLog
                    {
                        DeviceId = device.Id,
                        DeviceName = device.DisplayName
                    };
                    _logs[device.Id] = log;
                }
                else if (!string.Equals(log.DeviceName, device.DisplayName, StringComparison.Ordinal))
                {
                    log.DeviceName = device.DisplayName;
                    changed = true;
                }

                // События подключения / отключения
                bool hasPrev = _lastConnected.TryGetValue(device.Id, out bool prevConnected);
                if (hasPrev && prevConnected != device.IsConnected)
                {
                    log.Events.Add(new ConnectionEventRecord
                    {
                        TimestampUtc = nowUtc,
                        IsConnected = device.IsConnected,
                        BatteryPercentage = device.IsConnected ? device.BatteryPercentage : device.LastKnownPercentage
                    });
                    TrimList(log.Events, MaxEventsPerDevice);
                    changed = true;
                }
                else if (!hasPrev && device.IsConnected)
                {
                    var lastEv = log.Events.LastOrDefault();
                    if (lastEv is null || !lastEv.IsConnected || (nowUtc - lastEv.TimestampUtc) > TimeSpan.FromMinutes(10))
                    {
                        log.Events.Add(new ConnectionEventRecord
                        {
                            TimestampUtc = nowUtc,
                            IsConnected = true,
                            BatteryPercentage = device.BatteryPercentage
                        });
                        TrimList(log.Events, MaxEventsPerDevice);
                        changed = true;
                    }
                }
                _lastConnected[device.Id] = device.IsConnected;

                // Точки заряда — только при реальном живом показании %
                if (device.IsConnected && device.BatteryPercentage.HasValue)
                {
                    int pct = Math.Clamp(device.BatteryPercentage.Value, 0, 100);
                    var lastPt = log.Points.LastOrDefault();
                    bool shouldAppend = lastPt is null ||
                                        lastPt.Percentage != pct ||
                                        lastPt.ChargingState != device.ChargingState ||
                                        (nowUtc - lastPt.TimestampUtc) >= PeriodicFlatSampleInterval;

                    if (shouldAppend)
                    {
                        log.Points.Add(new BatteryHistoryPoint
                        {
                            TimestampUtc = nowUtc,
                            Percentage = pct,
                            ChargingState = device.ChargingState
                        });
                        TrimList(log.Points, MaxPointsPerDevice);
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }

    public List<DeviceHistoryLog> GetAllLogsSnapshot()
    {
        lock (_lock)
        {
            return _logs.Values
                .Select(l => new DeviceHistoryLog
                {
                    DeviceId = l.DeviceId,
                    DeviceName = l.DeviceName,
                    Points = l.Points.ToList(),
                    Events = l.Events.ToList()
                })
                .ToList();
        }
    }

    public DeviceHistoryLog? GetLogSnapshot(string deviceId)
    {
        lock (_lock)
        {
            if (!_logs.TryGetValue(deviceId, out var l))
                return null;

            return new DeviceHistoryLog
            {
                DeviceId = l.DeviceId,
                DeviceName = l.DeviceName,
                Points = l.Points.ToList(),
                Events = l.Events.ToList()
            };
        }
    }

    public void RemoveDevice(string deviceId)
    {
        lock (_lock)
        {
            _logs.Remove(deviceId);
            _lastConnected.Remove(deviceId);
        }
    }

    public BatteryRuntimeEstimate EstimateRuntime(string deviceId, int? currentPercentage, ChargingState currentCharging)
    {
        if (!currentPercentage.HasValue)
            return new BatteryRuntimeEstimate { ReasonCode = "no_battery_data" };

        if (currentCharging is ChargingState.Charging or ChargingState.Wired)
            return new BatteryRuntimeEstimate { ReasonCode = "charging" };

        List<BatteryHistoryPoint> points;
        lock (_lock)
        {
            if (!_logs.TryGetValue(deviceId, out var log) || log.Points.Count < 2)
                return new BatteryRuntimeEstimate { SampleCount = _logs.TryGetValue(deviceId, out var l) ? l.Points.Count : 0, ReasonCode = "insufficient_data" };

            points = log.Points.ToList();
        }

        return ComputeEstimateFromPoints(points, currentPercentage.Value);
    }

    public static BatteryRuntimeEstimate ComputeEstimateFromPoints(IReadOnlyList<BatteryHistoryPoint> points, int currentPercentage)
    {
        if (points.Count < 2)
            return new BatteryRuntimeEstimate { SampleCount = points.Count, ReasonCode = "insufficient_data" };

        // Идём назад по последнему непрерывному участку разряда
        var segment = new List<BatteryHistoryPoint>();
        for (int i = points.Count - 1; i >= 0; i--)
        {
            var pt = points[i];
            if (pt.ChargingState is ChargingState.Charging or ChargingState.Wired)
                break;

            if (segment.Count > 0)
            {
                var newer = segment[^1];
                if (newer.TimestampUtc - pt.TimestampUtc > MaxGapInSegment)
                    break;

                // Если заряд заметно вырос — значит, устройство заряжали или меняли батарейки
                if (newer.Percentage - pt.Percentage >= 5)
                    break;
            }

            segment.Add(pt);
        }

        if (segment.Count < 2)
            return new BatteryRuntimeEstimate { SampleCount = segment.Count, ReasonCode = "insufficient_data" };

        var oldest = segment[^1];
        var newest = segment[0];
        var elapsed = newest.TimestampUtc - oldest.TimestampUtc;
        int drop = oldest.Percentage - newest.Percentage;

        if (elapsed < MinWindowForEstimate || drop < 2)
        {
            return new BatteryRuntimeEstimate
            {
                SampleCount = segment.Count,
                WindowDuration = elapsed,
                ReasonCode = "insufficient_drop"
            };
        }

        double drainRatePerHour = drop / elapsed.TotalHours;
        if (drainRatePerHour <= 0.01)
        {
            return new BatteryRuntimeEstimate
            {
                SampleCount = segment.Count,
                WindowDuration = elapsed,
                ReasonCode = "insufficient_drop"
            };
        }

        double remainingHours = Math.Clamp(currentPercentage / drainRatePerHour, 0.0, 2000.0);
        return new BatteryRuntimeEstimate
        {
            IsReliable = true,
            EstimatedRemaining = TimeSpan.FromHours(remainingHours),
            DrainRatePercentPerHour = Math.Round(drainRatePerHour, 2),
            SampleCount = segment.Count,
            WindowDuration = elapsed,
            ReasonCode = "ok"
        };
    }

    public static (List<BatteryHistoryPoint> Points, List<ConnectionEventRecord> Events) FilterByRange(
        DeviceHistoryLog log,
        HistoryTimeRange range,
        DateTimeOffset nowUtc)
    {
        if (range == HistoryTimeRange.All)
            return (log.Points.ToList(), log.Events.ToList());

        var cutoff = range switch
        {
            HistoryTimeRange.Day => nowUtc.AddDays(-1),
            HistoryTimeRange.Week => nowUtc.AddDays(-7),
            HistoryTimeRange.Month => nowUtc.AddDays(-30),
            _ => DateTimeOffset.MinValue
        };

        return (
            log.Points.Where(p => p.TimestampUtc >= cutoff).ToList(),
            log.Events.Where(e => e.TimestampUtc >= cutoff).ToList()
        );
    }

    public static string ExportToCsv(IReadOnlyCollection<DeviceHistoryLog> logs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("RecordType,DeviceId,DeviceName,TimestampLocal,TimestampUtc,Percentage,ChargingState,IsConnected");

        foreach (var log in logs)
        {
            foreach (var p in log.Points.OrderBy(p => p.TimestampUtc))
            {
                sb.Append("Battery,")
                  .Append(EscapeCsv(log.DeviceId)).Append(',')
                  .Append(EscapeCsv(log.DeviceName)).Append(',')
                  .Append(EscapeCsv(p.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
                  .Append(EscapeCsv(p.TimestampUtc.ToString("O", CultureInfo.InvariantCulture))).Append(',')
                  .Append(p.Percentage.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.ChargingState).Append(',')
                  .Append("True")
                  .AppendLine();
            }

            foreach (var e in log.Events.OrderBy(e => e.TimestampUtc))
            {
                sb.Append("Connection,")
                  .Append(EscapeCsv(log.DeviceId)).Append(',')
                  .Append(EscapeCsv(log.DeviceName)).Append(',')
                  .Append(EscapeCsv(e.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
                  .Append(EscapeCsv(e.TimestampUtc.ToString("O", CultureInfo.InvariantCulture))).Append(',')
                  .Append(e.BatteryPercentage?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
                  .Append(',')
                  .Append(e.IsConnected ? "True" : "False")
                  .AppendLine();
            }
        }

        return sb.ToString();
    }

    public static string ExportToJson(IReadOnlyCollection<DeviceHistoryLog> logs) =>
        JsonSerializer.Serialize(new
        {
            exportedUtc = DateTimeOffset.UtcNow,
            devices = logs
        }, JsonOptions);

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        // Нейтрализация CSV formula injection (Excel / Calc / Sheets).
        char first = value[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";

        return value;
    }

    private static void TrimList<T>(List<T> list, int maxItems)
    {
        if (list.Count > maxItems)
            list.RemoveRange(0, list.Count - maxItems);
    }
}
