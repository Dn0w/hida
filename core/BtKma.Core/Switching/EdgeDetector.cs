using BtKma.Core.Models;

namespace BtKma.Core.Switching;

/// <summary>A display and its virtual-desktop bounds, as reported by the platform.</summary>
public readonly record struct MonitorInfo(string Id, int X, int Y, int Width, int Height, bool IsPrimary)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int px, int py) => px >= X && px < Right && py >= Y && py < Bottom;
}

/// <summary>How edge detection behaves across multiple monitors (FUNCTION-SPEC.md §7).</summary>
public enum MultiMonitorMode
{
    PrimaryOnly,
    AllMonitors,
    PerMonitor,
}

/// <summary>Platform abstraction that reports global cursor movement and the monitor layout.</summary>
public interface ICursorMonitor
{
    void Start();
    void Stop();
    IReadOnlyList<MonitorInfo> GetMonitors();

    /// <summary>Fired with absolute virtual-desktop coordinates as the cursor moves.</summary>
    event EventHandler<(int X, int Y)> CursorMoved;
}

/// <summary>Args for a fired edge trigger.</summary>
public sealed class EdgeTriggeredEventArgs : EventArgs
{
    public required ScreenEdge Edge { get; init; }
    public required Guid DeviceId { get; init; }
    public string? MonitorId { get; init; }
}

/// <summary>
/// Monitors cursor position and fires when it dwells in a configured screen-edge zone
/// (FUNCTION-SPEC.md §7). The detection math is pure and time-injectable for testing;
/// the OS cursor feed lives behind <see cref="ICursorMonitor"/>.
/// </summary>
public sealed class EdgeDetector
{
    private readonly ICursorMonitor _monitor;
    private readonly Func<long> _nowMs;

    private readonly Dictionary<ScreenEdge, Guid> _globalMappings = new();
    private readonly Dictionary<string, Dictionary<ScreenEdge, Guid>> _perMonitorMappings = new();

    private int _deadZone = 2;       // px from edge, 1–20
    private int _dwellMs;            // 0–500
    private MultiMonitorMode _mode = MultiMonitorMode.PrimaryOnly;
    private bool _enabled;

    // Dwell/debounce state for the edge the cursor is currently inside.
    private ScreenEdge _zoneEdge = ScreenEdge.None;
    private string? _zoneMonitor;
    private long _zoneEnteredMs;
    private bool _zoneFired;

