using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Native;

internal static class Kernel32Native
{
    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_OVERLAPPED = 0x40000000;

    public const uint WAIT_OBJECT_0 = 0x00000000;
    public const uint WAIT_TIMEOUT = 0x00000102;
    public const int ERROR_IO_PENDING = 997;

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeOverlappedEx
    {
        public IntPtr Internal;
        public IntPtr InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public IntPtr EventHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(
        SafeFileHandle hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        ref NativeOverlappedEx lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(
        SafeFileHandle hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        ref NativeOverlappedEx lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetOverlappedResult(
        SafeFileHandle hFile,
        ref NativeOverlappedEx lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr CreateEventW(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ResetEvent(IntPtr hEvent);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    public static bool WriteOverlapped(SafeFileHandle handle, byte[] buffer, int timeoutMs)
    {
        IntPtr hEvent = CreateEventW(IntPtr.Zero, true, false, null);
        if (hEvent == IntPtr.Zero)
            return false;

        var bufPin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var overlapped = new NativeOverlappedEx { EventHandle = hEvent };
            bool ok = WriteFile(handle, buffer, (uint)buffer.Length, out _, ref overlapped);
            if (ok)
                return true;

            int err = Marshal.GetLastWin32Error();
            if (err != ERROR_IO_PENDING)
                return false;

            uint safeTimeout = timeoutMs <= 0 ? 0u : (uint)timeoutMs;
            uint wait = WaitForSingleObject(hEvent, safeTimeout);
            if (wait == WAIT_OBJECT_0)
                return GetOverlappedResult(handle, ref overlapped, out _, false);

            CancelIoEx(handle, IntPtr.Zero);
            GetOverlappedResult(handle, ref overlapped, out _, true);
            return false;
        }
        finally
        {
            bufPin.Free();
            CloseHandle(hEvent);
        }
    }

    public static int ReadOverlapped(SafeFileHandle handle, byte[] buffer, int timeoutMs)
    {
        IntPtr hEvent = CreateEventW(IntPtr.Zero, true, false, null);
        if (hEvent == IntPtr.Zero)
            return -1;

        var bufPin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var overlapped = new NativeOverlappedEx { EventHandle = hEvent };
            bool ok = ReadFile(handle, buffer, (uint)buffer.Length, out uint bytesRead, ref overlapped);
            if (ok)
                return (int)bytesRead;

            int err = Marshal.GetLastWin32Error();
            if (err != ERROR_IO_PENDING)
                return -1;

            uint safeTimeout = timeoutMs <= 0 ? 0u : (uint)timeoutMs;
            uint wait = WaitForSingleObject(hEvent, safeTimeout);
            if (wait == WAIT_OBJECT_0)
            {
                if (GetOverlappedResult(handle, ref overlapped, out bytesRead, false))
                    return (int)bytesRead;
            }

            CancelIoEx(handle, IntPtr.Zero);
            GetOverlappedResult(handle, ref overlapped, out _, true);
            return -1;
        }
        finally
        {
            bufPin.Free();
            CloseHandle(hEvent);
        }
    }
}
