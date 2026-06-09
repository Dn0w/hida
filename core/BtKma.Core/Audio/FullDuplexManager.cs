using BtKma.Core.Mic;

namespace BtKma.Core.Audio;

/// <summary>Per-device full-duplex status (FUNCTION-SPEC.md §5).</summary>
public readonly record struct FullDuplexStatus(
    bool AudioInActive, bool MicOutActive, string AudioCodec, string MicCodec,
    int AudioLatencyMs, int MicLatencyMs);

/// <summary>
/// Coordinates simultaneous A2DP inbound (device → speakers) and mic outbound (mic → device)
/// per device (FUNCTION-SPEC.md §5), ensuring both directions run without interference.
/// </summary>
public sealed class FullDuplexManager
{
    private readonly A2dpModule _a2dp;
    private readonly MicModule _mic;
    private readonly HashSet<Guid> _audioIn = new();
    private readonly HashSet<Guid> _micOut = new();

    public FullDuplexManager(A2dpModule a2dp, MicModule mic)
    {
        _a2dp = a2dp ?? throw new ArgumentNullException(nameof(a2dp));
        _mic = mic ?? throw new ArgumentNullException(nameof(mic));
    }

    /// <summary>Starts A2DP receive + mic send for a device.</summary>
    public void EnableForDevice(Guid deviceId, UdpEndpoint micEndpoint)
    {
        _a2dp.ResumeStream(deviceId);
        _audioIn.Add(deviceId);
        _mic.EnableDevice(deviceId, micEndpoint);
        _micOut.Add(deviceId);
    }

    /// <summary>Suspends A2DP + disables mic for a device.</summary>
    public void DisableForDevice(Guid deviceId)
    {
        _a2dp.SuspendStream(deviceId);
        _audioIn.Remove(deviceId);
        _mic.DisableDevice(deviceId);
        _micOut.Remove(deviceId);
    }

    public FullDuplexStatus GetStatus(Guid deviceId)
    {
        var stats = _a2dp.GetStreamStats(deviceId);
        return new FullDuplexStatus(
            AudioInActive: _audioIn.Contains(deviceId),
            MicOutActive: _micOut.Contains(deviceId),
            AudioCodec: stats?.Codec ?? "—",
            MicCodec: "OPUS",
            AudioLatencyMs: 0,
            MicLatencyMs: _mic.GetLatency());
    }

    public IReadOnlyDictionary<Guid, FullDuplexStatus> GetStatusAll()
    {
        var all = _audioIn.Union(_micOut).Distinct();
        return all.ToDictionary(id => id, GetStatus);
    }
}
