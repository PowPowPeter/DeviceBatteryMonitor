using System.Runtime.InteropServices;

namespace DeviceBatteryMonitor.Core.Native;

internal static class SetupApiNative
{
    public const uint DIGCF_DEFAULT = 0x00000001;
    public const uint DIGCF_PRESENT = 0x00000002;
    public const uint DIGCF_ALLCLASSES = 0x00000004;
    public const uint DIGCF_PROFILE = 0x00000008;
    public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

    public static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SpDeviceInterfaceData
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(
        IntPtr classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet,
        uint memberIndex,
        ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        ref DevPropKey propertyKey,
        out uint propertyType,
        IntPtr propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        IntPtr deviceInstanceId,
        uint deviceInstanceIdSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    public static byte? GetByteProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 1)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_BYTE)
            return buffer[0];

        if (propType == DevPropKeys.DEVPROP_TYPE_UINT32 && buffer.Length >= 4)
        {
            uint val = BitConverter.ToUInt32(buffer, 0);
            if (val <= 100)
                return (byte)val;
        }

        return null;
    }

    public static bool? GetBoolProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 1)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_BOOLEAN)
            return buffer[0] != 0;

        return null;
    }

    public static uint? GetUInt32Property(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 4)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_UINT32)
            return BitConverter.ToUInt32(buffer, 0);

        return null;
    }

    public static Guid? GetGuidProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 16)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_GUID)
            return new Guid(buffer.AsSpan(0, 16));

        return null;
    }

    public static DateTimeOffset? GetFileTimeProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 8)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_FILETIME)
        {
            long ft = BitConverter.ToInt64(buffer, 0);
            if (ft > 0)
            {
                try { return DateTimeOffset.FromFileTime(ft).ToUniversalTime(); }
                catch { return null; }
            }
        }

        return null;
    }

    public static string? GetStringProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key)
    {
        if (!TryReadProperty(hDevInfo, ref devInfo, key, out uint propType, out byte[]? buffer) || buffer is null || buffer.Length < 2)
            return null;

        if (propType == DevPropKeys.DEVPROP_TYPE_STRING)
        {
            string str = System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(str) ? null : str;
        }

        return null;
    }

    public static string? GetInstanceId(IntPtr hDevInfo, ref SpDevInfoData devInfo)
    {
        SetupDiGetDeviceInstanceIdW(hDevInfo, ref devInfo, IntPtr.Zero, 0, out uint requiredChars);
        if (requiredChars == 0 || requiredChars > 4096)
            return null;

        int byteSize = (int)(requiredChars * 2);
        IntPtr buffer = Marshal.AllocHGlobal(byteSize);
        try
        {
            Marshal.WriteInt16(buffer, byteSize - 2, 0);
            if (SetupDiGetDeviceInstanceIdW(hDevInfo, ref devInfo, buffer, requiredChars, out _))
                return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return null;
    }

    public static string? GetDeviceInterfacePath(IntPtr hDevInfo, ref SpDeviceInterfaceData ifData, out SpDevInfoData devInfo)
    {
        devInfo = new SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
        SetupDiGetDeviceInterfaceDetailW(hDevInfo, ref ifData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
        if (requiredSize < 8 || requiredSize > 4096)
            return null;

        IntPtr buffer = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize is 8 on 64-bit, 6 on 32-bit
            int detailCbSize = IntPtr.Size == 8 ? 8 : 6;
            Marshal.WriteInt32(buffer, detailCbSize);
            Marshal.WriteInt16(buffer, (int)requiredSize - 2, 0);

            if (SetupDiGetDeviceInterfaceDetailW(hDevInfo, ref ifData, buffer, requiredSize, out _, ref devInfo))
            {
                return Marshal.PtrToStringUni(buffer + 4);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return null;
    }

    private static bool TryReadProperty(IntPtr hDevInfo, ref SpDevInfoData devInfo, DevPropKey key, out uint propertyType, out byte[]? buffer)
    {
        buffer = null;
        propertyType = 0;

        SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out propertyType, IntPtr.Zero, 0, out uint requiredSize, 0);
        if (requiredSize == 0 || requiredSize > 1024 * 1024 || propertyType == DevPropKeys.DEVPROP_TYPE_EMPTY)
            return false;

        IntPtr nativeBuffer = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            if (SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out propertyType, nativeBuffer, requiredSize, out uint actualSize, 0))
            {
                int copyLen = (int)Math.Min(actualSize == 0 ? requiredSize : actualSize, requiredSize);
                buffer = new byte[copyLen];
                Marshal.Copy(nativeBuffer, buffer, 0, copyLen);
                return true;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(nativeBuffer);
        }

        return false;
    }
}
