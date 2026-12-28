using System.Runtime.InteropServices;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Читает стандартные HID Battery usages (0x06/0x20 Battery Strength, 0x85/0x65..0x66 Battery System)
/// и безопасно обнаруживает популярные USB-приёмники беспроводной периферии.
/// </summary>
public sealed class HidStandardBatteryProvider : IBatteryProvider
{
    public string Name => "Standard HID Battery";

    private const ushort UsagePageGenericDeviceControls = 0x0006;
    private const ushort UsageBatteryStrength = 0x0020;
    private const ushort UsagePageBatterySystem = 0x0085;
    private const ushort UsageAbsoluteStateOfCharge = 0x0065;
    private const ushort UsageRelativeStateOfCharge = 0x0066;

    // Популярные производители беспроводных USB-приёмников (для информативного показа статуса без выдумывания %).
    private static readonly HashSet<ushort> KnownWirelessVendorIds =
    [
        0x046D, // Logitech
        0x1532, // Razer
        0x1038, // SteelSeries
        0x03F0, // HyperX / HP
        0x0951, // Kingston / HyperX legacy
        0x1B1C, // Corsair
        0x0B05, // ASUS ROG
        0x258A, // Glorious / Sinowealth
        0x3554, // Compx / Attack Shark / WLMouse / etc.
        0x373B, // Keychron / wireless receivers
        0x3434, // Keychron
        0x2DC8, // 8BitDo
        0x054C, // Sony
        0x045E, // Microsoft
        0x05AC  // Apple
    ];

