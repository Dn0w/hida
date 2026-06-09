using BtKma.Core.Devices;
using BtKma.Core.Hid;
using BtKma.Core.Models;

namespace BtKma.Core.Switching;

/// <summary>Result of a completed switch, reported via <see cref="QuickSwitchEngine.SwitchCompleted"/>.</summary>
public sealed class SwitchCompletedEventArgs : EventArgs
{
    public Device? From { get; init; }
    public required Device To { get; init; }
    public TimeSpan Duration { get; init; }
}

/// <summary>Reason a requested switch could not complete.</summary>
public sealed class SwitchFailedEventArgs : EventArgs
{
    public required Guid DeviceId { get; init; }
    public required string Reason { get; init; }
}

/// <summary>
/// Orchestrates atomic device switching (FUNCTION-SPEC.md §6). In the HID slice the
/// sequence reduces to redirecting the HID target; A2DP suspend/resume and mic retargeting
/// are placeholders to be added with those modules.
/// </summary>
public sealed class QuickSwitchEngine
{
    private readonly DeviceManager _devices;
    private readonly HidModule _hid;
    private List<Guid> _switchOrder = new();

    public QuickSwitchEngine(DeviceManager devices, HidModule hid)
    {
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _hid = hid ?? throw new ArgumentNullException(nameof(hid));
    }

    public event EventHandler<SwitchCompletedEventArgs>? SwitchCompleted;
    public event EventHandler<SwitchFailedEventArgs>? SwitchFailed;

    /// <summary>Optional A2DP module — when set, switching suspends/resumes audio streams.</summary>
    public Audio.A2dpModule? A2dp { get; set; }

    /// <summary>Optional audio router — when set, switching retargets single-source playback.</summary>
    public Audio.AudioRouter? AudioRouter { get; set; }

    /// <summary>Optional mic module — when set, switching retargets the mic stream (follow-active).</summary>
    public Mic.MicModule? Mic { get; set; }

    /// <summary>Sets the cycle order used by <see cref="SwitchToNext"/> / <see cref="SwitchToPrevious"/>.</summary>
    public void SetSwitchOrder(IEnumerable<Guid> deviceIds) =>
        _switchOrder = deviceIds.ToList();

    /// <summary>
    /// Switches HID input to <paramref name="deviceId"/>. No-op if already active.
    /// Fires <see cref="SwitchFailed"/> if the device isn't connected.
    /// </summary>
    public bool SwitchTo(Guid deviceId)
    {
        var target = _devices.GetDevice(deviceId);
        if (target is null)
        {
            RaiseFailed(deviceId, "Unknown device.");
            return false;
        }

        if (_devices.ActiveDevice?.Id == deviceId)
            return true;  // already active — no-op

        if (target.State is not (DeviceState.Connected or DeviceState.Suspended))
        {
            RaiseFailed(deviceId, $"Device is not connected (state: {target.State}).");
            return false;
        }

        var handle = _devices.GetHandle(deviceId);
        if (handle is null)
        {
            RaiseFailed(deviceId, "No live connection handle for device.");
            return false;
        }

        var start = DateTimeOffset.UtcNow;
        var from = _devices.ActiveDevice;

        // Atomic switch sequence (FUNCTION-SPEC.md §6). Audio steps run only when wired.
        if (from is not null) A2dp?.SuspendStream(from.Id);   // async ~100ms
        _hid.SetActiveConnection(handle.Value);                // <1ms pointer swap
        Mic?.SetActiveDevice(deviceId);                        // <1ms
        AudioRouter?.SetActiveDevice(deviceId);
        A2dp?.ResumeStream(deviceId);                          // async ~200ms
        _devices.MarkActive(deviceId);

        SwitchCompleted?.Invoke(this, new SwitchCompletedEventArgs
        {
            From = from,
            To = target,
            Duration = DateTimeOffset.UtcNow - start,
        });
        return true;
    }

    /// <summary>Cycles to the next device in switch order, wrapping around.</summary>
    public bool SwitchToNext() => CycleBy(1);

    /// <summary>Cycles to the previous device in switch order, wrapping around.</summary>
    public bool SwitchToPrevious() => CycleBy(-1);

    private bool CycleBy(int delta)
    {
        if (_switchOrder.Count == 0) return false;

        var activeId = _devices.ActiveDevice?.Id;
        int currentIndex = activeId is { } id ? _switchOrder.IndexOf(id) : -1;

        // Try each subsequent slot until we land on a connected device (skip unavailable).
        for (int step = 1; step <= _switchOrder.Count; step++)
        {
            int idx = ((currentIndex + delta * step) % _switchOrder.Count + _switchOrder.Count)
                      % _switchOrder.Count;
            var candidate = _devices.GetDevice(_switchOrder[idx]);
            if (candidate is null || candidate.Id == activeId) continue;
            if (candidate.State is DeviceState.Connected or DeviceState.Suspended)
                return SwitchTo(candidate.Id);
        }
        return false;
    }

    private void RaiseFailed(Guid deviceId, string reason) =>
        SwitchFailed?.Invoke(this, new SwitchFailedEventArgs { DeviceId = deviceId, Reason = reason });
}
