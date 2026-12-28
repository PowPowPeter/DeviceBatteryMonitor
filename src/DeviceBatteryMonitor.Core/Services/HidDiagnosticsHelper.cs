using System.Runtime.InteropServices;
using DeviceBatteryMonitor.Core.Native;

namespace DeviceBatteryMonitor.Core.Services;

public sealed record HidInterfaceSummary(string Path, string Metrics);

/// <summary>
/// Безопасный read-only перечислитель HID-интерфейсов по VID/PID для окна диагностики любого устройства.
/// Никогда не отправляет команды записи, SetFeature или управляющие пакеты.
/// </summary>
public static class HidDiagnosticsHelper
{
    public static List<HidInterfaceSummary> ProbeByVidPid(ushort? vid, ushort? pid)
    {
        var result = new List<HidInterfaceSummary>();
        if (!vid.HasValue || !pid.HasValue) return result;

        try
        {
            string pattern = $"vid_{vid.Value:x4}&pid_{pid.Value:x4}";
            HidNative.HidD_GetHidGuid(out var hidGuid);
            IntPtr hInfo = SetupApiNative.SetupDiGetClassDevsW(
                ref hidGuid, null, IntPtr.Zero, SetupApiNative.DIGCF_PRESENT | SetupApiNative.DIGCF_DEVICEINTERFACE);
            if (hInfo == IntPtr.Zero || hInfo == SetupApiNative.InvalidHandleValue)
                return result;

            try
            {
                var iface = new SetupApiNative.SpDeviceInterfaceData
                {
                    CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDeviceInterfaceData>()
                };

                for (uint i = 0; SetupApiNative.SetupDiEnumDeviceInterfaces(hInfo, IntPtr.Zero, ref hidGuid, i, ref iface); i++)
                {
                    SetupApiNative.SetupDiGetDeviceInterfaceDetailW(hInfo, ref iface, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                    if (reqSize < 8 || reqSize > 4096) continue;

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        Marshal.WriteInt16(detailBuf, (int)reqSize - 2, 0);
                        if (!SetupApiNative.SetupDiGetDeviceInterfaceDetailW(hInfo, ref iface, detailBuf, reqSize, out _, IntPtr.Zero))
                            continue;

                        string? path = Marshal.PtrToStringUni(detailBuf + 4);
                        if (string.IsNullOrWhiteSpace(path) || !path.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                            continue;

                        using var handle = Kernel32Native.CreateFileW(
                            path, 0, Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                            IntPtr.Zero, Kernel32Native.OPEN_EXISTING, 0, IntPtr.Zero);
                        if (handle.IsInvalid)
                        {
                            result.Add(new HidInterfaceSummary(path, "Не удалось открыть интерфейс в read-only режиме."));
                            continue;
                        }

                        string metrics = "HID-интерфейс доступен";
                        if (HidNative.HidD_GetPreparsedData(handle, out IntPtr preparsed) && preparsed != IntPtr.Zero)
                        {
                            try
                            {
                                if (HidNative.HidP_GetCaps(preparsed, out var caps) == HidNative.HIDP_STATUS_SUCCESS)
                                {
                                    metrics = $"UsagePage=0x{caps.UsagePage:X4}  Usage=0x{caps.Usage:X4}  |  In={caps.InputReportByteLength} B  Out={caps.OutputReportByteLength} B  Feat={caps.FeatureReportByteLength} B";
                                }
                            }
                            finally
                            {
                                HidNative.HidD_FreePreparsedData(preparsed);
                            }
                        }

                        result.Add(new HidInterfaceSummary(path, metrics));
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }
                }
            }
            finally
            {
                SetupApiNative.SetupDiDestroyDeviceInfoList(hInfo);
            }
        }
        catch
        {
            // Диагностика не должна падать при недоступности устройства.
        }

        return result;
    }
}
