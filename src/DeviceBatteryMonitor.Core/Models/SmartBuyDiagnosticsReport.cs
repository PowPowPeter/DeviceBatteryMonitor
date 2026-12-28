using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DeviceBatteryMonitor.Core.Models;

/// <summary>
/// Структурированный read-only диагностический отчёт для мыши SmartBuy RUSH X14 (SBM724AGK).
/// Экспортируется в TXT и JSON и поддерживает сравнение базового беспроводного снимка со снимком при подключении USB Type-C.
/// </summary>
public sealed class SmartBuyDiagnosticsReport
{
    public string Model { get; init; } = "SmartBuy RUSH X14";
    public string FactoryCode { get; init; } = "SBM724AGK";
    public string Sku { get; init; } = "3044564233";
    public string ConnectionMode { get; init; } = "2.4 GHz Wireless (USB-ресивер)";
    public string? ChipsetHint { get; init; }
    public string? SensorHint { get; init; } = "S201B (Instant)";

    public bool IsDeviceFound { get; init; }
    public ushort? VendorId { get; init; }
    public ushort? ProductId { get; init; }
    public ushort? BcdVersion { get; init; }
    public Guid? ContainerId { get; init; }
    public string? InstanceId { get; init; }
    public string? ParentInstanceId { get; init; }
    public string? ProductString { get; init; }
    public string? ManufacturerString { get; init; }
    public string? SerialString { get; init; }
    public List<string> UsbIndexedStrings { get; init; } = [];
    public string? BusReportedDesc { get; init; }
    public string? PnpManufacturer { get; init; }
    public string? DeviceDesc { get; init; }
    public string? DriverInf { get; init; }

    public List<SmartBuyHidCollectionInfo> HidCollections { get; init; } = [];

    public string ReportDescriptorStatus { get; init; } = "Не проверено";
    public string? ReportDescriptorHex { get; init; }
    public string? ReportDescriptorNote { get; init; }

    public List<SmartBuyProbeCheck> ProbeChecks { get; init; } = [];

    public bool HasBatteryData { get; init; }
    public int? BatteryPercentage { get; init; }
    public string? BatterySourceLabel { get; init; }
    public string ReasonNoBattery { get; init; } = "Модель обнаружена, но передача уровня заряда не поддерживается";

    public List<SmartBuyUsbDeviceEntry> UsbSnapshot { get; init; } = [];
    public SmartBuyUsbComparisonResult? UsbTypeCComparison { get; set; }

    public DateTimeOffset GeneratedUtc { get; init; } = DateTimeOffset.UtcNow;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string ToJsonReport() => JsonSerializer.Serialize(this, JsonOptions);

