using BtKma.Core.Notifications;

namespace BtKma.Windows.Platform;

/// <summary>
/// Shows notifications as tray balloon tips (FUNCTION-SPEC.md §14) via the app's NotifyIcon.
/// </summary>
public sealed class TrayNotifier : INotifier
{
    private readonly NotifyIcon _trayIcon;

    public TrayNotifier(NotifyIcon trayIcon) =>
        _trayIcon = trayIcon ?? throw new ArgumentNullException(nameof(trayIcon));

    public void Show(string title, string message, NotificationLevel level)
    {
        _trayIcon.BalloonTipTitle = title;
        _trayIcon.BalloonTipText = message;
        _trayIcon.BalloonTipIcon = level switch
        {
            NotificationLevel.Error => ToolTipIcon.Error,
            NotificationLevel.Warning => ToolTipIcon.Warning,
            _ => ToolTipIcon.Info,
        };
        _trayIcon.ShowBalloonTip(2000);
    }
}
