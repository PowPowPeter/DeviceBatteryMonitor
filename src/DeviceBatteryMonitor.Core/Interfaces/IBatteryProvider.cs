using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Interfaces;

/// <summary>
/// Источник данных об устройствах и уровне заряда батареи.
/// </summary>
public interface IBatteryProvider
{
    string Name { get; }

    /// <summary>
    /// Опрашивает доступные устройства. Не должен выбрасывать исключения при отсутствии прав или неподдерживаемом устройстве.
    /// </summary>
    Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken);
}
