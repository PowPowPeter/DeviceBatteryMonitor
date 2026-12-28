using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using Windows.Gaming.Input;
using Windows.System.Power;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Получает заряд геймпадов через Windows.Gaming.Input (точный расчёт из мВт·ч) и XInput (Xbox Wireless Adapter / проводной).
/// Не выдумывает проценты, если XInput возвращает только дискретный уровень (Low/Medium/Full).
/// </summary>
public sealed class GamepadBatteryProvider : IBatteryProvider
{
    public string Name => "Windows.Gaming.Input & XInput";

    public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<BatteryReading>>(() =>
        {
            var readings = new List<BatteryReading>();

            // 1. Windows.Gaming.Input (может возвращать точный остаток и полную ёмкость)
            try
            {
                var gamepads = Gamepad.Gamepads;
                for (int i = 0; i < gamepads.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pad = gamepads[i];
                    var report = pad.TryGetBatteryReport();
                    if (report is null)
                        continue;

                    int? pct = null;
                    string? extra = null;
                    if (report.RemainingCapacityInMilliwattHours.HasValue &&
                        report.FullChargeCapacityInMilliwattHours.HasValue &&
                        report.FullChargeCapacityInMilliwattHours.Value > 0)
                    {
                        double ratio = (double)report.RemainingCapacityInMilliwattHours.Value / report.FullChargeCapacityInMilliwattHours.Value;
                        pct = Math.Clamp((int)Math.Round(ratio * 100.0), 0, 100);
                        extra = $"{report.RemainingCapacityInMilliwattHours.Value} / {report.FullChargeCapacityInMilliwattHours.Value} мВт·ч";
                    }

                    var charging = report.Status switch
                    {
                        BatteryStatus.Charging => ChargingState.Charging,
                        BatteryStatus.Discharging => ChargingState.Discharging,
                        BatteryStatus.Idle => pct == 100 ? ChargingState.Full : ChargingState.Unknown,
                        _ => ChargingState.Unknown
                    };

                    if (pct.HasValue || charging != ChargingState.Unknown)
                    {
                        readings.Add(new BatteryReading
                        {
                            Id = $"wgi:gamepad-{i}",
                            Name = gamepads.Count > 1 ? $"Игровой контроллер {i + 1}" : "Игровой контроллер",
                            CategoryHint = DeviceCategory.Gamepad,
                            ConnectionKind = ConnectionKind.Unknown,
                            IsConnected = true,
                            BatteryPercentage = pct,
                            ChargingState = charging,
                            Source = BatteryDataSource.WindowsGamingInput,
                            Priority = pct.HasValue ? 96 : 60,
                            ExtraInfo = extra,
                            Diagnostics = pct.HasValue ? null : "Контроллер не сообщил точную ёмкость в процентах."
                        });
                    }
                }
            }
            catch
            {
                // WGI может быть недоступен в отдельных окружениях.
            }

            // 2. XInput (Xbox Wireless Adapter USB-приёмник и XInput-совместимые контроллеры)
            try
            {
                for (uint userIndex = 0; userIndex < 4; userIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    uint stateRes = XInputNative.XInputGetState(userIndex, out _);
                    if (stateRes != XInputNative.ERROR_SUCCESS)
                        continue;

                    uint batRes = XInputNative.XInputGetBatteryInformation(
                        userIndex,
                        XInputNative.BATTERY_DEVTYPE_GAMEPAD,
                        out var info);

                    if (batRes != XInputNative.ERROR_SUCCESS)
                        continue;

                    if (info.BatteryType == XInputNative.BATTERY_TYPE_DISCONNECTED)
                        continue;

                    var (levelCat, charging, connection, extra, diag) = MapXInputBattery(info);

                    readings.Add(new BatteryReading
                    {
                        Id = $"xinput:gamepad-{userIndex}",
                        Name = $"Геймпад Xbox (слот {userIndex + 1})",
                        Manufacturer = "Microsoft",
                        CategoryHint = DeviceCategory.Gamepad,
                        ConnectionKind = connection,
                        IsConnected = true,
                        BatteryPercentage = null, // XInput не даёт точный процент — не выдумываем!
                        LevelCategory = levelCat,
                        ChargingState = charging,
                        Source = BatteryDataSource.XInput,
                        Priority = 55,
                        ExtraInfo = extra,
                        Diagnostics = diag
                    });
                }
            }
            catch
            {
                // xinput1_4.dll может отсутствовать или вернуть ошибку.
            }

            return readings;
        }, cancellationToken);
    }

    internal static (BatteryLevelCategory Level, ChargingState Charging, ConnectionKind Connection, string? Extra, string? Diag)
        MapXInputBattery(XInputNative.XInputBatteryInformation info)
    {
        if (info.BatteryType == XInputNative.BATTERY_TYPE_WIRED)
        {
            return (BatteryLevelCategory.Unknown, ChargingState.Wired, ConnectionKind.UsbWired,
                "Проводное подключение", "XInput сообщает о питании по кабелю без точного процента.");
        }

        string typeLabel = info.BatteryType switch
        {
            XInputNative.BATTERY_TYPE_ALKALINE => "Щелочные батарейки",
            XInputNative.BATTERY_TYPE_NIMH => "Аккумулятор NiMH",
            _ => "Неизвестный тип питания"
        };

        var level = info.BatteryLevel switch
        {
            XInputNative.BATTERY_LEVEL_EMPTY => BatteryLevelCategory.Empty,
            XInputNative.BATTERY_LEVEL_LOW => BatteryLevelCategory.Low,
            XInputNative.BATTERY_LEVEL_MEDIUM => BatteryLevelCategory.Medium,
            XInputNative.BATTERY_LEVEL_FULL => BatteryLevelCategory.Full,
            _ => BatteryLevelCategory.Unknown
        };

        return (level, ChargingState.Discharging, ConnectionKind.UsbReceiver, typeLabel,
            "XInput предоставляет только градацию уровня (пусто / низкий / средний / полный), а не точный процент.");
    }
}
