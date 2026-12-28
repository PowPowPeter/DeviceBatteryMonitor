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
    private readonly object _debounceLock = new();
    private readonly object _devicesLock = new();

    private List<StoredDeviceRecord> _storedDevices;
    private List<DeviceInfo> _currentDevices = [];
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
        if (_loopCts is not null)
            return;

        _loopCts = new CancellationTokenSource();
        _loopTask = RunPollingLoopAsync(_loopCts.Token);
    }

    public void Stop()
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;

        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }
    }

    public void ScheduleDebouncedRefresh(TimeSpan delay)
    {
        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            var cts = new CancellationTokenSource();
            _debounceCts = cts;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                    await RefreshNowAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }, cts.Token);
        }
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        if (!await _pollLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            var tasks = _providers.Select(p => SafePollAsync(p, cancellationToken)).ToArray();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            var allReadings = new List<BatteryReading>();
            foreach (var list in results)
                allReadings.AddRange(list);

            var now = DateTimeOffset.UtcNow;
            List<DeviceInfo> aggregated;
            lock (_devicesLock)
            {
                aggregated = _aggregator.Aggregate(allReadings, _storedDevices, _settings.PinnedTrayDeviceId, now);
                _storedDevices = _aggregator.ToStoredRecords(aggregated);
                _store.SaveDevices(_storedDevices);
            }

            bool historyChanged = _analytics.RecordSnapshot(aggregated, now);
            if (historyChanged)
                _store.SaveHistory(_analytics.GetAllLogsSnapshot());

            AttachRuntimeEstimates(aggregated);

            _currentDevices = aggregated;
            LastUpdatedUtc = now;

            var alerts = _alertTracker.Evaluate(aggregated, _settings);
            foreach (var alert in alerts)
            {
                var (title, message) = AlertLocalizer is not null
                    ? AlertLocalizer(alert)
                    : (alert.Title, alert.Message);

                if (CustomAlertHandler is not null && _settings.UseCustomToastNotifications)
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
            _pollLock.Release();
        }
    }

    public void UpdateSettings(Action<AppSettings> mutate)
    {
        mutate(_settings);
        _settings.RefreshIntervalSeconds = Math.Clamp(_settings.RefreshIntervalSeconds, 10, 3600);
        _settings.GamingModeRefreshIntervalSeconds = Math.Clamp(_settings.GamingModeRefreshIntervalSeconds, 30, 3600);
        _settings.LowBatteryThreshold = Math.Clamp(_settings.LowBatteryThreshold, 5, 50);
        _settings.HudOpacity = Math.Clamp(_settings.HudOpacity, 0.40, 1.0);
        _store.SaveSettings(_settings);

        foreach (var d in _currentDevices)
            d.IsPinnedToTray = string.Equals(d.Id, _settings.PinnedTrayDeviceId, StringComparison.OrdinalIgnoreCase);

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = _currentDevices,
            UpdatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow
        });
    }

    public void ReloadFromStore()
    {
        lock (_devicesLock)
        {
            _settings = _store.LoadSettings();
            _storedDevices = _store.LoadDevices();
            _analytics.Load(_store.LoadHistory());
            _currentDevices = _aggregator.Aggregate([], _storedDevices, _settings.PinnedTrayDeviceId, DateTimeOffset.UtcNow);
            AttachRuntimeEstimates(_currentDevices);
        }

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = _currentDevices,
            UpdatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow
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

        lock (_devicesLock)
        {
            var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec is not null)
            {
                rec.CustomName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim();
                rec.CustomCategory = customCategory;
                rec.CustomLowBatteryThreshold = clampedThreshold;
                rec.NotificationsMuted = notificationsMuted;
                rec.ShowInHud = showInHud;
                _store.SaveDevices(_storedDevices);
            }
        }

        var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        if (dev is not null)
        {
            dev.CustomName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim();
            dev.CustomCategory = customCategory;
            dev.CustomLowBatteryThreshold = clampedThreshold;
            dev.NotificationsMuted = notificationsMuted;
            dev.ShowInHud = showInHud;
        }

        _alertTracker.ResetDevice(deviceId);

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = _currentDevices,
            UpdatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow
        });
    }

    public void RenameOrCategorizeDevice(string deviceId, string? customName, DeviceCategory? customCategory)
    {
        var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        UpdateDevicePreferences(deviceId, customName, customCategory, dev?.CustomLowBatteryThreshold, dev?.NotificationsMuted ?? false);
    }

    public void SetDeviceHidden(string deviceId, bool hidden)
    {
        lock (_devicesLock)
        {
            var rec = _storedDevices.FirstOrDefault(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec is not null)
            {
                rec.IsHidden = hidden;
                _store.SaveDevices(_storedDevices);
            }
        }

        var dev = _currentDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        if (dev is not null)
            dev.IsHidden = hidden;

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = _currentDevices,
            UpdatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow
        });
    }

    public void ForgetDevice(string deviceId)
    {
        lock (_devicesLock)
        {
            _storedDevices.RemoveAll(r => string.Equals(r.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            _store.SaveDevices(_storedDevices);
        }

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

        _alertTracker.ResetDevice(deviceId);

        DevicesUpdated?.Invoke(this, new DevicesUpdatedEventArgs
        {
            Devices = _currentDevices,
            UpdatedUtc = LastUpdatedUtc ?? DateTimeOffset.UtcNow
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

    private async Task RunPollingLoopAsync(CancellationToken ct)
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
        Stop();
        _pollLock.Dispose();
    }
}
