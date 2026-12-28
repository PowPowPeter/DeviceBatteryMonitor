using System.Runtime.InteropServices;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Читает заряд контроллеров Sony DualShock 4 и DualSense (USB и Bluetooth) напрямую из HID input-отчётов.
/// Смещения сверены с драйвером ядра Linux hid-playstation.c.
/// </summary>
public sealed class SonyDualShockBatteryProvider : IBatteryProvider
{
    public string Name => "Sony PlayStation HID";

    public const ushort SonyVendorId = 0x054C;

    private static readonly Dictionary<ushort, string> KnownControllers = new()
    {
        [0x05C4] = "Sony DualShock 4",
        [0x09CC] = "Sony DualShock 4 v2",
        [0x0BA0] = "Sony DualShock 4 Wireless Adapter",
        [0x0CE6] = "Sony DualSense",
        [0x0DF2] = "Sony DualSense Edge"
    };

    public readonly record struct SonyBatteryResult(int Percentage, ChargingState ChargingState, ConnectionKind Connection);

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

                while (SetupApiNative.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifData))
                {
                    index++;
                    cancellationToken.ThrowIfCancellationRequested();

                    string? path = SetupApiNative.GetDeviceInterfacePath(hDevInfo, ref ifData, out var devInfo);
                    if (string.IsNullOrEmpty(path) || !path.Contains("vid_054c", StringComparison.OrdinalIgnoreCase))
                        continue;

                    using var handle = Kernel32Native.CreateFileW(
                        path,
                        Kernel32Native.GENERIC_READ,
                        Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        Kernel32Native.OPEN_EXISTING,
                        Kernel32Native.FILE_FLAG_OVERLAPPED,
                        IntPtr.Zero);

                    if (handle.IsInvalid)
                        continue;

                    var attrs = new HidNative.HiddAttributes { Size = Marshal.SizeOf<HidNative.HiddAttributes>() };
                    if (!HidNative.HidD_GetAttributes(handle, ref attrs) || attrs.VendorId != SonyVendorId)
                        continue;

                    if (!KnownControllers.TryGetValue(attrs.ProductId, out string? defaultName))
                        continue;

                    if (!HidNative.HidD_GetPreparsedData(handle, out IntPtr pp) || pp == IntPtr.Zero)
                        continue;

                    ushort inLen;
                    try
                    {
                        if (HidNative.HidP_GetCaps(pp, out var caps) != HidNative.HIDP_STATUS_SUCCESS)
                            continue;
                        inLen = caps.InputReportByteLength;
                    }
                    finally
                    {
                        HidNative.HidD_FreePreparsedData(pp);
                    }

                    if (inLen < 31 || inLen > 256)
                        continue;

                    bool isDualSense = attrs.ProductId is 0x0CE6 or 0x0DF2;
                    byte[] report = new byte[inLen];
                    int read = Kernel32Native.ReadOverlapped(handle, report, 250);

                    // Если DualSense по Bluetooth прислал короткий отчёт 0x01, запрашиваем калибровку 0x05 для включения полного 0x31.
                    if (isDualSense && read > 0 && report[0] == 0x01 && inLen >= 78)
                    {
                        var feature = new byte[41];
                        feature[0] = 0x05;
                        HidNative.HidD_GetFeature(handle, feature, feature.Length);
                        read = Kernel32Native.ReadOverlapped(handle, report, 250);
                    }

                    if (read <= 0)
                        continue;

                    var parsed = isDualSense
                        ? ParseDualSenseReport(report.AsSpan(0, read))
                        : ParseDualShock4Report(report.AsSpan(0, read));

                    if (parsed is null)
                        continue;

                    Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
                    string? productName = HidNative.ReadProductString(handle) ?? defaultName;

                    readings.Add(new BatteryReading
                    {
                        Id = containerId.HasValue && containerId.Value != Guid.Empty
                            ? $"sony:{containerId.Value:N}"
                            : $"sony:{attrs.ProductId:X4}",
                        ContainerId = containerId,
                        Name = productName,
                        Manufacturer = "Sony",
                        CategoryHint = DeviceCategory.Gamepad,
                        ConnectionKind = parsed.Value.Connection,
                        IsConnected = true,
                        BatteryPercentage = parsed.Value.Percentage,
                        ChargingState = parsed.Value.ChargingState,
                        Source = BatteryDataSource.SonyDualShock,
                        Priority = 98,
                        VendorId = attrs.VendorId,
                        ProductId = attrs.ProductId,
                        ExtraInfo = parsed.Value.Connection == ConnectionKind.Bluetooth ? "HID Bluetooth" : "HID USB"
                    });
                }
            }
            finally
            {
                SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
            }

            return readings;
        }, cancellationToken);
    }

    /// <summary>
    /// DualShock 4: USB (report 0x01) -> status[0] на смещении 30; BT (report 0x11) -> status[0] на смещении 32.
    /// </summary>
    public static SonyBatteryResult? ParseDualShock4Report(ReadOnlySpan<byte> report)
    {
        if (report.IsEmpty)
            return null;

        byte reportId = report[0];
        int offset;
        ConnectionKind connection;

        if (reportId == 0x01 && report.Length > 30)
        {
            offset = 30;
            connection = ConnectionKind.UsbWired;
        }
        else if (reportId == 0x11 && report.Length > 32)
        {
            offset = 32;
            connection = ConnectionKind.Bluetooth;
        }
        else
        {
            return null;
        }

        byte status = report[offset];
        int capacity = status & 0x0F;
        bool cableConnected = (status & 0x10) != 0;

        int percentage;
        ChargingState charging;

        if (cableConnected)
        {
            if (capacity >= 11)
            {
                percentage = 100;
                charging = ChargingState.Full;
            }
            else
            {
                percentage = Math.Clamp(capacity * 10 + 5, 0, 100);
                charging = ChargingState.Charging;
            }
        }
        else
        {
            percentage = capacity >= 10 ? 100 : Math.Clamp(capacity * 10 + 5, 0, 100);
            charging = ChargingState.Discharging;
        }

        return new SonyBatteryResult(percentage, charging, connection);
    }

    /// <summary>
    /// DualSense: USB (report 0x01) -> status[0] на смещении 53; BT (report 0x31) -> status[0] на смещении 54.
    /// </summary>
    public static SonyBatteryResult? ParseDualSenseReport(ReadOnlySpan<byte> report)
    {
        if (report.IsEmpty)
            return null;

        byte reportId = report[0];
        int offset;
        ConnectionKind connection;

        if (reportId == 0x01 && report.Length > 53)
        {
            offset = 53;
            connection = ConnectionKind.UsbWired;
        }
        else if (reportId == 0x31 && report.Length > 54)
        {
            offset = 54;
            connection = ConnectionKind.Bluetooth;
        }
        else
        {
            return null;
        }

        byte status = report[offset];
        int capacity = status & 0x0F;
        int chargeStatus = (status >> 4) & 0x0F;

        int percentage;
        ChargingState charging;

        switch (chargeStatus)
        {
            case 0x0: // Discharging
                percentage = Math.Clamp(capacity * 10 + 5, 0, 100);
                charging = ChargingState.Discharging;
                break;
            case 0x1: // Charging
                percentage = Math.Clamp(capacity * 10 + 5, 0, 100);
                charging = ChargingState.Charging;
                break;
            case 0x2: // Full
                percentage = 100;
                charging = ChargingState.Full;
                break;
            case 0xA: // Voltage / temp out of range
            case 0xB:
            case 0xF:
                percentage = Math.Clamp(capacity * 10 + 5, 0, 100);
                charging = ChargingState.Error;
                break;
            default:
                percentage = Math.Clamp(capacity * 10 + 5, 0, 100);
                charging = ChargingState.Unknown;
                break;
        }

        return new SonyBatteryResult(percentage, charging, connection);
    }
}
