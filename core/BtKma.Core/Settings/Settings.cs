using BtKma.Core.Models;

namespace BtKma.Core.Settings;

/// <summary>
/// Persisted user configuration (FUNCTION-SPEC.md §13), scoped to the HID slice.
/// Audio/mic fields will be added alongside those modules. <see cref="Version"/> drives
/// schema migration in the persistence layer.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Schema version for migration. Bump on every breaking change.</summary>
    public int Version { get; set; } = CurrentVersion;

    public const int CurrentVersion = 1;

    // ---- Devices ----
    public List<Device> PairedDevices { get; set; } = new();
    public List<Guid> SwitchOrder { get; set; } = new();

    // ---- Switch behavior ----
    public bool EdgeEnabled { get; set; }
    public bool HotkeyEnabled { get; set; } = true;
    public Dictionary<ScreenEdge, Guid> EdgeMappings { get; set; } = new();
    public int EdgeDeadZone { get; set; } = 2;
    public int EdgeDwellTime { get; set; }

    // ---- HID ----
    public bool BroadcastMode { get; set; }

    // ---- UI ----
    public bool ShowSwitchOverlay { get; set; } = true;
    public bool StartOnLogin { get; set; }
    public string Theme { get; set; } = "System";
    public string Language { get; set; } = "en";
}
