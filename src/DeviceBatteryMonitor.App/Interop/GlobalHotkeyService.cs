using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeviceBatteryMonitor.App.Interop;

/// <summary>
/// Регистрирует глобальную горячую клавишу Windows (например, Ctrl+Alt+B) для показа/скрытия Floating HUD.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x5B21;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;
    private bool _registered;
    private bool _disposed;

    public bool IsRegistered => _registered;
    public string ActiveHotkeyText { get; private set; } = string.Empty;
    public event EventHandler? HotkeyPressed;

    public GlobalHotkeyService(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            throw new ArgumentException("Invalid HWND for hotkey registration.", nameof(hwnd));

        _source = HwndSource.FromHwnd(hwnd) ?? throw new InvalidOperationException("Invalid HWND for hotkey registration.");
        _source.AddHook(WndProc);
    }

    public bool Register(string? hotkeyText)
    {
        if (_disposed || _source.IsDisposed)
            return false;

        IntPtr hwnd = _source.Handle;
        if (hwnd == IntPtr.Zero)
            return false;

        Unregister();
        ActiveHotkeyText = string.IsNullOrWhiteSpace(hotkeyText) ? "Ctrl+Alt+B" : hotkeyText.Trim();

        if (!TryParseHotkey(ActiveHotkeyText, out uint modifiers, out uint vk))
            return false;

        _registered = RegisterHotKey(hwnd, HotkeyId, modifiers | MOD_NOREPEAT, vk);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered)
            return;

        if (!_source.IsDisposed)
        {
            IntPtr hwnd = _source.Handle;
            if (hwnd != IntPtr.Zero)
                UnregisterHotKey(hwnd, HotkeyId);
        }

        _registered = false;
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        string keyPart = parts[^1];
        for (int i = 0; i < parts.Length - 1; i++)
        {
            string mod = parts[i].ToUpperInvariant();
            if (mod is "CTRL" or "CONTROL") modifiers |= MOD_CONTROL;
            else if (mod == "ALT") modifiers |= MOD_ALT;
            else if (mod == "SHIFT") modifiers |= MOD_SHIFT;
            else if (mod is "WIN" or "WINDOWS") modifiers |= MOD_WIN;
            else return false;
        }

        if (Enum.TryParse<Key>(keyPart, ignoreCase: true, out var wpfKey))
        {
            int virtualKey = KeyInterop.VirtualKeyFromKey(wpfKey);
            if (virtualKey > 0)
            {
                vk = (uint)virtualKey;
                return modifiers != 0;
            }
        }

        return false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Unregister();
        if (!_source.IsDisposed)
            _source.RemoveHook(WndProc);
    }
}
