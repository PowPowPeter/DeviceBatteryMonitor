using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Interfaces;

public interface ISettingsStore
{
    string StorageDirectory { get; }
    bool IsPortableMode { get; }
    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);
    List<StoredDeviceRecord> LoadDevices();
    void SaveDevices(IReadOnlyCollection<StoredDeviceRecord> devices);
    List<DeviceHistoryLog> LoadHistory();
    void SaveHistory(IReadOnlyCollection<DeviceHistoryLog> history);
    BackupBundle CreateBackupBundle();
    void RestoreBackupBundle(BackupBundle bundle);
    void ExportBackupToFile(string filePath);
    BackupBundle ImportBackupFromFile(string filePath);
}
