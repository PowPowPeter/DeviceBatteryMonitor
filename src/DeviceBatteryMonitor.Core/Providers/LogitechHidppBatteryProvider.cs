using System.Runtime.InteropServices;
using System.Text;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Читает точный процент заряда, статус зарядки, имя и тип устройств Logitech (Unifying / Logi Bolt / LIGHTSPEED / Nano)
/// по открытому протоколу HID++ 2.0 (функции 0x0000, 0x0005, 0x1000, 0x1004).
/// Не блокирует Logitech G Hub / Options+ (FILE_SHARE_READ | FILE_SHARE_WRITE + свой SW ID + короткие таймауты).
/// </summary>
public sealed class LogitechHidppBatteryProvider : IBatteryProvider
{
    public string Name => "Logitech HID++ 2.0";

    public const ushort LogitechVendorId = 0x046D;
    private const byte ReportIdShort = 0x10;
    private const byte ReportIdLong = 0x11;
    private const int ShortReportLength = 7;
    private const int LongReportLength = 20;
    private const byte SoftwareId = 0x0A; // Уникальный идентификатор нашего клиента (нижние 4 бита байта 3)

    private const ushort FeatureRoot = 0x0000;
    private const ushort FeatureDeviceName = 0x0005;
    private const ushort FeatureBatteryStatus = 0x1000;
    private const ushort FeatureUnifiedBattery = 0x1004;

    private static readonly HashSet<ushort> ReceiverProductIds =
    [
        0xC52B, // Unifying
        0xC532, // Unifying
        0xC534, // Nano
        0xC52F, // Nano
        0xC539, // Lightspeed
        0xC53D, // Lightspeed
        0xC53F, // Lightspeed
        0xC541, // Lightspeed
        0xC545, // Lightspeed
        0xC547, // Lightspeed
        0xC548, // Logi Bolt
        0xC54D, // Lightspeed
        0xC54E  // Lightspeed
    ];