    public string ToTextReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Диагностика SmartBuy RUSH X14 (SBM724AGK) ===");
        sb.AppendLine($"Время (UTC): {GeneratedUtc:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"Модель: {Model}");
        sb.AppendLine($"Заводской код: {FactoryCode}");
        sb.AppendLine($"Артикул (SKU): {Sku}");
        sb.AppendLine($"Режим подключения: {ConnectionMode}");
        sb.AppendLine($"Устройство обнаружено: {(IsDeviceFound ? "Да" : "Нет")}");

        if (VendorId.HasValue && ProductId.HasValue)
            sb.AppendLine($"VID/PID: 0x{VendorId.Value:X4}:0x{ProductId.Value:X4} (BCD Ver: {(BcdVersion.HasValue ? $"0x{BcdVersion.Value:X4}" : "—")})");
        if (ContainerId.HasValue && ContainerId.Value != Guid.Empty)
            sb.AppendLine($"ContainerId: {ContainerId.Value:D}");
        if (!string.IsNullOrWhiteSpace(InstanceId))
            sb.AppendLine($"InstanceId: {InstanceId}");
        if (!string.IsNullOrWhiteSpace(ParentInstanceId))
            sb.AppendLine($"ParentInstanceId: {ParentInstanceId}");
        if (!string.IsNullOrWhiteSpace(ChipsetHint))
            sb.AppendLine($"Чипсет приёмника (USB strings): {ChipsetHint}");
        if (!string.IsNullOrWhiteSpace(SensorHint))
            sb.AppendLine($"Сенсор (спецификация): {SensorHint}");
        if (!string.IsNullOrWhiteSpace(ProductString))
            sb.AppendLine($"USB Product String: {ProductString}");
        if (!string.IsNullOrWhiteSpace(ManufacturerString))
            sb.AppendLine($"USB Manufacturer String: {ManufacturerString}");
        if (!string.IsNullOrWhiteSpace(SerialString))
            sb.AppendLine($"USB Serial String: {SerialString}");
        if (UsbIndexedStrings.Count > 0)
            sb.AppendLine($"USB Indexed Strings: {string.Join(", ", UsbIndexedStrings)}");
        if (!string.IsNullOrWhiteSpace(BusReportedDesc))
            sb.AppendLine($"Bus Reported Desc: {BusReportedDesc}");
        if (!string.IsNullOrWhiteSpace(PnpManufacturer))
            sb.AppendLine($"PnP Manufacturer: {PnpManufacturer}");
        if (!string.IsNullOrWhiteSpace(DeviceDesc))
            sb.AppendLine($"Device Desc: {DeviceDesc}");
        if (!string.IsNullOrWhiteSpace(DriverInf))
            sb.AppendLine($"Driver INF: {DriverInf}");

        sb.AppendLine();
        sb.AppendLine("--- Итог по заряду батареи ---");
        if (HasBatteryData && BatteryPercentage.HasValue)
            sb.AppendLine($"Заряд: {BatteryPercentage.Value}% (источник: {BatterySourceLabel ?? "—"})");
        else
            sb.AppendLine($"Заряд: недоступен ({ReasonNoBattery})");

        sb.AppendLine();
        sb.AppendLine($"--- HID-интерфейсы и коллекции ({HidCollections.Count}) ---");
        foreach (var col in HidCollections)
        {
            sb.AppendLine($"• {col.InstanceId ?? col.Path ?? "HID"}");
            sb.AppendLine($"  UsagePage=0x{col.UsagePage:X4} Usage=0x{col.Usage:X4} | In={col.InputReportByteLength} Out={col.OutputReportByteLength} Feat={col.FeatureReportByteLength}");
            if (col.ReportIds.Count > 0)
                sb.AppendLine($"  ReportIDs: {string.Join(", ", col.ReportIds.Select(id => $"0x{id:X2}"))}");
            if (col.LinkCollections.Count > 0)
                sb.AppendLine($"  LinkCollections: {string.Join("; ", col.LinkCollections)}");
            if (col.ValueCaps.Count > 0)
                sb.AppendLine($"  ValueCaps: {string.Join("; ", col.ValueCaps)}");
            if (col.ButtonCaps.Count > 0)
                sb.AppendLine($"  ButtonCaps: {string.Join("; ", col.ButtonCaps)}");
            if (!string.IsNullOrWhiteSpace(col.Error))
                sb.AppendLine($"  Ошибка: {col.Error}");
        }

        sb.AppendLine();
        sb.AppendLine("--- HID Report Descriptor ---");
        sb.AppendLine($"Статус: {ReportDescriptorStatus}");
        if (!string.IsNullOrWhiteSpace(ReportDescriptorNote))
            sb.AppendLine($"Примечание: {ReportDescriptorNote}");
        if (!string.IsNullOrWhiteSpace(ReportDescriptorHex))
            sb.AppendLine($"Hex: {ReportDescriptorHex}");

        sb.AppendLine();
        sb.AppendLine($"--- Проверки протоколов батареи (read-only, {ProbeChecks.Count}) ---");
        foreach (var check in ProbeChecks)
        {
            string supp = check.Supported ? "Поддерживается" : "Нет";
            sb.AppendLine($"• [{supp}] {check.Name}: {check.Result}");
            if (!string.IsNullOrWhiteSpace(check.Details))
                sb.AppendLine($"  {check.Details}");
        }

        if (UsbTypeCComparison is not null)
        {
            sb.AppendLine();
            sb.AppendLine("--- Сравнение с базовым снимком (USB Type-C) ---");
            sb.AppendLine($"Статус: {UsbTypeCComparison.StatusText}");
            if (UsbTypeCComparison.AddedDevices.Count > 0)
            {
                sb.AppendLine("Добавленные устройства:");
                foreach (var d in UsbTypeCComparison.AddedDevices)
                    sb.AppendLine($"  + [{d.Class ?? "?"}] {d.FriendlyName ?? "—"} ({d.InstanceId})");
            }
            if (UsbTypeCComparison.RemovedDevices.Count > 0)
            {
                sb.AppendLine("Отключённые устройства:");
                foreach (var d in UsbTypeCComparison.RemovedDevices)
                    sb.AppendLine($"  - [{d.Class ?? "?"}] {d.FriendlyName ?? "—"} ({d.InstanceId})");
            }
        }

        return sb.ToString();
    }

