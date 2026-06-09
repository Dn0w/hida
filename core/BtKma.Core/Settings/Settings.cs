using BtKma.Core.Audio;
using BtKma.Core.Devices;
using BtKma.Core.Hotkeys;
using BtKma.Core.Mic;
using BtKma.Core.Models;
using BtKma.Core.Switching;

namespace BtKma.Core.Settings;

/// <summary>
/// Persisted user configuration — full schema per FUNCTION-SPEC.md §13.
/// <see cref="Version"/> drives migration in the persistence layer.
/// </summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 2;

    /// <summary>Schema version for migration. Bump on every breaking change.</summary>
    public int Version { get; set; } = CurrentVersion;

    // ---- Devices ----
    public List<Device> PairedDevices { get; set; } = new();
    public List<Guid> SwitchOrder { get; set; } = new();
    public List<Guid> ConnectionPriorityOrder { get; set; } = new();
    public EvictionPolicy EvictionPolicy { get; set; } = EvictionPolicy.LeastRecentlyUsed;

    // ---- Switch behavior ----
    public bool EdgeEnabled { get; set; }
    public bool HotkeyEnabled { get; set; } = true;
    public bool AutoFollowAudio { get; set; }
    public Dictionary<ScreenEdge, Guid> EdgeMappings { get; set; } = new();
    public int EdgeDeadZone { get; set; } = 2;
    public int EdgeDwellTime { get; set; }
    public MultiMonitorMode MultiMonitorMode { get; set; } = MultiMonitorMode.PrimaryOnly;
    public Dictionary<string, Dictionary<ScreenEdge, Guid>> PerMonitorEdgeMappings { get; set; } = new();

    // ---- HID ----
    public bool BroadcastMode { get; set; }
    public Dictionary<HotkeyAction, KeyCombo> Hotkeys { get; set; } = new();

    // ---- Audio output ----
    public string? AudioOutputDevice { get; set; }
    public Dictionary<Guid, float> PerDeviceVolume { get; set; } = new();
    public float MasterVolume { get; set; } = 1.0f;
    public MixMode MixMode { get; set; } = MixMode.SingleSource;

    // ---- Mic ----
    public bool MicEnabled { get; set; }
    public string? MicInputDevice { get; set; }
    public MicCodec MicCodec { get; set; } = MicCodec.Opus;
    public int MicRtpPort { get; set; } = 5004;
    public float MicGain { get; set; } = 1.0f;
    public bool MicFollowActiveDevice { get; set; }
    public string? VirtualMicDriverId { get; set; }
    public bool ScoPreferred { get; set; }
    public Dictionary<Guid, bool> PerDeviceMicEnabled { get; set; } = new();

    // ---- UI ----
    public bool ShowSwitchOverlay { get; set; } = true;
    public bool StartOnLogin { get; set; }
    public string Theme { get; set; } = "System";
    public string Language { get; set; } = "en";
}
