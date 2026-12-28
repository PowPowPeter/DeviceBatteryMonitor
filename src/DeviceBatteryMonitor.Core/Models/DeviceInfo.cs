namespace DeviceBatteryMonitor.Core.Models;

/// <summary>
/// Объединённое представление беспроводного устройства для UI, трея и хранилища.
/// </summary>
public sealed class DeviceInfo
{
    public required string Id { get; init; }
    public string OriginalName { get; set; } = string.Empty;
    public string? CustomName { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? OriginalName : CustomName;

    public string? Manufacturer { get; set; }
    public DeviceCategory AutoCategory { get; set; } = DeviceCategory.Unknown;
    public DeviceCategory? CustomCategory { get; set; }
    public DeviceCategory EffectiveCategory => CustomCategory ?? AutoCategory;

    public ConnectionKind ConnectionKind { get; set; } = ConnectionKind.Unknown;
    public bool IsConnected { get; set; }

    /// <summary>Текущий точный процент заряда (если устройство подключено и передаёт данные).</summary>
    public int? BatteryPercentage { get; set; }

    /// <summary>Последний известный точный процент заряда (сохраняется между перезагрузками).</summary>
    public int? LastKnownPercentage { get; set; }

    /// <summary>Признак того, что сейчас показан сохранённый (кэшированный) процент.</summary>
    public bool IsBatteryFromCache { get; set; }

    public BatteryLevelCategory LevelCategory { get; set; } = BatteryLevelCategory.Unknown;
    public ChargingState ChargingState { get; set; } = ChargingState.Unknown;
    public BatteryDataSource Source { get; set; } = BatteryDataSource.None;

    public string? BluetoothAddress { get; set; }
    public ushort? VendorId { get; set; }
    public ushort? ProductId { get; set; }
    public string? Diagnostics { get; set; }
    public string? ExtraInfo { get; set; }

    public DateTimeOffset? LastSeenUtc { get; set; }
    public DateTimeOffset? LastBatteryUpdateUtc { get; set; }
    public bool IsHidden { get; set; }
    public bool IsPinnedToTray { get; set; }
    public bool ShowInHud { get; set; } = true;
    public bool ShowInTrayPanel { get; set; } = true;
    public bool ShowInCompactPanel { get; set; } = true;
    public int SortOrder { get; set; } = 0;
    public int? CustomWarningThreshold { get; set; }
    public int? CustomLowBatteryThreshold { get; set; }
    public int? CustomCriticalThreshold { get; set; }
    public bool NotificationsMuted { get; set; }
    public string? CustomIconColorHex { get; set; }
    public string? CustomBatteryColorHex { get; set; }
    public string? CustomGoodColorHex { get; set; }
    public string? CustomMediumColorHex { get; set; }
    public string? CustomLowZoneColorHex { get; set; }
    public string? CustomCriticalColorHex { get; set; }

    /// <summary>Приблизительная оценка оставшегося времени работы (ч) на основе реальной истории разряда.</summary>
    public double? EstimatedRemainingHours { get; set; }

    /// <summary>Скорость разряда (%/ч) на основе реальной истории разряда.</summary>
    public double? DrainRatePercentPerHour { get; set; }

    public int EffectiveWarningThreshold(int globalThreshold) =>
        CustomWarningThreshold.HasValue
            ? Math.Clamp(CustomWarningThreshold.Value, 10, 80)
            : Math.Clamp(globalThreshold, 10, 80);

    public int EffectiveLowThreshold(int globalThreshold) =>
        CustomLowBatteryThreshold.HasValue
            ? Math.Clamp(CustomLowBatteryThreshold.Value, 5, 50)
            : Math.Clamp(globalThreshold, 5, 50);

    public int EffectiveCriticalThreshold(int globalThreshold) =>
        CustomCriticalThreshold.HasValue
            ? Math.Clamp(CustomCriticalThreshold.Value, 5, 30)
            : Math.Clamp(globalThreshold, 5, 30);

    /// <summary>
    /// Нормализует HEX-цвет в верхний регистр формата "#RRGGBB" или возвращает null для некорректного ввода.
    /// Принимает "#rgb", "rgb", "#rrggbb", "rrggbb" (ASCII hex).
    /// </summary>
    public static string? NormalizeHexColor(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim();
        if (s.StartsWith('#'))
            s = s[1..];

        if (s.Length == 3)
        {
            if (!char.IsAsciiHexDigit(s[0]) || !char.IsAsciiHexDigit(s[1]) || !char.IsAsciiHexDigit(s[2]))
                return null;

            return $"#{char.ToUpperInvariant(s[0])}{char.ToUpperInvariant(s[0])}{char.ToUpperInvariant(s[1])}{char.ToUpperInvariant(s[1])}{char.ToUpperInvariant(s[2])}{char.ToUpperInvariant(s[2])}";
        }

        if (s.Length == 6)
        {
            for (int i = 0; i < 6; i++)
            {
                if (!char.IsAsciiHexDigit(s[i]))
                    return null;
            }

            return $"#{s.ToUpperInvariant()}";
        }

        return null;
    }

    /// <summary>Уровень, который можно показывать в карточке: текущий или последний известный.</summary>
    public int? DisplayPercentage => BatteryPercentage ?? LastKnownPercentage;

    public bool HasLiveBattery => IsConnected && (BatteryPercentage.HasValue || LevelCategory != BatteryLevelCategory.Unknown);
    public bool HasAnyBatteryData => BatteryPercentage.HasValue || LastKnownPercentage.HasValue || LevelCategory != BatteryLevelCategory.Unknown;
    public bool IsCharging => ChargingState is ChargingState.Charging or ChargingState.Wired;
    public bool IsLowBattery(int threshold)
    {
        int effective = EffectiveLowThreshold(threshold);
        return IsConnected &&
               !IsCharging &&
               ChargingState != ChargingState.Full &&
               ((BatteryPercentage.HasValue && BatteryPercentage.Value <= effective) ||
                (!BatteryPercentage.HasValue && LevelCategory is BatteryLevelCategory.Empty or BatteryLevelCategory.Low));
    }
}

/// <summary>
/// Набор пользовательских параметров оформления, видимости, порядка и порогов устройства.
/// </summary>
public sealed record DeviceCustomizationUpdate
{
    public required string DeviceId { get; init; }
    public string? CustomName { get; init; }
    public DeviceCategory? CustomCategory { get; init; }
    public string? CustomIconColorHex { get; init; }
    public string? CustomBatteryColorHex { get; init; }
    public bool ShowInHud { get; init; } = true;
    public bool ShowInTrayPanel { get; init; } = true;
    public bool ShowInCompactPanel { get; init; } = true;
    public int SortOrder { get; init; } = 0;
    public int? CustomWarningThreshold { get; init; }
    public int? CustomLowBatteryThreshold { get; init; }
    public int? CustomCriticalThreshold { get; init; }
    public bool NotificationsMuted { get; init; }
    public string? CustomGoodColorHex { get; init; }
    public string? CustomMediumColorHex { get; init; }
    public string? CustomLowZoneColorHex { get; init; }
    public string? CustomCriticalColorHex { get; init; }
}
