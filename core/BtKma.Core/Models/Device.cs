namespace BtKma.Core.Models;

/// <summary>Device classification, used for tray icons and defaults.</summary>
public enum DeviceType
{
    IPad,
    IPhone,
    Mac,
    Android,
    Other,
}

/// <summary>A capability a device can be assigned.</summary>
public enum DeviceRole
{
    Hid,
    Audio,
    Mic,
}

/// <summary>Lifecycle state of a paired device.</summary>
public enum DeviceState
{
    Unpaired,
    Paired,
    Connecting,
    Connected,
    Suspended,
    Lost,
}

/// <summary>Screen edge a device may be mapped to for edge-triggered switching.</summary>
public enum ScreenEdge
{
    None,
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>
/// A paired Bluetooth device. Mirrors the Device model in FUNCTION-SPEC.md §1.
/// Audio/Mic fields are present for forward-compatibility but unused by the HID slice.
/// </summary>
public sealed class Device
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    /// <summary>Classic BT BD_ADDR (used by A2DP). Empty until paired.</summary>
    public string BdAddr { get; set; } = string.Empty;

    /// <summary>BLE random address — unique per device so each sees a distinct HID peripheral.</summary>
    public string BleRandomAddr { get; set; } = string.Empty;

    public DeviceType Type { get; set; } = DeviceType.Other;
    public HashSet<DeviceRole> Roles { get; init; } = new() { DeviceRole.Hid };
    public DeviceState State { get; set; } = DeviceState.Unpaired;
    public HashSet<DeviceRole> ActiveFeatures { get; init; } = new();
    public ScreenEdge AssignedEdge { get; set; } = ScreenEdge.None;
    public Guid? AssignedAdapter { get; set; }

    /// <summary>Lower = higher priority for connection slots.</summary>
    public int ConnectionPriority { get; set; }

    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Per-device audio volume, 0.0–1.0.</summary>
    public float Volume { get; set; } = 1.0f;

    /// <summary>Whether this device receives the mic stream.</summary>
    public bool MicEnabled { get; set; }
}
