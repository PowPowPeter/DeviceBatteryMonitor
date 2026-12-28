namespace DeviceBatteryMonitor.Core.Models;

/// <summary>
/// Сырые данные об одном устройстве или показании батареи, полученные от конкретного Windows API провайдера.
/// </summary>
public sealed class BatteryReading
{
    /// <summary>Стабильный идентификатор устройства внутри провайдера (или общий ключ для объединения).</summary>
    public required string Id { get; init; }

    /// <summary>ContainerId Windows PnP для объединения нескольких узлов одного физического устройства.</summary>
    public Guid? ContainerId { get; init; }

    /// <summary>Отображаемое имя, полученное от Windows или протокола устройства.</summary>
    public required string Name { get; init; }

    /// <summary>Производитель, если известен.</summary>
    public string? Manufacturer { get; init; }

    /// <summary>Категория устройства (если провайдер смог определить её точно).</summary>
    public DeviceCategory CategoryHint { get; init; } = DeviceCategory.Unknown;

    /// <summary>Тип подключения.</summary>
    public ConnectionKind ConnectionKind { get; init; } = ConnectionKind.Unknown;

    /// <summary>Признак активного подключения устройства в момент опроса.</summary>
    public bool IsConnected { get; init; }

    /// <summary>Точный процент заряда (0–100) или null, если устройство не сообщает процент.</summary>
    public int? BatteryPercentage { get; init; }

    /// <summary>Дискретный уровень заряда (например, для XInput), если точный процент недоступен.</summary>
    public BatteryLevelCategory LevelCategory { get; init; } = BatteryLevelCategory.Unknown;

    /// <summary>Состояние зарядки.</summary>
    public ChargingState ChargingState { get; init; } = ChargingState.Unknown;

    /// <summary>Источник данных о батарее.</summary>
    public BatteryDataSource Source { get; init; } = BatteryDataSource.None;

    /// <summary>Приоритет показания при объединении данных из нескольких провайдеров (чем выше, тем точнее).</summary>
    public int Priority { get; init; }

    /// <summary>Bluetooth-адрес без разделителей (в верхнем регистре), если известен.</summary>
    public string? BluetoothAddress { get; init; }

    /// <summary>USB/HID Vendor ID.</summary>
    public ushort? VendorId { get; init; }

    /// <summary>USB/HID Product ID.</summary>
    public ushort? ProductId { get; init; }

    /// <summary>Короткая техническая заметка о том, почему процент может быть недоступен.</summary>
    public string? Diagnostics { get; init; }

    /// <summary>Класс устройства Bluetooth (CoD) или appearance для точной классификации иконки.</summary>
    public uint? ClassOfDevice { get; init; }

    /// <summary>Время последнего подключения по данным Windows (UTC).</summary>
    public DateTimeOffset? LastConnectedUtc { get; init; }

    /// <summary>Время получения показания (UTC).</summary>
    public DateTimeOffset ObservedUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Дополнительные сведения (например, тип батареек или ёмкость в мВт·ч).</summary>
    public string? ExtraInfo { get; init; }
}
