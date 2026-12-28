using System.Runtime.InteropServices;

namespace DeviceBatteryMonitor.App.Interop;

internal sealed class SingleInstanceManager : IDisposable
{
    private const string MutexName = @"Local\DeviceBatteryMonitor.SingleInstance.Mutex";
    public static readonly uint ShowWindowMessage = TrayNative.RegisterWindowMessageW("DeviceBatteryMonitor.ShowMainWindow");
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    private readonly Mutex _mutex;
    public bool IsPrimaryInstance { get; }

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public SingleInstanceManager()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;
    }

    public static void SignalExistingInstance()
    {
        PostMessageW(HwndBroadcast, ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (IsPrimaryInstance)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
    }
}