    public static SmartBuyUsbComparisonResult CompareWithBaseline(
        SmartBuyDiagnosticsReport? baseline,
        SmartBuyDiagnosticsReport current)
    {
        if (baseline is null)
        {
            return new SmartBuyUsbComparisonResult
            {
                HasBaseline = false,
                StatusText = "Базовый беспроводной снимок не сохранён — сначала сохраните снимок до подключения кабеля USB Type-C."
            };
        }

        var baseSet = baseline.UsbSnapshot
            .ToDictionary(d => d.InstanceId, StringComparer.OrdinalIgnoreCase);
        var currSet = current.UsbSnapshot
            .ToDictionary(d => d.InstanceId, StringComparer.OrdinalIgnoreCase);

        var added = current.UsbSnapshot
            .Where(d => !baseSet.ContainsKey(d.InstanceId))
            .OrderBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var removed = baseline.UsbSnapshot
            .Where(d => !currSet.ContainsKey(d.InstanceId))
            .OrderBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string status;
        if (added.Count == 0 && removed.Count == 0)
        {
            status = "Новых USB/HID-устройств не появилось — кабель USB Type-C используется только для зарядки (проводной режим передачи данных не обнаружен).";
        }
        else if (added.Count > 0)
        {
            status = $"Обнаружены новые USB/HID-устройства (+{added.Count}, -{removed.Count}). Проверьте список ниже, чтобы определить, появился ли проводной интерфейс мыши.";
        }
        else
        {
            status = $"Новых USB/HID-устройств не появилось; отключено: {removed.Count}.";
        }

        return new SmartBuyUsbComparisonResult
        {
            HasBaseline = true,
            AddedDevices = added,
            RemovedDevices = removed,
            StatusText = status
        };
    }
}

public sealed class SmartBuyHidCollectionInfo
{
    public string? Path { get; init; }
    public string? InstanceId { get; init; }
    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }
    public ushort InputReportByteLength { get; init; }
    public ushort OutputReportByteLength { get; init; }
    public ushort FeatureReportByteLength { get; init; }
    public List<byte> ReportIds { get; init; } = [];
    public List<string> LinkCollections { get; init; } = [];
    public List<string> ValueCaps { get; init; } = [];
    public List<string> ButtonCaps { get; init; } = [];
    public string? Error { get; init; }
}

public sealed class SmartBuyProbeCheck
{
    public required string Name { get; init; }
    public bool Supported { get; init; }
    public required string Result { get; init; }
    public string? Details { get; init; }
}

public sealed class SmartBuyUsbDeviceEntry
{
    public required string InstanceId { get; init; }
    public string? Class { get; init; }
    public string? FriendlyName { get; init; }
    public string? Manufacturer { get; init; }
    public ushort? VendorId { get; init; }
    public ushort? ProductId { get; init; }
    public bool IsPresent { get; init; } = true;
}

public sealed class SmartBuyUsbComparisonResult
{
    public bool HasBaseline { get; init; }
    public List<SmartBuyUsbDeviceEntry> AddedDevices { get; init; } = [];
    public List<SmartBuyUsbDeviceEntry> RemovedDevices { get; init; } = [];
    public required string StatusText { get; init; }
}
