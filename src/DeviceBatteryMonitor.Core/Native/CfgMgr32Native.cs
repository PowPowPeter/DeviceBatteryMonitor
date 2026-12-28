using System.Runtime.InteropServices;

namespace DeviceBatteryMonitor.Core.Native;

internal static class CfgMgr32Native
{
    public const uint CR_SUCCESS = 0x00000000;
    public const uint DN_STARTED = 0x00000008;
    public const uint DN_HAS_PROBLEM = 0x00000400;

    [DllImport("cfgmgr32.dll")]
    public static extern uint CM_Get_DevNode_Status(
        out uint pulStatus,
        out uint pulProblemNumber,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern uint CM_Get_Parent(
        out uint pdnDevInst,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern uint CM_Get_DevNode_PropertyW(
        uint dnDevInst,
        ref DevPropKey propertyKey,
        out uint propertyType,
        IntPtr propertyBuffer,
        ref uint propertyBufferSize,
        uint ulFlags);

    public static bool IsDeviceStarted(uint devInst)
    {
        uint cr = CM_Get_DevNode_Status(out uint status, out _, devInst, 0);
        return cr == CR_SUCCESS && (status & DN_STARTED) != 0;
    }
}
