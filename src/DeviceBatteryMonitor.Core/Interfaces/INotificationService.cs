namespace DeviceBatteryMonitor.Core.Interfaces;

public interface INotificationService
{
    void ShowNotification(string title, string message, bool isWarning = false);
}
