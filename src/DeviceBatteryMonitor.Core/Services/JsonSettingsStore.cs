using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Атомарное JSON-хранилище настроек, устройств и истории.
/// Поддерживает Portable Mode (файл portable.flag рядом с EXE или флаг --portable -> подпапка Data).
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    public const string PortableFlagFileName = "portable.flag";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;
    private readonly string _devicesPath;
    private readonly string _historyPath;
    private readonly object _lock = new();

    public string StorageDirectory { get; }
    public bool IsPortableMode { get; }

    public JsonSettingsStore(string? customDirectory = null, bool isPortableMode = false)
    {
        if (!string.IsNullOrWhiteSpace(customDirectory))
        {
            StorageDirectory = customDirectory;
            IsPortableMode = isPortableMode;
        }
        else
        {
            var resolved = ResolveDefaultStorage(Environment.GetCommandLineArgs(), AppContext.BaseDirectory);
            StorageDirectory = resolved.Directory;
            IsPortableMode = resolved.IsPortable;
        }

        _settingsPath = Path.Combine(StorageDirectory, "settings.json");
        _devicesPath = Path.Combine(StorageDirectory, "devices.json");
        _historyPath = Path.Combine(StorageDirectory, "history.json");
    }

    public static (string Directory, bool IsPortable) ResolveDefaultStorage(string[] args, string baseDirectory)
    {
        bool flagArg = args.Any(a => a.Equals("--portable", StringComparison.OrdinalIgnoreCase));
        string flagPath = Path.Combine(baseDirectory, PortableFlagFileName);
        bool flagFile = File.Exists(flagPath);

        if (flagArg || flagFile)
        {
            string portableDir = Path.Combine(baseDirectory, "Data");
            return (portableDir, true);
        }

        return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeviceBatteryMonitor"), false);
    }

    public static bool SetPortableFlagFile(string baseDirectory, bool enable)
    {
        try
        {
            string flagPath = Path.Combine(baseDirectory, PortableFlagFileName);
            if (enable)
            {
                File.WriteAllText(flagPath, "Portable mode enabled for Device Battery Monitor.\n", Encoding.UTF8);
            }
            else if (File.Exists(flagPath))
            {
                File.Delete(flagPath);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public AppSettings LoadSettings()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_settingsPath))
                    return new AppSettings();

                string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                NormalizeSettings(settings);
                return settings;
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        NormalizeSettings(settings);
        lock (_lock)
        {
            AtomicWrite(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
    }

    public List<StoredDeviceRecord> LoadDevices()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_devicesPath))
                    return [];

                string json = File.ReadAllText(_devicesPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<StoredDeviceRecord>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void SaveDevices(IReadOnlyCollection<StoredDeviceRecord> devices)
    {
        lock (_lock)
        {
            AtomicWrite(_devicesPath, JsonSerializer.Serialize(devices, JsonOptions));
        }
    }

    public List<DeviceHistoryLog> LoadHistory()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_historyPath))
                    return [];

                string json = File.ReadAllText(_historyPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<DeviceHistoryLog>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void SaveHistory(IReadOnlyCollection<DeviceHistoryLog> history)
    {
        lock (_lock)
        {
            AtomicWrite(_historyPath, JsonSerializer.Serialize(history, JsonOptions));
        }
    }

    public BackupBundle CreateBackupBundle()
    {
        return new BackupBundle
        {
            FormatVersion = 1,
            CreatedUtc = DateTimeOffset.UtcNow,
            AppVersion = "1.1.0",
            Settings = LoadSettings(),
            Devices = LoadDevices(),
            History = LoadHistory()
        };
    }

    public void RestoreBackupBundle(BackupBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var settings = bundle.Settings ?? new AppSettings();
        NormalizeSettings(settings);

        lock (_lock)
        {
            AtomicWrite(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions));
            AtomicWrite(_devicesPath, JsonSerializer.Serialize(bundle.Devices ?? [], JsonOptions));
            AtomicWrite(_historyPath, JsonSerializer.Serialize(bundle.History ?? [], JsonOptions));
        }
    }

    public void ExportBackupToFile(string filePath)
    {
        var bundle = CreateBackupBundle();
        string json = JsonSerializer.Serialize(bundle, JsonOptions);
        AtomicWrite(filePath, json);
    }

    public BackupBundle ImportBackupFromFile(string filePath)
    {
        string json = File.ReadAllText(filePath, Encoding.UTF8);
        var bundle = JsonSerializer.Deserialize<BackupBundle>(json, JsonOptions)
            ?? throw new InvalidDataException("Файл резервной копии пуст или повреждён.");

        if (bundle.FormatVersion < 1 || bundle.Settings is null)
            throw new InvalidDataException("Неподдерживаемый формат резервной копии.");

        RestoreBackupBundle(bundle);
        return bundle;
    }

    private static void NormalizeSettings(AppSettings s)
    {
        s.RefreshIntervalSeconds = Math.Clamp(s.RefreshIntervalSeconds, 10, 3600);
        s.GamingModeRefreshIntervalSeconds = Math.Clamp(s.GamingModeRefreshIntervalSeconds, 30, 3600);
        s.PowerSaverRefreshIntervalSeconds = Math.Clamp(s.PowerSaverRefreshIntervalSeconds, 60, 3600);
        s.WarningBatteryThreshold = Math.Clamp(s.WarningBatteryThreshold, 10, 60);
        s.LowBatteryThreshold = Math.Clamp(s.LowBatteryThreshold, 5, 50);
        s.CriticalBatteryThreshold = Math.Clamp(s.CriticalBatteryThreshold, 5, 30);
        s.HudOpacity = Math.Clamp(s.HudOpacity, 0.40, 1.0);
        s.HudScale = Math.Clamp(s.HudScale, 0.80, 1.40);
        if (string.IsNullOrWhiteSpace(s.HudHotkey))
            s.HudHotkey = "Ctrl+Alt+B";

        s.Profiles ??= [];
        if (s.Profiles.Count == 0)
        {
            s.Profiles.AddRange([
                new DeviceProfile { Id = "default", Name = "Default", Theme = s.Theme, AccentPreset = s.AccentPreset, RefreshIntervalSeconds = s.RefreshIntervalSeconds },
                new DeviceProfile { Id = "work", Name = "Work", Theme = AppThemeMode.Light, AccentPreset = AccentPreset.Sky, RefreshIntervalSeconds = 60, HudEnabled = false },
                new DeviceProfile { Id = "gaming", Name = "Gaming", Theme = AppThemeMode.Dark, AccentPreset = AccentPreset.Violet, RefreshIntervalSeconds = 120, GamingModeEnabled = true, HudEnabled = true }
            ]);
        }

        if (string.IsNullOrWhiteSpace(s.ActiveProfileId) || !s.Profiles.Any(p => p.Id == s.ActiveProfileId))
            s.ActiveProfileId = s.Profiles[0].Id;
    }

    private void AtomicWrite(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, path, overwrite: true);
    }
}
