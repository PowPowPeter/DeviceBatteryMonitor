using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

public enum AlertKind
{
    LowBattery = 0,
    FullCharge = 1,
    Connected = 2,
    Disconnected = 3,
    WarningBattery = 4,
    CriticalBattery = 5,
    DataUnavailable = 6,
    ConnectionError = 7
}

public readonly record struct AlertNotification(
    string Title,
    string Message,
    bool IsWarning,
    AlertKind Kind = AlertKind.LowBattery,
    string DeviceName = "",
    int? BatteryPercentage = null,
    DeviceCategory DeviceCategory = DeviceCategory.Unknown,
    string DeviceId = "");

/// <summary>
/// Отслеживает 3 уровня заряда (предупреждение 30%, низкий 20%, критический 10% — с гистерезисом +5%
/// и индивидуальным порогом), полную зарядку, подключение и отключение.
/// </summary>
public sealed class LowBatteryAlertTracker
{
    private readonly HashSet<string> _warningAlertSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lowAlertSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _criticalAlertSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fullAlertSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unavailableAlertSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _lastConnectionState = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public List<AlertNotification> Evaluate(IReadOnlyCollection<DeviceInfo> devices, AppSettings settings)
    {
        var alerts = new List<AlertNotification>();

        foreach (var device in devices)
        {
            if (device.IsHidden)
                continue;

            bool muted = device.NotificationsMuted;
            int warnBase = device.EffectiveWarningThreshold(settings.WarningBatteryThreshold);
            int critBase = device.EffectiveCriticalThreshold(settings.CriticalBatteryThreshold);
            int lowThreshold = device.EffectiveLowThreshold(settings.LowBatteryThreshold);
            int warnThreshold = Math.Max(lowThreshold + 1, warnBase);
            int critThreshold = Math.Min(lowThreshold - 1, critBase);
            if (critThreshold < 5) critThreshold = Math.Min(lowThreshold, 5);

            // Подключение / отключение (после первого опроса, чтобы не спамить на старте)
            if (_initialized && !muted && settings.NotifyOnConnectionChange &&
                _lastConnectionState.TryGetValue(device.Id, out bool prevConnected) &&
                prevConnected != device.IsConnected)
            {
                alerts.Add(new AlertNotification(
                    device.DisplayName,
                    device.IsConnected
                        ? FormatConnectedMessage(device)
                        : "Устройство отключено.",
                    false,
                    device.IsConnected ? AlertKind.Connected : AlertKind.Disconnected,
                    device.DisplayName,
                    device.IsConnected ? device.BatteryPercentage : device.LastKnownPercentage,
                    device.EffectiveCategory,
                    device.Id));
            }

            _lastConnectionState[device.Id] = device.IsConnected;

            if (!device.IsConnected)
                continue;

            if (device.IsCharging || device.ChargingState == ChargingState.Full)
            {
                _warningAlertSent.Remove(device.Id);
                _lowAlertSent.Remove(device.Id);
                _criticalAlertSent.Remove(device.Id);
            }
            else if (device.BatteryPercentage.HasValue)
            {
                int pct = device.BatteryPercentage.Value;

                // Сброс гистерезиса (+5%)
                if (pct >= critThreshold + 5) _criticalAlertSent.Remove(device.Id);
                if (pct >= lowThreshold + 5) _lowAlertSent.Remove(device.Id);
                if (pct >= warnThreshold + 5) _warningAlertSent.Remove(device.Id);

                // Выбираем только самый серьёзный непройденный порог за один цикл
                if (pct <= critThreshold && settings.NotifyOnCriticalBattery && !muted)
                {
                    if (_criticalAlertSent.Add(device.Id))
                    {
                        _lowAlertSent.Add(device.Id);
                        _warningAlertSent.Add(device.Id);
                        alerts.Add(new AlertNotification(
                            $"Критический заряд: {device.DisplayName}",
                            $"Срочно зарядите устройство (осталось {pct}%).",
                            true,
                            AlertKind.CriticalBattery,
                            device.DisplayName,
                            pct,
                            device.EffectiveCategory,
                            device.Id));
                    }
                }
                else if (pct <= lowThreshold && settings.NotifyOnLowBattery && !muted)
                {
                    if (_lowAlertSent.Add(device.Id))
                    {
                        _warningAlertSent.Add(device.Id);
                        alerts.Add(new AlertNotification(
                            $"Низкий заряд: {device.DisplayName}",
                            $"Пожалуйста, зарядите устройство (осталось {pct}% заряда).",
                            true,
                            AlertKind.LowBattery,
                            device.DisplayName,
                            pct,
                            device.EffectiveCategory,
                            device.Id));
                    }
                }
                else if (pct <= warnThreshold && settings.NotifyOnWarningBattery && !muted)
                {
                    if (_warningAlertSent.Add(device.Id))
                    {
                        alerts.Add(new AlertNotification(
                            $"Предупреждение о заряде: {device.DisplayName}",
                            $"Уровень заряда снизился до {pct}%.",
                            false,
                            AlertKind.WarningBattery,
                            device.DisplayName,
                            pct,
                            device.EffectiveCategory,
                            device.Id));
                    }
                }
            }
            else if (device.LevelCategory is BatteryLevelCategory.Empty or BatteryLevelCategory.Low)
            {
                if (!muted && settings.NotifyOnLowBattery && _lowAlertSent.Add(device.Id))
                {
                    alerts.Add(new AlertNotification(
                        $"Низкий заряд: {device.DisplayName}",
                        "Пожалуйста, зарядите устройство (низкий уровень заряда).",
                        true,
                        AlertKind.LowBattery,
                        device.DisplayName,
                        null,
                        device.EffectiveCategory,
                        device.Id));
                }
            }
            else if (device.LevelCategory is BatteryLevelCategory.Medium or BatteryLevelCategory.Full)
            {
                _lowAlertSent.Remove(device.Id);
            }
            else if (!device.HasLiveBattery && !muted && settings.NotifyOnDataUnavailable && _unavailableAlertSent.Add(device.Id))
            {
                alerts.Add(new AlertNotification(
                    $"Нет данных о заряде: {device.DisplayName}",
                    string.IsNullOrWhiteSpace(device.Diagnostics)
                        ? "Устройство не передаёт уровень заряда."
                        : device.Diagnostics!,
                    false,
                    AlertKind.DataUnavailable,
                    device.DisplayName,
                    null,
                    device.EffectiveCategory,
                    device.Id));
            }

            if (device.HasLiveBattery)
                _unavailableAlertSent.Remove(device.Id);

            if (device.ChargingState == ChargingState.Error)
            {
                if (!muted && settings.NotifyOnConnectionError && _unavailableAlertSent.Add("err:" + device.Id))
                {
                    alerts.Add(new AlertNotification(
                        $"Ошибка устройства: {device.DisplayName}",
                        "Обнаружена ошибка питания или подключения.",
                        true,
                        AlertKind.ConnectionError,
                        device.DisplayName,
                        device.BatteryPercentage,
                        device.EffectiveCategory,
                        device.Id));
                }
            }
            else
            {
                _unavailableAlertSent.Remove("err:" + device.Id);
            }

            // Полный заряд
            if (device.BatteryPercentage == 100 || device.ChargingState == ChargingState.Full)
            {
                if (!muted && settings.NotifyOnFullCharge && _fullAlertSent.Add(device.Id) &&
                    device.ChargingState is ChargingState.Full or ChargingState.Charging)
                {
                    alerts.Add(new AlertNotification(
                        $"Устройство заряжено: {device.DisplayName}",
                        "Батарея полностью заряжена (100%).",
                        false,
                        AlertKind.FullCharge,
                        device.DisplayName,
                        100,
                        device.EffectiveCategory,
                        device.Id));
                }
            }
            else if (device.BatteryPercentage.HasValue && device.BatteryPercentage.Value < 95)
            {
                _fullAlertSent.Remove(device.Id);
            }
        }

        _initialized = true;
        return alerts;
    }

    public void ResetDevice(string deviceId)
    {
        _warningAlertSent.Remove(deviceId);
        _lowAlertSent.Remove(deviceId);
        _criticalAlertSent.Remove(deviceId);
        _fullAlertSent.Remove(deviceId);
        _unavailableAlertSent.Remove(deviceId);
        _unavailableAlertSent.Remove("err:" + deviceId);
    }

    private static string FormatConnectedMessage(DeviceInfo device) =>
        device.BatteryPercentage.HasValue
            ? $"Устройство подключено — заряд {device.BatteryPercentage.Value}%."
            : "Устройство подключено.";
}