    public readonly record struct HidppBatteryResult(int Percentage, ChargingState ChargingState, string SourceLabel);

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
                var probedContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (SetupApiNative.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifData))
                {
                    index++;
                    cancellationToken.ThrowIfCancellationRequested();

                    string? path = SetupApiNative.GetDeviceInterfacePath(hDevInfo, ref ifData, out var devInfo);
                    if (string.IsNullOrEmpty(path) || !path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Проверяем дескриптор без блокирующего доступа
                    ushort vid, pid;
                    ushort usagePage, usage;
                    ushort outLen, inLen;
                    using (var meta = Kernel32Native.CreateFileW(
                               path,
                               0,
                               Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                               IntPtr.Zero,
                               Kernel32Native.OPEN_EXISTING,
                               0,
                               IntPtr.Zero))
                    {
                        if (meta.IsInvalid)
                            continue;

                        var attrs = new HidNative.HiddAttributes { Size = Marshal.SizeOf<HidNative.HiddAttributes>() };
                        if (!HidNative.HidD_GetAttributes(meta, ref attrs) || attrs.VendorId != LogitechVendorId)
                            continue;

                        if (!HidNative.HidD_GetPreparsedData(meta, out IntPtr pp) || pp == IntPtr.Zero)
                            continue;

                        try
                        {
                            if (HidNative.HidP_GetCaps(pp, out var caps) != HidNative.HIDP_STATUS_SUCCESS)
                                continue;

                            usagePage = caps.UsagePage;
                            usage = caps.Usage;
                            outLen = caps.OutputReportByteLength;
                            inLen = caps.InputReportByteLength;
                        }
                        finally
                        {
                            HidNative.HidD_FreePreparsedData(pp);
                        }

                        vid = attrs.VendorId;
                        pid = attrs.ProductId;
                    }

                    // Интерфейс HID++: Usage Page 0xFF00 (или 0xFF43 для ряда гарнитур) и поддержка long-report (20 байт)
                    bool isHidppCollection = (usagePage == 0xFF00 && usage is 0x0002 or 0x0001) ||
                                             (usagePage == 0xFF43 && usage == 0x0202);
                    if (!isHidppCollection || outLen < LongReportLength || inLen < LongReportLength)
                        continue;

                    Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
                    string dedupKey = containerId.HasValue && containerId.Value != Guid.Empty
                        ? $"{containerId.Value:N}:{usage:X4}"
                        : $"{pid:X4}:{usage:X4}";

                    if (!probedContainers.Add(dedupKey))
                        continue;

                    // Открываем асинхронно для запроса HID++ 2.0
                    using var handle = Kernel32Native.CreateFileW(
                        path,
                        Kernel32Native.GENERIC_READ | Kernel32Native.GENERIC_WRITE,
                        Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        Kernel32Native.OPEN_EXISTING,
                        Kernel32Native.FILE_FLAG_OVERLAPPED,
                        IntPtr.Zero);

                    if (handle.IsInvalid)
                        continue;

                    bool isReceiver = ReceiverProductIds.Contains(pid);
                    byte[] slots = isReceiver ? [0x01, 0x02, 0x03, 0x04, 0x05, 0x06] : [0xFF];
                    bool isBt = path.Contains("bth", StringComparison.OrdinalIgnoreCase);

                    foreach (byte slot in slots)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var reading = QueryDeviceSlot(handle, slot, vid, pid, isBt ? ConnectionKind.BluetoothLe : ConnectionKind.UsbReceiver, containerId);
                        if (reading is not null)
                            readings.Add(reading);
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

    private static BatteryReading? QueryDeviceSlot(
        SafeFileHandle handle,
        byte deviceIndex,
        ushort vid,
        ushort pid,
        ConnectionKind connectionKind,
        Guid? containerId)
    {
        // Ищем индекс функции 0x1004 (Unified Battery) или 0x1000 (Battery Status)
        byte? unifiedIdx = GetFeatureIndex(handle, deviceIndex, FeatureUnifiedBattery);
        byte? legacyIdx = unifiedIdx.HasValue ? null : GetFeatureIndex(handle, deviceIndex, FeatureBatteryStatus);

        if (!unifiedIdx.HasValue && !legacyIdx.HasValue)
            return null;

        HidppBatteryResult? bat = null;
        if (unifiedIdx.HasValue)
        {
            var resp = SendCommand(handle, deviceIndex, unifiedIdx.Value, 0x01, []);
            if (resp is not null)
                bat = ParseUnifiedBatteryResponse(resp);
        }
        else if (legacyIdx.HasValue)
        {
            var resp = SendCommand(handle, deviceIndex, legacyIdx.Value, 0x00, []);
            if (resp is not null)
                bat = ParseLegacyBatteryResponse(resp);
        }

        if (bat is null)
            return null;

        string? deviceName = null;
        DeviceCategory category = DeviceCategory.Unknown;
        byte? nameFeatureIdx = GetFeatureIndex(handle, deviceIndex, FeatureDeviceName);
        if (nameFeatureIdx.HasValue)
        {
            deviceName = ReadDeviceName(handle, deviceIndex, nameFeatureIdx.Value);
            category = ReadDeviceType(handle, deviceIndex, nameFeatureIdx.Value);
        }

        if (string.IsNullOrWhiteSpace(deviceName))
            deviceName = $"Logitech ({pid:X4}, слот {deviceIndex})";

        return new BatteryReading
        {
            Id = $"logi:{pid:X4}:slot{deviceIndex}:{deviceName.ToLowerInvariant().Replace(' ', '_')}",
            ContainerId = deviceIndex == 0xFF ? containerId : null, // Слоты приёмника — отдельные физические устройства!
            Name = deviceName,
            Manufacturer = "Logitech",
            CategoryHint = category,
            ConnectionKind = connectionKind,
            IsConnected = true,
            BatteryPercentage = bat.Value.Percentage,
            ChargingState = bat.Value.ChargingState,
            Source = BatteryDataSource.LogitechHidpp,
            Priority = 99,
            VendorId = vid,
            ProductId = pid,
            ExtraInfo = bat.Value.SourceLabel
        };
    }

    private static byte? GetFeatureIndex(SafeFileHandle handle, byte deviceIndex, ushort featureId)
    {
        byte[] parameters = [(byte)(featureId >> 8), (byte)(featureId & 0xFF)];
        byte[]? resp = SendCommand(handle, deviceIndex, 0x00, 0x00, parameters);
        if (resp is null || resp.Length < 5)
            return null;

        byte featureIndex = resp[4];
        return featureIndex == 0 ? null : featureIndex;
    }

    private static string? ReadDeviceName(SafeFileHandle handle, byte deviceIndex, byte nameFeatureIndex)
    {
        byte[]? lenResp = SendCommand(handle, deviceIndex, nameFeatureIndex, 0x00, []);
        if (lenResp is null || lenResp.Length < 5)
            return null;

        int nameLen = lenResp[4];
        if (nameLen <= 0 || nameLen > 80)
            return null;

        var sb = new StringBuilder(nameLen);
        int offset = 0;
        while (offset < nameLen)
        {
            byte[]? chunk = SendCommand(handle, deviceIndex, nameFeatureIndex, 0x01, [(byte)offset]);
            if (chunk is null || chunk.Length < 5)
                break;

            int remaining = Math.Min(nameLen - offset, chunk.Length - 4);
            for (int i = 0; i < remaining; i++)
            {
                byte b = chunk[4 + i];
                if (b == 0)
                    return sb.ToString().Trim();
                sb.Append((char)b);
            }

            offset += remaining;
        }

        string name = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static DeviceCategory ReadDeviceType(SafeFileHandle handle, byte deviceIndex, byte nameFeatureIndex)
    {
        byte[]? resp = SendCommand(handle, deviceIndex, nameFeatureIndex, 0x02, []);
        if (resp is null || resp.Length < 5)
            return DeviceCategory.Unknown;

        return MapLogitechDeviceType(resp[4]);
    }

    private static byte[]? SendCommand(SafeFileHandle handle, byte deviceIndex, byte featureIndex, byte functionId, byte[] parameters)
    {
        byte[] req = BuildRequestPacket(deviceIndex, featureIndex, functionId, parameters);
        if (!Kernel32Native.WriteOverlapped(handle, req, 150))
            return null;

        byte expectedByte3 = (byte)((functionId << 4) | SoftwareId);
        byte[] buf = new byte[LongReportLength];

        // Пробуем до 6 пакетов, пропуская посторонние сообщения от G Hub / самого устройства.
        for (int attempt = 0; attempt < 6; attempt++)
        {
            int bytesRead = Kernel32Native.ReadOverlapped(handle, buf, 180);
            if (bytesRead < 7)
                return null;

            if (buf[0] != ReportIdShort && buf[0] != ReportIdLong)
                continue;

            if (buf[1] != deviceIndex)
                continue;

            // Обработка ответа об ошибке HID++ 2.0 (feature index = 0xFF)
            if (buf[2] == 0xFF && buf[3] == featureIndex && buf[4] == expectedByte3)
                return null;

            // Обработка ошибки HID++ 1.0 (0x8F)
            if (buf[2] == 0x8F)
                return null;

            if (buf[2] == featureIndex && buf[3] == expectedByte3)
            {
                var copy = new byte[bytesRead];
                Array.Copy(buf, copy, bytesRead);
                return copy;
            }
        }

        return null;
    }

    public static byte[] BuildRequestPacket(byte deviceIndex, byte featureIndex, byte functionId, byte[] parameters)
    {
        var packet = new byte[LongReportLength];
        packet[0] = ReportIdLong;
        packet[1] = deviceIndex;
        packet[2] = featureIndex;
        packet[3] = (byte)((functionId << 4) | SoftwareId);
        int copyLen = Math.Min(parameters.Length, LongReportLength - 4);
        Array.Copy(parameters, 0, packet, 4, copyLen);
        return packet;
    }

    public static HidppBatteryResult? ParseUnifiedBatteryResponse(byte[] report)
    {
        if (report.Length < 7 || (report[0] != ReportIdLong && report[0] != ReportIdShort))
            return null;

        byte soc = report[4];
        byte levelFlags = report[5];
        if (soc > 100)
            return null;

        // Если устройство не сообщает точный процент (soc == 0, но выставлен бит Good/Full/Low), не показываем ложный 0%.
        if (soc == 0 && (levelFlags & 0b0000_1110) != 0)
            return null;

        byte status = report[6];
        var charging = MapStatusCode(status);
        return new HidppBatteryResult(soc, charging, "HID++ 2.0 (Unified Battery 0x1004)");
    }

    public static HidppBatteryResult? ParseLegacyBatteryResponse(byte[] report)
    {
        if (report.Length < 7 || (report[0] != ReportIdLong && report[0] != ReportIdShort))
            return null;

        byte soc = report[4];
        if (soc > 100)
            return null;

        byte status = report[6];
        var charging = MapStatusCode(status);
        return new HidppBatteryResult(soc, charging, "HID++ 2.0 (Battery Status 0x1000)");
    }

    public static ChargingState MapStatusCode(byte status) => status switch
    {
        0 => ChargingState.Discharging,
        1 => ChargingState.Charging,
        2 => ChargingState.Charging, // Almost full / trickle charge
        3 => ChargingState.Full,
        4 => ChargingState.Charging, // Slow recharge
        5 => ChargingState.Error,
        6 => ChargingState.Error,
        _ => ChargingState.Unknown
    };

    public static DeviceCategory MapLogitechDeviceType(byte deviceType) => deviceType switch
    {
        0 => DeviceCategory.Keyboard,
        1 => DeviceCategory.Other,    // Remote Control
        2 => DeviceCategory.Keyboard, // Numpad
        3 => DeviceCategory.Mouse,
        4 => DeviceCategory.Other,    // Touchpad
        5 => DeviceCategory.Mouse,    // Trackball
        6 => DeviceCategory.Other,    // Presenter
        7 => DeviceCategory.Headphones,
        8 => DeviceCategory.Headphones,
        _ => DeviceCategory.Unknown
    };
}
