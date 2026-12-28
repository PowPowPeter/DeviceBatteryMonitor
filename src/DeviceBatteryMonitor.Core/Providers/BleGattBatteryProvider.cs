using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Читает стандартный Bluetooth LE GATT Battery Service (0x180F / 0x2A19) для подключённых BLE-устройств.
/// </summary>
public sealed class BleGattBatteryProvider : IBatteryProvider
{
    public string Name => "BLE GATT Battery Service";

    private static readonly TimeSpan PerDeviceTimeout = TimeSpan.FromSeconds(4);

    public async Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        var readings = new List<BatteryReading>();
        DeviceInformationCollection devices;

        try
        {
            string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            string[] props =
            [
                "System.Devices.Aep.IsConnected",
                "System.Devices.Aep.DeviceAddress",
                "System.Devices.ContainerId",
                "System.Devices.Aep.Bluetooth.Le.Appearance"
            ];
            devices = await DeviceInformation.FindAllAsync(selector, props).AsTask(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return readings;
        }

        foreach (var devInfo in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isConnected = devInfo.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var connObj) &&
                               connObj is bool b && b;
            if (!isConnected)
                continue;

            try
            {
                var reading = await ReadSingleBleDeviceAsync(devInfo, cancellationToken).ConfigureAwait(false);
                if (reading is not null)
                    readings.Add(reading);
            }
            catch
            {
                // Не прерываем опрос остальных устройств при таймауте или недоступности сервиса.
            }
        }

        return readings;
    }

    private static async Task<BatteryReading?> ReadSingleBleDeviceAsync(DeviceInformation devInfo, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(PerDeviceTimeout);

        using var bleDevice = await BluetoothLEDevice.FromIdAsync(devInfo.Id).AsTask(timeoutCts.Token).ConfigureAwait(false);
        if (bleDevice is null || bleDevice.ConnectionStatus != BluetoothConnectionStatus.Connected)
            return null;

        var servicesResult = await bleDevice.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached)
            .AsTask(timeoutCts.Token)
            .ConfigureAwait(false);

        if (servicesResult.Status != GattCommunicationStatus.Success || servicesResult.Services.Count == 0)
            return null;

        try
        {
            foreach (var service in servicesResult.Services)
            {
                var charResult = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached)
                    .AsTask(timeoutCts.Token)
                    .ConfigureAwait(false);

                if (charResult.Status != GattCommunicationStatus.Success || charResult.Characteristics.Count == 0)
                    continue;

                var ch = charResult.Characteristics[0];
                var readResult = await ch.ReadValueAsync(BluetoothCacheMode.Uncached)
                    .AsTask(timeoutCts.Token)
                    .ConfigureAwait(false);

                if (readResult.Status != GattCommunicationStatus.Success || readResult.Value is null || readResult.Value.Length == 0)
                {
                    readResult = await ch.ReadValueAsync(BluetoothCacheMode.Cached)
                        .AsTask(timeoutCts.Token)
                        .ConfigureAwait(false);
                }

                if (readResult.Status != GattCommunicationStatus.Success || readResult.Value is null || readResult.Value.Length == 0)
                    continue;

                byte rawLevel;
                using (var reader = DataReader.FromBuffer(readResult.Value))
                {
                    rawLevel = reader.ReadByte();
                }

                if (rawLevel > 100)
                    continue;

                string? addr = NormalizeAddress(bleDevice.BluetoothAddress);
                Guid? containerId = devInfo.Properties.TryGetValue("System.Devices.ContainerId", out var cObj) && cObj is Guid g
                    ? g
                    : null;

                return new BatteryReading
                {
                    Id = addr is not null ? $"bt:{addr}" : $"ble:{bleDevice.DeviceId}",
                    ContainerId = containerId,
                    Name = string.IsNullOrWhiteSpace(bleDevice.Name) ? devInfo.Name : bleDevice.Name,
                    ConnectionKind = ConnectionKind.BluetoothLe,
                    IsConnected = true,
                    BatteryPercentage = rawLevel,
                    ChargingState = ChargingState.Discharging,
                    Source = BatteryDataSource.BleGatt,
                    Priority = 95,
                    BluetoothAddress = addr
                };
            }
        }
        finally
        {
            foreach (var service in servicesResult.Services)
                service.Dispose();
        }

        return null;
    }

    private static string NormalizeAddress(ulong btAddr) => btAddr.ToString("X12");
}
