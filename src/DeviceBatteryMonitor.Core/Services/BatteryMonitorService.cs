using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

public sealed class DevicesUpdatedEventArgs : EventArgs
{
    public required IReadOnlyList<DeviceInfo> Devices { get; init; }
    public required DateTimeOffset UpdatedUtc { get; init; }
}

/// <summary>
/// Главный сервис мониторинга: периодический и ручной опрос провайдеров, объединение устройств,
/// запись истории, прогноз времени работы, сохранение состояния на диск и отправка уведомлений.
/// </summary>
public sealed class BatteryMonitorService : IDisposable
{
    private readonly IReadOnlyList<IBatteryProvider> _providers;
    private readonly ISettingsStore _store;
    private readonly INotificationService _notifications;
    private readonly DeviceAggregator _aggregator = new();
    private readonly LowBatteryAlertTracker _alertTracker = new();
    private readonly BatteryAnalyticsService _analytics = new();
    private readonly SemaphoreSlim _pollLock = new(1, 1);

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private CancellationTokenSource? _debounceCts;
    private readonly object _loopLock = new();
    private readonly object _debounceLock = new();
    private readonly object _devicesLock = new();
    private readonly object _alertLock = new();
    private bool _disposed;

    private List<StoredDeviceRecord> _storedDevices;
    private volatile List<DeviceInfo> _currentDevices = [];
    private AppSettings _settings;

    public Func<AlertNotification, (string Title, string Message)>? AlertLocalizer { get; set; }
    public Action<AlertNotification, string, string>? CustomAlertHandler { get; set; }

    public event EventHandler<DevicesUpdatedEventArgs>? DevicesUpdated;

    public AppSettings Settings => _settings;
    public IReadOnlyList<DeviceInfo> CurrentDevices => _currentDevices;
    public DateTimeOffset? LastUpdatedUtc { get; private set; }
    public BatteryAnalyticsService Analytics => _analytics;

    public BatteryMonitorService(
        IReadOnlyList<IBatteryProvider> providers,
        ISettingsStore store,
        INotificationService notifications)
    {
        _providers = providers;
        _store = store;
        _notifications = notifications;

        _settings = _store.LoadSettings();
        _storedDevices = _store.LoadDevices();
        _analytics.Load(_store.LoadHistory());
        _currentDevices = _aggregator.Aggregate([], _storedDevices, _settings.PinnedTrayDeviceId, DateTimeOffset.UtcNow);
        AttachRuntimeEstimates(_currentDevices);
    }

