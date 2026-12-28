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
        if (app is null)
            return;

        app.Dispatcher.BeginInvoke(() =>
        {
            _tray.ShowBalloonNotification(title, message, isWarning);
        });
    }
}
