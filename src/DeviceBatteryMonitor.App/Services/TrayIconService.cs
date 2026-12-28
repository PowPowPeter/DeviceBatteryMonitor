using System.Runtime.InteropServices;
using System.Windows.Interop;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.Core.Models;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App.Services;

/// <summary>
/// Управляет иконкой в системном трее Windows (Shell_NotifyIconW), всплывающими уведомлениями
/// и обработкой событий подключения/отключения устройств (WM_DEVICECHANGE).
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private static readonly uint TaskbarCreatedMessage = TrayNative.RegisterWindowMessageW("TaskbarCreated");

    private readonly HwndSource _messageWindow;
    private IntPtr _currentIcon = IntPtr.Zero;
    private bool _isAdded;
    private bool _disposed;
    private TrayNative.NotifyIconData _nid;

    public event EventHandler? LeftClicked;
    public event EventHandler? RightClicked;
    public event EventHandler? DoubleClicked;
    public event EventHandler? NotificationClicked;
    public event EventHandler? DeviceTopologyChanged;
    public event EventHandler? ShowExistingInstanceRequested;

    public IntPtr Handle => _messageWindow.Handle;

    public TrayIconService()
    {
        var p = new HwndSourceParameters("DeviceBatteryMonitorTrayHost")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _messageWindow = new HwndSource(p);
        _messageWindow.AddHook(WndProc);

        _nid = new TrayNative.NotifyIconData
        {
            CbSize = (uint)Marshal.SizeOf<TrayNative.NotifyIconData>(),
            HWnd = _messageWindow.Handle,
            UId = 1,
            UCallbackMessage = TrayNative.WM_TRAYICON,
            SzTip = "Device Battery Monitor",
            SzInfo = string.Empty,
            SzInfoTitle = string.Empty
        };

        UpdateIcon(null, false, false, BatteryLevelCategory.Unknown, "Device Battery Monitor — загрузка...");
    }

    public void UpdateFromDevices(IReadOnlyList<DeviceInfo> devices, string? pinnedDeviceId)
    {
        if (_disposed)
            return;

        var connected = devices.Where(d => d.IsConnected && !d.IsHidden).ToList();
        var connectedWithData = connected.Where(d => d.HasLiveBattery || d.IsCharging).ToList();

        DeviceInfo? trayDevice = null;
        if (!string.IsNullOrEmpty(pinnedDeviceId))
        {
            trayDevice = connected.FirstOrDefault(d => string.Equals(d.Id, pinnedDeviceId, StringComparison.OrdinalIgnoreCase));
        }

        trayDevice ??= connected
            .Where(d => d.BatteryPercentage.HasValue)
            .OrderBy(d => d.BatteryPercentage!.Value)
            .FirstOrDefault()
            ?? connectedWithData.FirstOrDefault()
            ?? connected.FirstOrDefault();

        string tooltip = BuildTooltip(connected);
        UpdateIcon(
            trayDevice?.BatteryPercentage,
            trayDevice?.IsCharging == true,
            connected.Count > 0,
            trayDevice?.LevelCategory ?? BatteryLevelCategory.Unknown,
            tooltip);
    }

    public void UpdateIcon(int? percentage, bool isCharging, bool hasDevices, BatteryLevelCategory fallback, string tooltip)
    {
        if (_disposed)
            return;

        bool darkTaskbar = IsSystemDarkTaskbar();
        bool hasLiveBatteryState = hasDevices && (percentage.HasValue || isCharging || fallback != BatteryLevelCategory.Unknown);

        IntPtr newIcon = hasLiveBatteryState
            ? TrayIconRenderer.CreateBatteryIcon(percentage, isCharging, darkTaskbar, hasDevices, fallback)
            : TrayIconRenderer.CreateAppIcon();

        if (newIcon == IntPtr.Zero && !hasLiveBatteryState)
            newIcon = TrayIconRenderer.CreateBatteryIcon(percentage, isCharging, darkTaskbar, hasDevices, fallback);

        if (newIcon == IntPtr.Zero)
            return;

        IntPtr oldIcon = _currentIcon;
        _currentIcon = newIcon;

        try
        {
            _nid.HIcon = newIcon;
            _nid.SzTip = tooltip.Length > 127 ? tooltip[..127] : tooltip;
            _nid.UFlags = TrayNative.NIF_ICON | TrayNative.NIF_TIP | TrayNative.NIF_MESSAGE | TrayNative.NIF_SHOWTIP;

            if (!_isAdded)
            {
                _isAdded = TrayNative.Shell_NotifyIconW(TrayNative.NIM_ADD, ref _nid);
            }
            else if (!TrayNative.Shell_NotifyIconW(TrayNative.NIM_MODIFY, ref _nid))
            {
                // Explorer мог перезапуститься — пробуем повторно добавить иконку в трей.
                _isAdded = TrayNative.Shell_NotifyIconW(TrayNative.NIM_ADD, ref _nid);
            }
        }
        finally
        {
            if (oldIcon != IntPtr.Zero && oldIcon != newIcon)
                TrayNative.DestroyIcon(oldIcon);
        }
    }

    public void ShowBalloonNotification(string title, string message, bool isWarning)
    {
        if (_disposed || !_isAdded)
            return;

        _nid.UFlags = TrayNative.NIF_INFO;
        _nid.SzInfoTitle = title.Length > 63 ? title[..63] : title;
        _nid.SzInfo = message.Length > 255 ? message[..255] : message;
        _nid.DwInfoFlags = (isWarning ? TrayNative.NIIF_WARNING : TrayNative.NIIF_INFO) | TrayNative.NIIF_RESPECT_QUIET_TIME;

        TrayNative.Shell_NotifyIconW(TrayNative.NIM_MODIFY, ref _nid);
    }

    private static string BuildTooltip(List<DeviceInfo> connected)
    {
        if (connected.Count == 0)
            return "Device Battery Monitor\nНет подключённых устройств";

        var lines = new List<string>();
        foreach (var d in connected.Take(4))
        {
            string val = d.BatteryPercentage.HasValue
                ? $"{d.BatteryPercentage.Value}%{(d.IsCharging ? " ⚡" : "")}"
                : d.IsCharging
                    ? "Зарядка"
                    : d.LevelCategory switch
                    {
                        BatteryLevelCategory.Full => "Полный",
                        BatteryLevelCategory.Medium => "Средний",
                        BatteryLevelCategory.Low => "Низкий",
                        BatteryLevelCategory.Empty => "Разряжен",
                        _ => "Нет данных"
                    };

            string name = d.DisplayName.Length > 20 ? d.DisplayName[..19] + "…" : d.DisplayName;
            lines.Add($"{name}: {val}");
        }

        if (connected.Count > 4)
            lines.Add($"И ещё: {connected.Count - 4}");

        string joined = string.Join("\n", lines);
        return joined.Length <= 127 ? joined : joined[..126] + "…";
    }

    private static bool IsSystemDarkTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int val)
                return val == 0;
        }
        catch
        {
        }
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TrayNative.WM_TRAYICON)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            switch (mouseMsg)
            {
                case TrayNative.WM_LBUTTONUP:
                    LeftClicked?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case TrayNative.WM_RBUTTONUP:
                    RightClicked?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case TrayNative.WM_LBUTTONDBLCLK:
                    DoubleClicked?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case TrayNative.NIN_BALLOONUSERCLICK:
                    NotificationClicked?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
            }
        }
        else if (msg == TrayNative.WM_DEVICECHANGE)
        {
            if ((int)(wParam.ToInt64() & 0xFFFFFFFF) == TrayNative.DBT_DEVNODES_CHANGED)
                DeviceTopologyChanged?.Invoke(this, EventArgs.Empty);
        }
        else if ((uint)msg == SingleInstanceManager.ShowWindowMessage)
        {
            ShowExistingInstanceRequested?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        else if (TaskbarCreatedMessage != 0 && (uint)msg == TaskbarCreatedMessage)
        {
            _isAdded = false;
            if (_currentIcon != IntPtr.Zero)
            {
                _nid.HIcon = _currentIcon;
                _nid.UFlags = TrayNative.NIF_ICON | TrayNative.NIF_TIP | TrayNative.NIF_MESSAGE | TrayNative.NIF_SHOWTIP;
                _isAdded = TrayNative.Shell_NotifyIconW(TrayNative.NIM_ADD, ref _nid);
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_isAdded)
        {
            TrayNative.Shell_NotifyIconW(TrayNative.NIM_DELETE, ref _nid);
            _isAdded = false;
        }

        if (_currentIcon != IntPtr.Zero)
        {
            TrayNative.DestroyIcon(_currentIcon);
            _currentIcon = IntPtr.Zero;
        }

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
