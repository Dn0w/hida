using BtKma.Core.Models;

namespace BtKma.Core.Notifications;

/// <summary>Severity of a user notification.</summary>
public enum NotificationLevel { Info, Warning, Error }

/// <summary>Platform abstraction for showing a system notification (toast / NSUserNotification).</summary>
public interface INotifier
{
    void Show(string title, string message, NotificationLevel level);
}

/// <summary>
/// System-level user notifications for device events (FUNCTION-SPEC.md §14). Critical
/// notifications (disconnect, driver missing, failures) are always shown; others are
/// suppressed when quiet mode is on.
/// </summary>
public sealed class NotificationService
{
    private readonly INotifier _notifier;
    private bool _quiet;

    public NotificationService(INotifier notifier) =>
        _notifier = notifier ?? throw new ArgumentNullException(nameof(notifier));

    public void SetQuiet(bool enabled) => _quiet = enabled;

    public void DeviceConnected(Device d) => Maybe($"{d.Name} connected", "", NotificationLevel.Info);
    public void DeviceDisconnected(Device d) => Critical($"{d.Name} disconnected", "", NotificationLevel.Warning);
    public void DeviceSwitched(Device from, Device to) => Maybe("Switched", $"Now controlling {to.Name}", NotificationLevel.Info);
    public void DeviceReconnecting(Device d) => Maybe($"Reconnecting to {d.Name}…", "", NotificationLevel.Info);
    public void DeviceReconnected(Device d) => Maybe($"{d.Name} reconnected", "", NotificationLevel.Info);
    public void FullDuplexActive(Device d) => Maybe($"{d.Name} — audio + mic active", "", NotificationLevel.Info);

    public void MicDriverMissing() =>
        Critical("Mic Share requires VB-Audio Cable", "Click to install", NotificationLevel.Warning);

    public void ConnectionFailed(Device d, string reason) =>
        Critical($"Couldn't connect to {d.Name}", reason, NotificationLevel.Error);

    // Critical notifications ignore quiet mode.
    private void Critical(string title, string msg, NotificationLevel level) =>
        _notifier.Show(title, msg, level);

    private void Maybe(string title, string msg, NotificationLevel level)
    {
        if (_quiet) return;
        _notifier.Show(title, msg, level);
    }
}
