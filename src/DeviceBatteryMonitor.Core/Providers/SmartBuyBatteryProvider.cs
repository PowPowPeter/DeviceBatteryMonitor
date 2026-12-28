using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using DeviceBatteryMonitor.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Безопасный строго read-only провайдер для 2.4GHz USB-приёмников с VID=0x1EA7 / PID=0x0064
/// (SmartBuy, Sharkoon и OEM-модели на аналогичном чипсете).
/// Никогда не отправляет SetFeature / WriteFile / управляющие команды и никогда не выдумывает проценты заряда.
/// </summary>
public sealed class SmartBuyBatteryProvider : IBatteryProvider
{
    public string Name => "SmartBuy 2.4G HID";

    public const ushort TargetVendorId = 0x1EA7;
    public const ushort TargetProductId = 0x0064;

    public const ushort UsagePageGenericDeviceControls = 0x0006;
    public const ushort UsageBatteryStrength = 0x0020;
    public const ushort UsagePageBatterySystem = 0x0085;
    public const ushort UsageAbsoluteStateOfCharge = 0x0065;
    public const ushort UsageRelativeStateOfCharge = 0x0066;

    public const ushort UsagePageGenericDesktop = 0x0001;
    public const ushort UsageMouse = 0x0002;

    public const ushort VendorUsagePage = 0xFFB5;
    public const ushort VendorUsage = 0x0001;
    public const byte VendorReportId = 0xB5;
    public const ushort VendorExpectedReportLength = 8;

    public const int FallbackPriority = 25;
    public const int LiveBatteryPriority = 85;
    public const string UnsupportedDiagnosticsMessage = "Эта модель пока не поддерживается";

    private const string LogCategory = "SmartBuy";

    private readonly DiagnosticLogger _logger;
    private readonly ConcurrentDictionary<string, string> _lastLoggedSignature = new(StringComparer.OrdinalIgnoreCase);

    public SmartBuyBatteryProvider()
        : this(DiagnosticLogger.Default)
    {
    }

    public SmartBuyBatteryProvider(DiagnosticLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<BatteryReading>>(() =>
        {
            var readings = new List<BatteryReading>();
            try
            {
                HidNative.HidD_GetHidGuid(out Guid hidGuid);
                IntPtr hDevInfo = SetupApiNative.SetupDiGetClassDevsW(
                    ref hidGuid,
                    null,
                    IntPtr.Zero,
                    SetupApiNative.DIGCF_PRESENT | SetupApiNative.DIGCF_DEVICEINTERFACE);

                if (hDevInfo == IntPtr.Zero || hDevInfo == SetupApiNative.InvalidHandleValue)
                    return readings;

                try
                {
                    var groups = CollectTargetDevices(hDevInfo, ref hidGuid, cancellationToken);
                    foreach (var group in groups.Values)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var reading = EvaluateDeviceGroup(group);
                        if (reading is not null)
                            readings.Add(reading);
                    }
                }
                finally
                {
                    SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(LogCategory, "Ошибка опроса HID-приёмника VID_1EA7 PID_0064", ex);
            }

            return readings;
        }, cancellationToken);
    }

    private Dictionary<string, DeviceGroup> CollectTargetDevices(
        IntPtr hDevInfo,
        ref Guid hidGuid,
        CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, DeviceGroup>(StringComparer.OrdinalIgnoreCase);
        var ifData = new SetupApiNative.SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDeviceInterfaceData>() };
        uint index = 0;

