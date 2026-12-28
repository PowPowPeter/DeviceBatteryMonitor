using System.Windows;
using DeviceBatteryMonitor.Core.Interfaces;

namespace DeviceBatteryMonitor.App.Services;

public sealed class Win32NotificationService : INotificationService
{
    private readonly TrayIconService _tray;

    public Win32NotificationService(TrayIconService tray)
    {
        _tray = tray;
    }

    public void ShowNotification(string title, string message, bool isWarning = false)
    {
        var app = Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted)
            return;

        app.Dispatcher.BeginInvoke(() =>
        {
            if (!app.Dispatcher.HasShutdownStarted)
                _tray.ShowBalloonNotification(title, message, isWarning);
        });
    }
}