    public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<BatteryReading>>(() =>
        {
            var readings = new List<BatteryReading>();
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
                var ifData = new SetupApiNative.SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDeviceInterfaceData>() };
                uint index = 0;
                var seenBatteryIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (SetupApiNative.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifData))
                {
                    index++;
                    if ((index & 0x1F) == 0)
                        cancellationToken.ThrowIfCancellationRequested();

                    string? path = SetupApiNative.GetDeviceInterfacePath(hDevInfo, ref ifData, out var devInfo);
                    if (string.IsNullOrEmpty(path))
                        continue;

                    // Используем доступ 0 для чтения метаданных, дескриптора и Feature/Input report без блокировки устройства.
                    using SafeFileHandle handle = Kernel32Native.CreateFileW(
                        path,
                        0,
                        Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        Kernel32Native.OPEN_EXISTING,
                        0,
                        IntPtr.Zero);

                    if (handle.IsInvalid)
                        continue;

                    var attrs = new HidNative.HiddAttributes { Size = Marshal.SizeOf<HidNative.HiddAttributes>() };
                    if (!HidNative.HidD_GetAttributes(handle, ref attrs))
                        continue;

                    Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
                    string? instanceId = SetupApiNative.GetInstanceId(hDevInfo, ref devInfo);
                    bool isBt = path.Contains("bth", StringComparison.OrdinalIgnoreCase) ||
                                (instanceId?.Contains("BTH", StringComparison.OrdinalIgnoreCase) ?? false);

                    int? batteryPct = TryReadStandardBattery(handle, out string? batteryNote);
                    string? productName = HidNative.ReadProductString(handle)
                                          ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.BusReportedDeviceDesc)
                                          ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.FriendlyName);
                    string? manufacturer = HidNative.ReadManufacturerString(handle)
                                           ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Manufacturer);
                    if (manufacturer is not null &&
                        (manufacturer.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase) ||
                         manufacturer.Equals("(Стандартные системные устройства)", StringComparison.OrdinalIgnoreCase)))
                    {
                        manufacturer = null;
                    }

                    if (batteryPct.HasValue)
                    {
                        string id = containerId.HasValue && containerId.Value != Guid.Empty
                            ? $"hid-bat:{containerId.Value:N}"
                            : $"hid-bat:{attrs.VendorId:X4}:{attrs.ProductId:X4}";

                        if (!seenBatteryIds.Add(id))
                            continue;

                        readings.Add(new BatteryReading
                        {
                            Id = id,
                            ContainerId = containerId,
                            Name = string.IsNullOrWhiteSpace(productName) ? $"HID-устройство ({attrs.VendorId:X4}:{attrs.ProductId:X4})" : productName,
                            Manufacturer = manufacturer,
                            ConnectionKind = isBt ? ConnectionKind.Bluetooth : ConnectionKind.UsbReceiver,
                            IsConnected = true,
                            BatteryPercentage = batteryPct.Value,
                            ChargingState = ChargingState.Unknown,
                            Source = BatteryDataSource.HidStandard,
                            Priority = 80,
                            VendorId = attrs.VendorId,
                            ProductId = attrs.ProductId,
                            ExtraInfo = batteryNote
                        });
                    }
                    else if (!isBt && LooksLikeWirelessUsbReceiver(productName, manufacturer, attrs.VendorId))
                    {
                        string id = containerId.HasValue && containerId.Value != Guid.Empty
                            ? $"usb-rx:{containerId.Value:N}"
                            : $"usb-rx:{attrs.VendorId:X4}:{attrs.ProductId:X4}";

                        if (!seenBatteryIds.Add(id))
                            continue;

                        readings.Add(new BatteryReading
                        {
                            Id = id,
                            ContainerId = containerId,
                            Name = productName!.Trim(),
                            Manufacturer = manufacturer,
                            ConnectionKind = ConnectionKind.UsbReceiver,
                            IsConnected = true,
                            BatteryPercentage = null,
                            Source = BatteryDataSource.None,
                            Priority = 10,
                            VendorId = attrs.VendorId,
                            ProductId = attrs.ProductId,
                            Diagnostics = "USB-приёмник обнаружен, но Windows не предоставляет стандартные данные о батарее (требуется проприетарный протокол производителя)."
                        });
                    }
                }
            }
            finally
            {
                SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
            }

            return readings;
        }, cancellationToken);
    }

    private static int? TryReadStandardBattery(SafeFileHandle handle, out string? note)
    {
        note = null;
        if (!HidNative.HidD_GetPreparsedData(handle, out IntPtr preparsed) || preparsed == IntPtr.Zero)
            return null;

        try
        {
            if (HidNative.HidP_GetCaps(preparsed, out var caps) != HidNative.HIDP_STATUS_SUCCESS)
                return null;

            int? feature = TryReadBatteryForReportType(handle, preparsed, HidNative.HidpReportType.Feature,
                caps.NumberFeatureValueCaps, caps.FeatureReportByteLength, out note);
            if (feature.HasValue)
                return feature;

            return TryReadBatteryForReportType(handle, preparsed, HidNative.HidpReportType.Input,
                caps.NumberInputValueCaps, caps.InputReportByteLength, out note);
        }
        finally
        {
            HidNative.HidD_FreePreparsedData(preparsed);
        }
    }

    private static int? TryReadBatteryForReportType(
        SafeFileHandle handle,
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort valueCapsCount,
        ushort reportLength,
        out string? note)
    {
        note = null;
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

            bool isBatteryUsage =
                (vc.UsagePage == UsagePageGenericDeviceControls && usage == UsageBatteryStrength) ||
                (vc.UsagePage == UsagePageBatterySystem &&
                 (usage == UsageAbsoluteStateOfCharge || usage == UsageRelativeStateOfCharge));

            if (!isBatteryUsage)
                continue;

            var report = new byte[reportLength];
            report[0] = vc.ReportId;

            bool ok = reportType == HidNative.HidpReportType.Feature
                ? HidNative.HidD_GetFeature(handle, report, report.Length)
                : HidNative.HidD_GetInputReport(handle, report, report.Length);

            if (!ok)
                continue;

            if (HidNative.HidP_GetUsageValue(
                    reportType,
                    vc.UsagePage,
                    vc.LinkCollection,
                    usage,
                    out uint rawValue,
                    preparsed,
                    report,
                    (uint)report.Length) != HidNative.HIDP_STATUS_SUCCESS)
            {
                continue;
            }

            int? scaled = ScaleHidBatteryValue(rawValue, vc.LogicalMin, vc.LogicalMax);
            if (scaled.HasValue)
            {
                note = vc.UsagePage == UsagePageBatterySystem
                    ? $"HID Battery System (0x85/0x{usage:X2})"
                    : "HID Battery Strength (0x06/0x20)";
                return scaled.Value;
            }
        }

        return null;
    }

    public static int? ScaleHidBatteryValue(uint rawValue, int logicalMin, int logicalMax)
    {
        if (logicalMax <= logicalMin)
            return null;

        long raw = rawValue;
        if (raw < logicalMin || raw > logicalMax)
            return null;

        if (logicalMin == 0 && logicalMax == 100)
            return (int)raw;

        double normalized = ((double)raw - logicalMin) / ((double)logicalMax - logicalMin);
        return Math.Clamp((int)Math.Round(normalized * 100.0), 0, 100);
    }

    private static bool LooksLikeWirelessUsbReceiver(string? productName, string? manufacturer, ushort vendorId)
    {
        if (string.IsNullOrWhiteSpace(productName))
            return false;

        string p = productName;
        if (p.Contains("Microphone", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Webcam", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Camera", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool mentionsWireless =
            p.Contains("Wireless", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Receiver", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Lightspeed", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Unifying", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Logi Bolt", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("HyperSpeed", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Slipstream", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("2.4G", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("2.4 G", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Dongle", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Nano", StringComparison.OrdinalIgnoreCase);

        if (!mentionsWireless)
            return false;

        return KnownWirelessVendorIds.Contains(vendorId) ||
               (manufacturer is not null && !manufacturer.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase));
    }
}