        while (SetupApiNative.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifData))
        {
            index++;
            if ((index & 0x1F) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            string? path = SetupApiNative.GetDeviceInterfacePath(hDevInfo, ref ifData, out var devInfo);
            if (string.IsNullOrEmpty(path) || !path.Contains("vid_1ea7", StringComparison.OrdinalIgnoreCase))
                continue;

            // Строго read-only доступ 0: чтение метаданных, preparsed caps, GetFeature и GetInputReport без записи.
            using SafeFileHandle handle = Kernel32Native.CreateFileW(
                path,
                0,
                Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                IntPtr.Zero,
                Kernel32Native.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogWarning(LogCategory, $"Не удалось открыть интерфейс (access=0): path=\"{path}\" err={err}");
                continue;
            }

            var attrs = new HidNative.HiddAttributes { Size = Marshal.SizeOf<HidNative.HiddAttributes>() };
            if (!HidNative.HidD_GetAttributes(handle, ref attrs))
                continue;

            if (!MatchesTargetDevice(attrs.VendorId, attrs.ProductId))
                continue;

            Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
            string? instanceId = SetupApiNative.GetInstanceId(hDevInfo, ref devInfo);
            string id = BuildDeviceId(containerId, attrs.VendorId, attrs.ProductId);

            string? productName = HidNative.ReadProductString(handle)
                                  ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.BusReportedDeviceDesc)
                                  ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.FriendlyName);
            string? manufacturer = NormalizeManufacturer(
                HidNative.ReadManufacturerString(handle)
                ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Manufacturer));

            if (!groups.TryGetValue(id, out var group))
            {
                group = new DeviceGroup(id, containerId, attrs.VendorId, attrs.ProductId, attrs.VersionNumber);
                groups[id] = group;
            }

            if (string.IsNullOrWhiteSpace(group.ProductName) && !string.IsNullOrWhiteSpace(productName))
                group.ProductName = productName.Trim();
            if (string.IsNullOrWhiteSpace(group.Manufacturer) && !string.IsNullOrWhiteSpace(manufacturer))
                group.Manufacturer = manufacturer;

            InspectCollection(handle, group, instanceId);
        }

        return groups;
    }

    private static void InspectCollection(SafeFileHandle handle, DeviceGroup group, string? instanceId)
    {
        var collection = new CollectionSummary { InstanceId = instanceId };

        if (!HidNative.HidD_GetPreparsedData(handle, out IntPtr preparsed) || preparsed == IntPtr.Zero)
        {
            collection.Error = $"HidD_GetPreparsedData failed (err={Marshal.GetLastWin32Error()})";
            group.Collections.Add(collection);
            return;
        }

        try
        {
            uint status = HidNative.HidP_GetCaps(preparsed, out var caps);
            if (status != HidNative.HIDP_STATUS_SUCCESS)
            {
                collection.Error = $"HidP_GetCaps failed (status=0x{status:X8})";
                group.Collections.Add(collection);
                return;
            }

            collection.UsagePage = caps.UsagePage;
            collection.Usage = caps.Usage;
            collection.InputReportByteLength = caps.InputReportByteLength;
            collection.OutputReportByteLength = caps.OutputReportByteLength;
            collection.FeatureReportByteLength = caps.FeatureReportByteLength;

            if (caps.UsagePage == UsagePageGenericDesktop && caps.Usage == UsageMouse)
                group.HasMouseCollection = true;

            CollectValueCaps(preparsed, HidNative.HidpReportType.Feature, caps.NumberFeatureValueCaps, "FEAT", collection.ValueCapsSummary);
            CollectValueCaps(preparsed, HidNative.HidpReportType.Input, caps.NumberInputValueCaps, "IN", collection.ValueCapsSummary);
            CollectValueCaps(preparsed, HidNative.HidpReportType.Output, caps.NumberOutputValueCaps, "OUT", collection.ValueCapsSummary);

            // 1. Проверяем стандартные HID Battery usages (если более новая ревизия прошивки их поддерживает).
            int? stdPct = TryReadStandardBattery(handle, preparsed, caps, out string? stdNote, out string? stdAttemptDetail);
            if (stdAttemptDetail is not null)
                collection.ProbeNotes.Add(stdAttemptDetail);

            if (stdPct.HasValue)
            {
                group.StandardBatteryPercentage = stdPct.Value;
                group.StandardBatteryNote = stdNote;
            }
            else if (IsVendorB5Collection(caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength))
            {
                // 2. Строго read-only проверка vendor-интерфейса 0xFFB5:0x0001 (RID=0xB5).
                // Запись (WriteFile / SetFeature) намеренно НЕ выполняется: протокол B5 05 не подтверждён для SmartBuy 1EA7:0064
                // и на родственном 1EA7:0066 (Fantech Raigor III, issue #904) возвращает флаг связи 0x40, ошибочно читаемый как 64%.
                group.HasVendorB5Collection = true;
                string vendorProbe = ProbeVendorB5ReadOnly(handle, caps.InputReportByteLength);
                collection.ProbeNotes.Add(vendorProbe);
            }
        }
        finally
        {
            HidNative.HidD_FreePreparsedData(preparsed);
        }

        group.Collections.Add(collection);
    }

    private BatteryReading EvaluateDeviceGroup(DeviceGroup group)
    {
        string displayName = string.IsNullOrWhiteSpace(group.ProductName)
            ? $"2.4G Mouse ({group.VendorId:X4}:{group.ProductId:X4})"
            : group.ProductName;

        DeviceCategory categoryHint = group.HasMouseCollection ||
                                      displayName.Contains("Mouse", StringComparison.OrdinalIgnoreCase)
            ? DeviceCategory.Mouse
            : DeviceCategory.Unknown;

        if (group.StandardBatteryPercentage.HasValue)
        {
            LogGroupIfChanged(group, succeeded: true, protocol: group.StandardBatteryNote ?? "HID Standard Battery",
                details: $"Получен валидный стандартный процент: {group.StandardBatteryPercentage.Value}%");

            return new BatteryReading
            {
                Id = group.Id,
                ContainerId = group.ContainerId,
                Name = displayName,
                Manufacturer = group.Manufacturer,
                CategoryHint = categoryHint,
                ConnectionKind = ConnectionKind.UsbReceiver,
                IsConnected = true,
                BatteryPercentage = group.StandardBatteryPercentage.Value,
                ChargingState = ChargingState.Unknown,
                Source = BatteryDataSource.HidStandard,
                Priority = LiveBatteryPriority,
                VendorId = group.VendorId,
                ProductId = group.ProductId,
                ExtraInfo = group.StandardBatteryNote
            };
        }

        string reason = group.HasVendorB5Collection
            ? "Стандартные HID Battery usages (0x06/0x20, 0x85/0x65..0x66) отсутствуют; найден vendor-интерфейс 0xFFB5:0x0001 (RID=0xB5, In=8/Out=8/Feat=0), но безопасного подтверждённого read-only протокола для этой прошивки 1EA7:0064 нет (разные OEM-устройства делят VID/PID; протокол B5 05 требует WriteFile и на родственном 1EA7:0066 возвращает флаг связи 0x40, не являющийся процентом заряда)."
            : "Стандартные HID Battery usages (0x06/0x20, 0x85/0x65..0x66) и поддерживаемый vendor-протокол чтения батареи не обнаружены.";

        string noteSummary = string.Join(" | ", group.Collections.SelectMany(c => c.ProbeNotes).Where(s => !string.IsNullOrWhiteSpace(s)));
        string fullDetails = string.IsNullOrWhiteSpace(noteSummary) ? reason : $"{reason} Пробы: {noteSummary}";

        LogGroupIfChanged(group, succeeded: false, protocol: group.HasVendorB5Collection ? "FFB5:0001/B5 (read-only)" : "HID Standard", details: fullDetails);

        return CreateUnsupportedReading(group.Id, group.ContainerId, displayName, group.Manufacturer, categoryHint, group.VendorId, group.ProductId);
    }

    private void LogGroupIfChanged(DeviceGroup group, bool succeeded, string protocol, string details)
    {
        string signature = string.Join("||",
            group.VersionNumber.ToString("X4"),
            succeeded ? "OK" : "NO",
            protocol,
            details,
            string.Join(";", group.Collections.Select(c =>
                $"{c.UsagePage:X4}:{c.Usage:X4}:{c.InputReportByteLength}:{c.OutputReportByteLength}:{c.FeatureReportByteLength}:{string.Join(",", c.ValueCapsSummary)}:{c.Error}")));

        if (_lastLoggedSignature.TryGetValue(group.Id, out string? previous) &&
            string.Equals(previous, signature, StringComparison.Ordinal))
        {
            return;
        }

        _lastLoggedSignature[group.Id] = signature;

        foreach (var col in group.Collections)
        {
            if (!string.IsNullOrWhiteSpace(col.Error))
            {
                _logger.LogWarning(LogCategory, $"VID=0x{group.VendorId:X4} PID=0x{group.ProductId:X4} InstanceId=\"{col.InstanceId}\" Error={col.Error}");
                continue;
            }

            _logger.LogDeviceCollection(
                LogCategory,
                group.VendorId,
                group.ProductId,
                group.VersionNumber,
                group.ProductName,
                group.Manufacturer,
                group.ContainerId,
                col.InstanceId,
                col.UsagePage,
                col.Usage,
                col.InputReportByteLength,
                col.OutputReportByteLength,
                col.FeatureReportByteLength,
                col.ValueCapsSummary);
        }

        _logger.LogProbeOutcome(LogCategory, group.VendorId, group.ProductId, protocol, succeeded, details);
    }

    private static string ProbeVendorB5ReadOnly(SafeFileHandle handle, ushort inputReportByteLength)
    {
        if (inputReportByteLength == 0 || inputReportByteLength > 64)
            return "VendorB5: неподходящая длина входного отчёта";

        var buffer = new byte[inputReportByteLength];
        buffer[0] = VendorReportId;

        bool ok = HidNative.HidD_GetInputReport(handle, buffer, buffer.Length);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            return $"HidD_GetInputReport(0x{VendorReportId:X2}, len={buffer.Length}) failed (Win32 err={err})";
        }

        int? pct = EvaluateB5FrameSafely(buffer, out string reason);
        return $"HidD_GetInputReport(0x{VendorReportId:X2}) data={BitConverter.ToString(buffer)} parsed={(pct.HasValue ? pct.Value + "%" : "null")} reason=\"{reason}\"";
    }

    private static int? TryReadStandardBattery(
        SafeFileHandle handle,
        IntPtr preparsed,
        HidNative.HidpCaps caps,
        out string? note,
        out string? attemptDetail)
    {
        note = null;
        attemptDetail = null;

        int? feature = TryReadBatteryForReportType(
            handle,
            preparsed,
            HidNative.HidpReportType.Feature,
            caps.NumberFeatureValueCaps,
            caps.FeatureReportByteLength,
            out note,
            out string? featDetail);
        if (feature.HasValue)
        {
            attemptDetail = featDetail;
            return feature;
        }

        int? input = TryReadBatteryForReportType(
            handle,
            preparsed,
            HidNative.HidpReportType.Input,
            caps.NumberInputValueCaps,
            caps.InputReportByteLength,
            out note,
            out string? inDetail);
        attemptDetail = inDetail ?? featDetail;
        return input;
    }

    private static int? TryReadBatteryForReportType(
        SafeFileHandle handle,
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort valueCapsCount,
        ushort reportLength,
        out string? note,
        out string? attemptDetail)
    {
        note = null;
        attemptDetail = null;
        if (valueCapsCount == 0 || reportLength == 0 || reportLength > 512)
            return null;

        ushort len = valueCapsCount;
        var capsArray = new HidNative.HidpValueCaps[len];
        if (HidNative.HidP_GetValueCaps(reportType, capsArray, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return null;

        for (int i = 0; i < len; i++)
        {
            var vc = capsArray[i];
            ushort usage = vc.IsRange != 0 ? vc.UsageMin : vc.Usage;
            if (!IsStandardBatteryUsage(vc.UsagePage, usage))
                continue;

            var report = new byte[reportLength];
            report[0] = vc.ReportId;

            bool ok = reportType == HidNative.HidpReportType.Feature
                ? HidNative.HidD_GetFeature(handle, report, report.Length)
                : HidNative.HidD_GetInputReport(handle, report, report.Length);

            if (!ok)
            {
                attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}, rid=0x{vc.ReportId:X2}) failed (err={Marshal.GetLastWin32Error()})";
                continue;
            }

            uint valStatus = HidNative.HidP_GetUsageValue(
                reportType,
                vc.UsagePage,
                vc.LinkCollection,
                usage,
                out uint rawValue,
                preparsed,
                report,
                (uint)report.Length);

            if (valStatus != HidNative.HIDP_STATUS_SUCCESS)
            {
                attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}) HidP_GetUsageValue failed (0x{valStatus:X8})";
                continue;
            }

            int? scaled = HidStandardBatteryProvider.ScaleHidBatteryValue(rawValue, vc.LogicalMin, vc.LogicalMax);
            if (scaled.HasValue)
            {
                note = vc.UsagePage == UsagePageBatterySystem
                    ? $"HID Battery System (0x85/0x{usage:X2})"
                    : "HID Battery Strength (0x06/0x20)";
                attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}) raw={rawValue} log={vc.LogicalMin}..{vc.LogicalMax} => {scaled.Value}%";
                return scaled.Value;
            }

            attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}) raw={rawValue} out of range {vc.LogicalMin}..{vc.LogicalMax}";
        }

        return null;
    }

    private static void CollectValueCaps(
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort count,
        string prefix,
        List<string> destination)
    {
        if (count == 0)
            return;

        ushort len = count;
        var capsArray = new HidNative.HidpValueCaps[len];
        if (HidNative.HidP_GetValueCaps(reportType, capsArray, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return;

        for (int i = 0; i < len; i++)
        {
            var v = capsArray[i];
            string usageStr = v.IsRange != 0
                ? $"0x{v.UsageMin:X4}..0x{v.UsageMax:X4}"
                : $"0x{v.Usage:X4}";
            destination.Add($"{prefix} RID=0x{v.ReportId:X2} UP=0x{v.UsagePage:X4} U={usageStr} Bits={v.BitSize}x{v.ReportCount} Log={v.LogicalMin}..{v.LogicalMax}");
        }
    }

    public static bool MatchesTargetDevice(ushort vendorId, ushort productId) =>
        vendorId == TargetVendorId && productId == TargetProductId;

    public static bool IsStandardBatteryUsage(ushort usagePage, ushort usage) =>
        (usagePage == UsagePageGenericDeviceControls && usage == UsageBatteryStrength) ||
        (usagePage == UsagePageBatterySystem &&
         (usage == UsageAbsoluteStateOfCharge || usage == UsageRelativeStateOfCharge));

    public static bool IsVendorB5Collection(
        ushort usagePage,
        ushort usage,
        ushort inputReportByteLength,
        ushort outputReportByteLength,
        ushort featureReportByteLength) =>
        usagePage == VendorUsagePage &&
        usage == VendorUsage &&
        inputReportByteLength == VendorExpectedReportLength &&
        outputReportByteLength == VendorExpectedReportLength &&
        featureReportByteLength == 0;

    public static string BuildDeviceId(Guid? containerId, ushort vendorId, ushort productId) =>
        containerId.HasValue && containerId.Value != Guid.Empty
            ? $"usb-rx:{containerId.Value:N}"
            : $"usb-rx:{vendorId:X4}:{productId:X4}";

    /// <summary>
    /// Консервативная проверка vendor-пакета 0xB5.
    /// Намеренно не извлекает процент заряда из неподтверждённой прошивки 1EA7:0064:
    /// на родственном 1EA7:0066 (Fantech Raigor III, Wireless-Device-Battery-Monitor #904) байт 0x96 = 0x40 (64)
    /// оказался флагом связи, а не уровнем батареи.
    /// </summary>
    public static int? EvaluateB5FrameSafely(ReadOnlySpan<byte> frame, out string reason)
    {
        if (frame.Length < VendorExpectedReportLength || frame[0] != VendorReportId)
        {
            reason = "Кадр не соответствует формату отчёта 0xB5 длиной 8 байт.";
            return null;
        }

        if (frame[1] == 0x05 && frame[2] == 0x94 && frame[3] == 0x04)
        {
            reason = frame[6] == 0x40
                ? "Байт 0x96=0x40 является флагом связи (не процентом заряда) на родственных 1EA7-устройствах; для прошивки 1EA7:0064 формат не подтверждён."
                : "Кадр status-page B5/05/94 не подтверждён для прошивки SmartBuy 1EA7:0064; значение игнорируется во избежание ложных процентов.";
            return null;
        }

        if (frame[1] == 0x67)
        {
            reason = "Пакет B5/67 не подтверждён для прошивки SmartBuy 1EA7:0064; значение игнорируется во избежание ложных процентов.";
            return null;
        }

        reason = "Неподтверждённый формат vendor-пакета 0xB5; процент заряда не может быть надёжно определён.";
        return null;
    }

    public static BatteryReading CreateUnsupportedReading(
        string id,
        Guid? containerId,
        string name,
        string? manufacturer,
        DeviceCategory categoryHint,
        ushort vendorId,
        ushort productId) =>
        new()
        {
            Id = id,
            ContainerId = containerId,
            Name = name,
            Manufacturer = manufacturer,
            CategoryHint = categoryHint,
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = null,
            Source = BatteryDataSource.None,
            Priority = FallbackPriority,
            VendorId = vendorId,
            ProductId = productId,
            Diagnostics = UnsupportedDiagnosticsMessage
        };

    private static string? NormalizeManufacturer(string? manufacturer)
    {
        if (string.IsNullOrWhiteSpace(manufacturer))
            return null;

        string trimmed = manufacturer.Trim();
        if (trimmed.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("(Стандартные системные устройства)", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Microsoft", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    private sealed class DeviceGroup(string id, Guid? containerId, ushort vendorId, ushort productId, ushort versionNumber)
    {
        public string Id { get; } = id;
        public Guid? ContainerId { get; } = containerId;
        public ushort VendorId { get; } = vendorId;
        public ushort ProductId { get; } = productId;
        public ushort VersionNumber { get; } = versionNumber;
        public string? ProductName { get; set; }
        public string? Manufacturer { get; set; }
        public bool HasMouseCollection { get; set; }
        public bool HasVendorB5Collection { get; set; }
        public int? StandardBatteryPercentage { get; set; }
        public string? StandardBatteryNote { get; set; }
        public List<CollectionSummary> Collections { get; } = [];
    }

    private sealed class CollectionSummary
    {
        public string? InstanceId { get; init; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort InputReportByteLength { get; set; }
        public ushort OutputReportByteLength { get; set; }
        public ushort FeatureReportByteLength { get; set; }
        public List<string> ValueCapsSummary { get; } = [];
        public List<string> ProbeNotes { get; } = [];
        public string? Error { get; set; }
    }
}