    public EdgeDetector(ICursorMonitor monitor, Func<long>? nowMs = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    public event EventHandler<EdgeTriggeredEventArgs>? EdgeTriggered;

    public bool IsEnabled => _enabled;

    public void Start()
    {
        if (_enabled) return;
        _monitor.CursorMoved += OnCursorMoved;
        _monitor.Start();
        _enabled = true;
    }

    public void Stop()
    {
        if (!_enabled) return;
        _monitor.CursorMoved -= OnCursorMoved;
        _monitor.Stop();
        _enabled = false;
        ResetZone();
    }

    public void SetDeadZone(int pixels) => _deadZone = Math.Clamp(pixels, 1, 20);
    public void SetDwellTime(int milliseconds) => _dwellMs = Math.Clamp(milliseconds, 0, 500);
    public void SetMultiMonitorMode(MultiMonitorMode mode) => _mode = mode;

    /// <summary>Maps a screen edge to a device (null clears the mapping). Used in PrimaryOnly/AllMonitors.</summary>
    public void SetEdgeMapping(ScreenEdge edge, Guid? deviceId)
    {
        if (deviceId is { } id) _globalMappings[edge] = id;
        else _globalMappings.Remove(edge);
    }

    public IReadOnlyDictionary<ScreenEdge, Guid> GetEdgeMappings() => _globalMappings;

    /// <summary>Per-monitor edge → device mapping (PerMonitor mode).</summary>
    public void SetMonitorEdgeMapping(string monitorId, ScreenEdge edge, Guid? deviceId)
    {
        if (!_perMonitorMappings.TryGetValue(monitorId, out var map))
            _perMonitorMappings[monitorId] = map = new();
        if (deviceId is { } id) map[edge] = id;
        else map.Remove(edge);
    }

    private void OnCursorMoved(object? sender, (int X, int Y) p) => Process(p.X, p.Y, _nowMs());

    /// <summary>Pure detection step — public for unit testing and manual feeding.</summary>
    public void Process(int x, int y, long nowMs)
    {
        var monitors = _monitor.GetMonitors();
        var current = monitors.FirstOrDefault(m => m.Contains(x, y));
        if (current.Equals(default(MonitorInfo)) && monitors.Count > 0)
            current = monitors.FirstOrDefault(m => m.IsPrimary, monitors[0]);

        if (_mode == MultiMonitorMode.PrimaryOnly && !current.IsPrimary)
        {
            ResetZone();
            return;
        }

        var edge = EdgeAt(current, x, y, monitors);
        if (edge == ScreenEdge.None)
        {
            ResetZone();
            return;
        }

        var deviceId = ResolveDevice(edge, current);
        if (deviceId is null)
        {
            ResetZone();
            return;
        }

        // Entering a new zone resets dwell/debounce.
        if (edge != _zoneEdge || current.Id != _zoneMonitor)
        {
            _zoneEdge = edge;
            _zoneMonitor = current.Id;
            _zoneEnteredMs = nowMs;
            _zoneFired = false;
        }

        if (!_zoneFired && nowMs - _zoneEnteredMs >= _dwellMs)
        {
            _zoneFired = true; // debounce until cursor leaves the zone
            EdgeTriggered?.Invoke(this, new EdgeTriggeredEventArgs
            {
                Edge = edge,
                DeviceId = deviceId.Value,
                MonitorId = current.Id,
            });
        }
    }

    private Guid? ResolveDevice(ScreenEdge edge, MonitorInfo monitor)
    {
        if (_mode == MultiMonitorMode.PerMonitor
            && _perMonitorMappings.TryGetValue(monitor.Id, out var map)
            && map.TryGetValue(edge, out var perId))
            return perId;

        return _globalMappings.TryGetValue(edge, out var id) ? id : null;
    }

    /// <summary>
    /// Returns the edge the point is within the dead zone of, but only for *outer* edges
    /// (an edge shared with an adjacent monitor never triggers).
    /// </summary>
    private ScreenEdge EdgeAt(MonitorInfo m, int x, int y, IReadOnlyList<MonitorInfo> all)
    {
        if (x <= m.X + _deadZone && IsOuter(m, ScreenEdge.Left, all)) return ScreenEdge.Left;
        if (x >= m.Right - 1 - _deadZone && IsOuter(m, ScreenEdge.Right, all)) return ScreenEdge.Right;
        if (y <= m.Y + _deadZone && IsOuter(m, ScreenEdge.Top, all)) return ScreenEdge.Top;
        if (y >= m.Bottom - 1 - _deadZone && IsOuter(m, ScreenEdge.Bottom, all)) return ScreenEdge.Bottom;
        return ScreenEdge.None;
    }

    private static bool IsOuter(MonitorInfo m, ScreenEdge edge, IReadOnlyList<MonitorInfo> all)
    {
        // An edge is outer unless another monitor sits flush against it.
        foreach (var o in all)
        {
            if (o.Id == m.Id) continue;
            switch (edge)
            {
                case ScreenEdge.Left when o.Right == m.X && VOverlap(m, o): return false;
                case ScreenEdge.Right when o.X == m.Right && VOverlap(m, o): return false;
                case ScreenEdge.Top when o.Bottom == m.Y && HOverlap(m, o): return false;
                case ScreenEdge.Bottom when o.Y == m.Bottom && HOverlap(m, o): return false;
            }
        }
        return true;
    }

    private static bool VOverlap(MonitorInfo a, MonitorInfo b) => a.Y < b.Bottom && b.Y < a.Bottom;
    private static bool HOverlap(MonitorInfo a, MonitorInfo b) => a.X < b.Right && b.X < a.Right;

    private void ResetZone()
    {
        _zoneEdge = ScreenEdge.None;
        _zoneMonitor = null;
        _zoneFired = false;
    }
}