    public void Start()
    {
        lock (_loopLock)
        {
            if (_disposed || _loopCts is not null)
                return;

            var cts = new CancellationTokenSource();
            _loopCts = cts;
            _loopTask = RunPollingLoopAsync(cts);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? loopCts;
        lock (_loopLock)
        {
            loopCts = _loopCts;
            _loopCts = null;
            _loopTask = null;
        }

        if (loopCts is not null)
        {
            try { loopCts.Cancel(); } catch (ObjectDisposedException) { }
        }

        lock (_debounceLock)
        {
            if (_debounceCts is not null)
            {
                try { _debounceCts.Cancel(); } catch (ObjectDisposedException) { }
                _debounceCts = null;
            }
        }
    }

    public void ScheduleDebouncedRefresh(TimeSpan delay)
    {
        CancellationTokenSource cts;
        CancellationToken token;
        lock (_debounceLock)
        {
            if (_disposed)
                return;

            if (_debounceCts is not null)
            {
                try { _debounceCts.Cancel(); } catch (ObjectDisposedException) { }
                _debounceCts = null;
            }

            cts = new CancellationTokenSource();
            token = cts.Token;
            _debounceCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                await RefreshNowAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                lock (_debounceLock)
                {
                    if (ReferenceEquals(_debounceCts, cts))
                        _debounceCts = null;
                }
                cts.Dispose();
            }
        });
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed))
            return;

        bool acquired;
        try
        {
            acquired = await _pollLock.WaitAsync(0, cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!acquired)
            return;

        try
        {
            if (Volatile.Read(ref _disposed))
                return;

            var tasks = _providers.Select(p => SafePollAsync(p, cancellationToken)).ToArray();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            var allReadings = new List<BatteryReading>();
            foreach (var list in results)
                allReadings.AddRange(list);

            var now = DateTimeOffset.UtcNow;
            List<DeviceInfo> aggregated;
            AppSettings settingsSnapshot;
            lock (_devicesLock)
            {
                settingsSnapshot = _settings;
                aggregated = _aggregator.Aggregate(allReadings, _storedDevices, settingsSnapshot.PinnedTrayDeviceId, now);
                _storedDevices = _aggregator.ToStoredRecords(aggregated);
                _store.SaveDevices(_storedDevices);
            }

            bool historyChanged = _analytics.RecordSnapshot(aggregated, now);
            if (historyChanged)
                _store.SaveHistory(_analytics.GetAllLogsSnapshot());

            AttachRuntimeEstimates(aggregated);

            lock (_devicesLock)
            {
                _currentDevices = aggregated;
                LastUpdatedUtc = now;
            }

            List<AlertNotification> alerts;
            lock (_alertLock)
            {
                alerts = _alertTracker.Evaluate(aggregated, settingsSnapshot);
            }

            foreach (var alert in alerts)
            {
                var (title, message) = AlertLocalizer is not null
                    ? AlertLocalizer(alert)
                    : (alert.Title, alert.Message);

                if (CustomAlertHandler is not null && settingsSnapshot.UseCustomToastNotifications)
                    CustomAlertHandler(alert, title, message);
                else
                    _notifications.ShowNotification(title, message, alert.IsWarning);
            }

            DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
            {
                Devices = aggregated,
                UpdatedUtc = now
            });
        }
        finally
        {
            try { _pollLock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    public void UpdateSettings(Action<AppSettings> mutate)
    {
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            mutate(_settings);
            _settings.RefreshIntervalSeconds = Math.Clamp(_settings.RefreshIntervalSeconds, 10, 3600);
            _settings.GamingModeRefreshIntervalSeconds = Math.Clamp(_settings.GamingModeRefreshIntervalSeconds, 30, 3600);
            _settings.PowerSaverRefreshIntervalSeconds = Math.Clamp(_settings.PowerSaverRefreshIntervalSeconds, 60, 3600);
            _settings.WarningBatteryThreshold = Math.Clamp(_settings.WarningBatteryThreshold, 10, 80);
            _settings.LowBatteryThreshold = Math.Clamp(_settings.LowBatteryThreshold, 5, 50);
            _settings.CriticalBatteryThreshold = Math.Clamp(_settings.CriticalBatteryThreshold, 5, 30);
            _settings.HudOpacity = Math.Clamp(_settings.HudOpacity, 0.40, 1.0);
            _store.SaveSettings(_settings);

            foreach (var d in _currentDevices)
                d.IsPinnedToTray = string.Equals(d.Id, _settings.PinnedTrayDeviceId, StringComparison.OrdinalIgnoreCase);

            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void ApplyProfileDeviceFlags(IReadOnlyCollection<string> hiddenIds, IReadOnlyCollection<string> excludedHudIds)
    {
        var hiddenSet = new HashSet<string>(hiddenIds, StringComparer.OrdinalIgnoreCase);
        var excludedHudSet = new HashSet<string>(excludedHudIds, StringComparer.OrdinalIgnoreCase);

        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            foreach (var rec in _storedDevices)
            {
                rec.IsHidden = hiddenSet.Contains(rec.Id);
                rec.ShowInHud = !excludedHudSet.Contains(rec.Id);
            }

            foreach (var dev in _currentDevices)
            {
                dev.IsHidden = hiddenSet.Contains(dev.Id);
                dev.ShowInHud = !excludedHudSet.Contains(dev.Id);
            }

            _store.SaveDevices(_storedDevices);
            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void ReloadFromStore()
    {
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            _settings = _store.LoadSettings();
            _storedDevices = _store.LoadDevices();
            _analytics.Load(_store.LoadHistory());
            _currentDevices = _aggregator.Aggregate([], _storedDevices, _settings.PinnedTrayDeviceId, DateTimeOffset.UtcNow);
            AttachRuntimeEstimates(_currentDevices);
            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void UpdateDevicePreferences(
        string deviceId,
        string? customName,
        DeviceCategory? customCategory,
        int? customLowThreshold,
        bool notificationsMuted,
        bool showInHud = true)
    {
        int? clampedThreshold = customLowThreshold.HasValue ? Math.Clamp(customLowThreshold.Value, 5, 50) : null;
        string? trimmedName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim();

        bool resetAlerts = false;
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec is not null)
            {
                resetAlerts |= rec.CustomLowBatteryThreshold != clampedThreshold || rec.NotificationsMuted != notificationsMuted;
                rec.CustomName = trimmedName;
                rec.CustomCategory = customCategory;
                rec.CustomLowBatteryThreshold = clampedThreshold;
                rec.NotificationsMuted = notificationsMuted;
                rec.ShowInHud = showInHud;
                _store.SaveDevices(_storedDevices);
            }

            var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (dev is not null)
            {
                resetAlerts |= dev.CustomLowBatteryThreshold != clampedThreshold || dev.NotificationsMuted != notificationsMuted;
                dev.CustomName = trimmedName;
                dev.CustomCategory = customCategory;
                dev.CustomLowBatteryThreshold = clampedThreshold;
                dev.NotificationsMuted = notificationsMuted;
                dev.ShowInHud = showInHud;
            }

            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        if (resetAlerts)
        {
            lock (_alertLock)
                _alertTracker.ResetDevice(deviceId);
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void UpdateDeviceCustomization(DeviceCustomizationUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);

        string? normalizedName = string.IsNullOrWhiteSpace(update.CustomName) ? null : update.CustomName.Trim();
        string? iconColor = DeviceInfo.NormalizeHexColor(update.CustomIconColorHex);
        string? batteryColor = DeviceInfo.NormalizeHexColor(update.CustomBatteryColorHex);
        string? goodColor = DeviceInfo.NormalizeHexColor(update.CustomGoodColorHex);
        string? mediumColor = DeviceInfo.NormalizeHexColor(update.CustomMediumColorHex);
        string? lowZoneColor = DeviceInfo.NormalizeHexColor(update.CustomLowZoneColorHex);
        string? criticalColor = DeviceInfo.NormalizeHexColor(update.CustomCriticalColorHex);
        int? warnThreshold = update.CustomWarningThreshold.HasValue
            ? Math.Clamp(update.CustomWarningThreshold.Value, 10, 80)
            : null;
        int? lowThreshold = update.CustomLowBatteryThreshold.HasValue
            ? Math.Clamp(update.CustomLowBatteryThreshold.Value, 5, 50)
            : null;
        int? critThreshold = update.CustomCriticalThreshold.HasValue
            ? Math.Clamp(update.CustomCriticalThreshold.Value, 5, 30)
            : null;

        bool resetAlerts = false;
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, update.DeviceId, StringComparison.OrdinalIgnoreCase));
            if (rec is not null)
            {
                resetAlerts |= rec.CustomWarningThreshold != warnThreshold ||
                               rec.CustomLowBatteryThreshold != lowThreshold ||
                               rec.CustomCriticalThreshold != critThreshold ||
                               rec.NotificationsMuted != update.NotificationsMuted;
                rec.CustomName = normalizedName;
                rec.CustomCategory = update.CustomCategory;
                rec.CustomIconColorHex = iconColor;
                rec.CustomBatteryColorHex = batteryColor;
                rec.ShowInHud = update.ShowInHud;
                rec.ShowInTrayPanel = update.ShowInTrayPanel;
                rec.ShowInCompactPanel = update.ShowInCompactPanel;
                rec.SortOrder = update.SortOrder;
                rec.CustomWarningThreshold = warnThreshold;
                rec.CustomLowBatteryThreshold = lowThreshold;
                rec.CustomCriticalThreshold = critThreshold;
                rec.NotificationsMuted = update.NotificationsMuted;
                rec.CustomGoodColorHex = goodColor;
                rec.CustomMediumColorHex = mediumColor;
                rec.CustomLowZoneColorHex = lowZoneColor;
                rec.CustomCriticalColorHex = criticalColor;
                _store.SaveDevices(_storedDevices);
            }

            var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, update.DeviceId, StringComparison.OrdinalIgnoreCase));
            if (dev is not null)
            {
                resetAlerts |= dev.CustomWarningThreshold != warnThreshold ||
                               dev.CustomLowBatteryThreshold != lowThreshold ||
                               dev.CustomCriticalThreshold != critThreshold ||
                               dev.NotificationsMuted != update.NotificationsMuted;
                dev.CustomName = normalizedName;
                dev.CustomCategory = update.CustomCategory;
                dev.CustomIconColorHex = iconColor;
                dev.CustomBatteryColorHex = batteryColor;
                dev.ShowInHud = update.ShowInHud;
                dev.ShowInTrayPanel = update.ShowInTrayPanel;
                dev.ShowInCompactPanel = update.ShowInCompactPanel;
                dev.SortOrder = update.SortOrder;
                dev.CustomWarningThreshold = warnThreshold;
                dev.CustomLowBatteryThreshold = lowThreshold;
                dev.CustomCriticalThreshold = critThreshold;
                dev.NotificationsMuted = update.NotificationsMuted;
                dev.CustomGoodColorHex = goodColor;
                dev.CustomMediumColorHex = mediumColor;
                dev.CustomLowZoneColorHex = lowZoneColor;
                dev.CustomCriticalColorHex = criticalColor;
            }

            _currentDevices = DeviceAggregator.SortDevices(_currentDevices);
            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        if (resetAlerts)
        {
            lock (_alertLock)
                _alertTracker.ResetDevice(update.DeviceId);
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void MoveDeviceSortOrder(string deviceId, int delta)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || delta == 0)
            return;

        bool changed = false;
        List<DeviceInfo> snapshot = [];
        DateTimeOffset updatedUtc = DateTimeOffset.UtcNow;
        lock (_devicesLock)
        {
            var ordered = DeviceAggregator.SortDevices(_currentDevices);
            var target = ordered.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return;

            var group = ordered.Where(d => d.IsConnected == target.IsConnected).ToList();
            int groupIndex = group.IndexOf(target);
            int targetGroupIndex = Math.Clamp(groupIndex + delta, 0, group.Count - 1);
            if (targetGroupIndex == groupIndex)
                return;

            group.RemoveAt(groupIndex);
            group.Insert(targetGroupIndex, target);

            var connected = target.IsConnected ? group : ordered.Where(d => d.IsConnected).ToList();
            var disconnected = target.IsConnected ? ordered.Where(d => !d.IsConnected).ToList() : group;

            var combined = new List<DeviceInfo>(ordered.Count);
            combined.AddRange(connected);
            combined.AddRange(disconnected);

            for (int i = 0; i < combined.Count; i++)
            {
                combined[i].SortOrder = i;
                var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, combined[i].Id, StringComparison.OrdinalIgnoreCase));
                if (rec is not null)
                    rec.SortOrder = i;
            }

            _currentDevices = combined;
            snapshot = combined;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
            _store.SaveDevices(_storedDevices);
            changed = true;
        }

        if (changed)
        {
            DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
            {
                Devices = snapshot,
                UpdatedUtc = updatedUtc
            });
        }
    }

    public void RenameOrCategorizeDevice(string deviceId, string? customName, DeviceCategory? customCategory)
    {
        DeviceInfo? dev;
        lock (_devicesLock)
            dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        UpdateDevicePreferences(
            deviceId,
            customName,
            customCategory,
            dev?.CustomLowBatteryThreshold,
            dev?.NotificationsMuted ?? false,
            dev?.ShowInHud ?? true);
    }

    public void SetDeviceHidden(string deviceId, bool hidden)
    {
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec is not null)
            {
                rec.IsHidden = hidden;
                _store.SaveDevices(_storedDevices);
            }

            var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (dev is not null)
                dev.IsHidden = hidden;

            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void ForgetDevice(string deviceId)
    {
        List<DeviceInfo> snapshot;
        DateTimeOffset updatedUtc;
        lock (_devicesLock)
        {
            _storedDevices.RemoveAll(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            _store.SaveDevices(_storedDevices);

            _analytics.RemoveDevice(deviceId);
            _store.SaveHistory(_analytics.GetAllLogsSnapshot());

            _currentDevices = _currentDevices
                .Where(d => !string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (string.Equals(_settings.PinnedTrayDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                _settings.PinnedTrayDeviceId = null;
                _store.SaveSettings(_settings);
            }

            snapshot = _currentDevices;
            updatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow;
        }

        lock (_alertLock)
            _alertTracker.ResetDevice(deviceId);

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = snapshot,
            UpdatedUtc = updatedUtc
        });
    }

    public void PinDeviceToTray(string? deviceId)
    {
        UpdateSettings(s => s.PinnedTrayDeviceId = deviceId);
    }

    public int GetEffectivePollingIntervalSeconds()
    {
        if (_settings.PowerSaverMode)
            return Math.Max(60, _settings.PowerSaverRefreshIntervalSeconds);
        if (_settings.GamingModeEnabled)
            return Math.Max(30, _settings.GamingModeRefreshIntervalSeconds);
        return Math.Clamp(_settings.RefreshIntervalSeconds, 10, 3600);
    }

    private void AttachRuntimeEstimates(IReadOnlyCollection<DeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            var est = _analytics.EstimateRuntime(d.Id, d.IsConnected ? d.BatteryPercentage : null, d.ChargingState);
            d.EstimatedRemainingHours = est.IsReliable && est.EstimatedRemaining.HasValue
                ? est.EstimatedRemaining.Value.TotalHours
                : null;
            d.DrainRatePercentPerHour = est.IsReliable ? est.DrainRatePercentPerHour : null;
        }
    }

    private async Task RunPollingLoopAsync(CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            try
            {
                await RefreshNowAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    int interval = GetEffectivePollingIntervalSeconds();
                    await Task.Delay(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);
                    await RefreshNowAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Продолжаем работу при любых временных сбоях.
                }
            }
        }
        finally
        {
            lock (_loopLock)
            {
                if (ReferenceEquals(_loopCts, cts))
                    _loopCts = null;
            }
            cts.Dispose();
        }
    }

    private static async Task<IReadOnlyList<BatteryReading>> SafePollAsync(IBatteryProvider provider, CancellationToken ct)
    {
        try
        {
            return await provider.PollAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _disposed))
            return;

        Volatile.Write(ref _disposed, true);
        Stop();
        _pollLock.Dispose();
    }
}
