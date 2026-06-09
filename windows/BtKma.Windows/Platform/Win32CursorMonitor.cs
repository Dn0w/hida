using BtKma.Core.Switching;

namespace BtKma.Windows.Platform;

/// <summary>
/// Reports cursor movement and monitor layout for the Screen Edge Detector (FUNCTION-SPEC.md §7).
/// Polls the cursor position on a WinForms timer (UI thread) — simpler and lower-overhead than a
/// WH_MOUSE_LL hook for edge detection, and avoids contending with the HID input hook.
/// </summary>
public sealed class Win32CursorMonitor : ICursorMonitor
{
    private readonly System.Windows.Forms.Timer _timer;
    private int _lastX = int.MinValue, _lastY = int.MinValue;

    public Win32CursorMonitor(int pollMs = 15)
    {
        _timer = new System.Windows.Forms.Timer { Interval = Math.Max(5, pollMs) };
        _timer.Tick += (_, _) => Poll();
    }

    public event EventHandler<(int X, int Y)>? CursorMoved;

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        foreach (var s in Screen.AllScreens)
        {
            var b = s.Bounds;
            list.Add(new MonitorInfo(s.DeviceName, b.X, b.Y, b.Width, b.Height, s.Primary));
        }
        return list;
    }

    private void Poll()
    {
        var p = Cursor.Position;
        if (p.X == _lastX && p.Y == _lastY) return;
        _lastX = p.X;
        _lastY = p.Y;
        CursorMoved?.Invoke(this, (p.X, p.Y));
    }
}
