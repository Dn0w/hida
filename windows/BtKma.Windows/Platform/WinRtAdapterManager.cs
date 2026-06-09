using BtKma.Core.Models;
using Windows.Devices.Radios;

namespace BtKma.Windows.Platform;

/// <summary>Info about a Bluetooth radio/adapter.</summary>
public readonly record struct BtAdapter(string Id, string Name, bool IsOn);

/// <summary>
/// Enumerates Bluetooth radios and tracks role/device assignments (FUNCTION-SPEC.md §15).
/// Uses the WinRT Radios API. Multi-adapter routing of actual connections is a P2 feature;
/// this provides the inventory + assignment bookkeeping the rest of the app reads.
/// </summary>
public sealed class WinRtAdapterManager
{
    private readonly Dictionary<string, DeviceRole> _roleAssignments = new();
    private readonly Dictionary<Guid, string> _deviceAssignments = new();

    public IReadOnlyList<BtAdapter> EnumerateAdapters()
    {
        var list = new List<BtAdapter>();
        try
        {
            var radios = Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult();
            foreach (var r in radios)
            {
                if (r.Kind != RadioKind.Bluetooth) continue;
                list.Add(new BtAdapter(r.Name, r.Name, r.State == RadioState.On));
            }
        }
        catch
        {
            // No radios / access denied — return what we have (possibly empty).
        }
        return list;
    }

    public void AssignAdapterToRole(string adapterId, DeviceRole role) =>
        _roleAssignments[adapterId] = role;

    public void AssignAdapterToDevice(string adapterId, Guid deviceId) =>
        _deviceAssignments[deviceId] = adapterId;

    public string? GetAdapterForDevice(Guid deviceId) =>
        _deviceAssignments.TryGetValue(deviceId, out var a) ? a : GetDefaultAdapter()?.Id;

    public BtAdapter? GetDefaultAdapter()
    {
        var adapters = EnumerateAdapters();
        return adapters.Count > 0 ? adapters[0] : null;
    }

    /// <summary>Sum of per-adapter connection capacity (~7 each).</summary>
    public int GetTotalConnectionCapacity() => Math.Max(1, EnumerateAdapters().Count) * 7;
}
