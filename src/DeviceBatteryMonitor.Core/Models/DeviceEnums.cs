namespace DeviceBatteryMonitor.Core.Models;

public enum DeviceCategory
{
    Unknown = 0,
    Mouse = 1,
    Keyboard = 2,
    Headphones = 3,
    Gamepad = 4,
    Earbuds = 5,
    Speaker = 6,
    Stylus = 7,
    Other = 8,
    Controller = 9
}

public enum ConnectionKind
{
    Unknown = 0,
    Bluetooth = 1,
    BluetoothLe = 2,
    UsbReceiver = 3,
    UsbWired = 4
}

public enum ChargingState
{
    Unknown = 0,
    Discharging = 1,
    Charging = 2,
    Full = 3,
    Wired = 4,
    Error = 5
}

public enum BatteryLevelCategory
{
    Unknown = 0,
    Empty = 1,
    Low = 2,
    Medium = 3,
    Full = 4
}

public enum BatteryDataSource
{
    None = 0,
    BluetoothPnp = 1,
    BleGatt = 2,
    WindowsGamingInput = 3,
    XInput = 4,
    HidStandard = 5,
    LogitechHidpp = 6,
    SonyDualShock = 7,
    Cached = 8
}

public enum AppThemeMode
{
    System = 0,
    Dark = 1,
    Light = 2
}

public enum AppLanguage
{
    Ru = 0,
    En = 1,
    De = 2
}

public enum AccentPreset
{
    Sky = 0,
    Emerald = 1,
    Violet = 2,
    Amber = 3,
    Rose = 4
}

public enum CardDensity
{
    Comfortable = 0,
    Compact = 1
}

public enum CornerRadiusLevel
{
    Sharp = 0,
    Subtle = 1,
    Rounded = 2,
    Extra = 3
}

public enum HistoryTimeRange
{
    Day = 0,
    Week = 1,
    Month = 2,
    All = 3
}

public enum UpdateCheckFrequency
{
    Manual = 0,
    Daily = 1,
    Every3Days = 2,
    Weekly = 3
}
