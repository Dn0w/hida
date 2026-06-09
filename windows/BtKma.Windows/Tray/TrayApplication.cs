using BtKma.Core.Audio;
using BtKma.Core.Devices;
using BtKma.Core.Hid;
using BtKma.Core.Hotkeys;
using BtKma.Core.Mic;
using BtKma.Core.Models;
using BtKma.Core.Notifications;
using BtKma.Core.Settings;
using BtKma.Core.Switching;
using BtKma.Windows.Platform;

namespace BtKma.Windows.Tray;

/// <summary>
/// System-tray host (FUNCTION-SPEC.md §12). Owns the full object graph — HID, A2DP audio,
/// mic share, quick-switch, edge detection, hotkeys, priority, settings — and renders the
/// tray menu. Background events (input/WinRT/socket threads) are marshaled to the UI thread.
/// </summary>
public sealed class TrayApplication : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly SynchronizationContext _ui;
    private readonly SettingsManager _settingsMgr;
    private AppSettings S => _settingsMgr.Current;

    // HID
    private readonly WinRtBleAdapter _ble;
    private readonly Win32InputCapture _input;
    private readonly HidModule _hid;
    private readonly DeviceManager _devices;
    private readonly QuickSwitchEngine _switch;

    // Audio out (A2DP) + mic
    private readonly WasapiAudioSink _audioSink;
    private readonly AudioRouter _router;
    private readonly Win32A2dpTransport _a2dpTransport;
    private readonly NativeSbcDecoder _sbc;
    private readonly A2dpModule _a2dp;
    private readonly WasapiMicCapture _micCapture;
    private readonly MicUdpTransport _micTransport;
    private readonly MicModule _mic;
    private readonly FullDuplexManager _fullDuplex;

    // Switching ergonomics
    private readonly Win32Hotkeys _hotkeyPlatform;
    private readonly HotkeyManager _hotkeys;
    private readonly Win32CursorMonitor _cursor;
    private readonly EdgeDetector _edge;
    private readonly ConnectionPriorityManager _priority;
    private readonly WinRtAdapterManager _adapters;

    // Notifications
    private readonly NotificationService _notify;

    public TrayApplication()
    {
        _ui = SynchronizationContext.Current
              ?? throw new InvalidOperationException("TrayApplication must be created on the UI thread.");

        _settingsMgr = new SettingsManager();

        _trayIcon = new NotifyIcon { Icon = SystemIcons.Application, Visible = true, Text = "BT-KMA" };
        _notify = new NotificationService(new TrayNotifier(_trayIcon));
        _notify.SetQuiet(false);

        // ---- HID ----
        _ble = new WinRtBleAdapter();
        _input = new Win32InputCapture();
        _hid = new HidModule(_ble, _input);
        _devices = new DeviceManager(_hid) { AutoRegisterUnknownCentrals = true };
        _switch = new QuickSwitchEngine(_devices, _hid);

        // ---- Audio out (A2DP sink) ----
        _audioSink = new WasapiAudioSink();
        _router = new AudioRouter(_audioSink);
        _a2dpTransport = new Win32A2dpTransport();
        _sbc = new NativeSbcDecoder();
        _a2dp = new A2dpModule(_a2dpTransport, _sbc, _router, ResolveDeviceByBdAddr);

        // ---- Mic share ----
        _micCapture = new WasapiMicCapture();
        _micTransport = new MicUdpTransport();
        _mic = new MicModule(_micCapture, _micTransport, MakeEncoder, S.MicCodec);

        _fullDuplex = new FullDuplexManager(_a2dp, _mic);

        // Wire audio into the switch sequence.
        _switch.A2dp = _a2dp;
        _switch.AudioRouter = _router;
        _switch.Mic = _mic;

        // ---- Switching ergonomics ----
        _hotkeyPlatform = new Win32Hotkeys();
        _hotkeys = new HotkeyManager(_hotkeyPlatform);
        _cursor = new Win32CursorMonitor();
        _edge = new EdgeDetector(_cursor);
        _priority = new ConnectionPriorityManager();
        _adapters = new WinRtAdapterManager();

        ApplySettings();
        WireEvents();
        RebuildMenu();
        StartSubsystems();
    }

    // ---------------------------------------------------------------- setup

    private void ApplySettings()
    {
        foreach (var device in S.PairedDevices)
        {
            _devices.PairDevice(device);
            _priority.Register(device.Id, device.ConnectionPriority);
        }
        _switch.SetSwitchOrder(S.SwitchOrder);
        _hid.SetBroadcastMode(S.BroadcastMode);
        _router.SetMixMode(S.MixMode);
        _router.SetMasterVolume(S.MasterVolume);
        _priority.Init(7);
        _priority.SetEvictionPolicy(S.EvictionPolicy);
        _mic.SetGain(S.MicGain);
        _mic.SetPort(S.MicRtpPort);
        _mic.SetFollowActiveDevice(S.MicFollowActiveDevice);
        _edge.SetDeadZone(S.EdgeDeadZone);
        _edge.SetDwellTime(S.EdgeDwellTime);
        _edge.SetMultiMonitorMode(S.MultiMonitorMode);

        // Hotkeys: use saved bindings, or sensible defaults so switching is testable out of the box.
        var binds = S.Hotkeys.Count > 0 ? S.Hotkeys : DefaultHotkeys();
        foreach (var (action, combo) in binds)
            _hotkeys.Register(action, combo);
        S.Hotkeys = new Dictionary<HotkeyAction, KeyCombo>(binds);
    }

    private static Dictionary<HotkeyAction, KeyCombo> DefaultHotkeys() => new()
    {
        // Ctrl+Alt+Right / Left to cycle, Ctrl+Alt+B to toggle broadcast.
        [HotkeyAction.SwitchNext] = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x27),
        [HotkeyAction.SwitchPrevious] = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x25),
        [HotkeyAction.ToggleBroadcast] = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x42),
    };

    private void WireEvents()
    {
        _devices.DeviceStateChanged += (_, _) => Post(() => { AutoAssignEdges(); RebuildMenu(); });
        _devices.DeviceAutoRegistered += (_, d) => Post(() =>
        {
            _priority.Register(d.Id, d.ConnectionPriority);
            _notify.DeviceConnected(d);
        });
        _devices.DeviceVolumeChanged += (_, e) => _router.SetVolume(e.DeviceId, e.Level);

        _switch.SwitchCompleted += (_, e) => Post(() => OnSwitched(e));
        _switch.SwitchFailed += (_, e) => Post(() => _notify.ConnectionFailed(
            _devices.GetDevice(e.DeviceId) ?? new Device { Name = "device" }, e.Reason));

        _edge.EdgeTriggered += (_, e) => Post(() => _switch.SwitchTo(e.DeviceId));
        _hotkeys.ActionTriggered += (_, a) => Post(() => OnHotkey(a));
    }

    private void StartSubsystems()
    {
        TryStart("HID", () => _hid.Start());
        TryStart("Audio output", () => _router.Init());
        TryStart("A2DP sink", () => _a2dp.Start());
        TryStart("Mic share", () =>
        {
            if (S.MicEnabled) _mic.Start();
        });
        TryStart("Edge detection", () =>
        {
            if (S.EdgeEnabled) { AutoAssignEdges(); _edge.Start(); }
        });
    }

    private void TryStart(string what, Action start)
    {
        try { start(); }
        catch (Exception ex) { _notify.ConnectionFailed(new Device { Name = what }, ex.Message); }
    }

    // ---------------------------------------------------------------- behavior

    private void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.SwitchNext: _switch.SwitchToNext(); break;
            case HotkeyAction.SwitchPrevious: _switch.SwitchToPrevious(); break;
            case HotkeyAction.ToggleBroadcast: ToggleBroadcast(); break;
            case HotkeyAction.ToggleMic: ToggleMic(); break;
            case HotkeyAction.ShowSettings: OpenSettingsFile(); break;
            case >= HotkeyAction.SwitchDevice1 and <= HotkeyAction.SwitchDevice7:
                int idx = action - HotkeyAction.SwitchDevice1;
                var ordered = OrderedDevices();
                if (idx < ordered.Count) _switch.SwitchTo(ordered[idx].Id);
                break;
        }
    }

    private void OnSwitched(SwitchCompletedEventArgs e)
    {
        _trayIcon.Text = $"BT-KMA — {e.To.Name}";
        _priority.Touch(e.To.Id);
        if (S.ShowSwitchOverlay) _notify.DeviceSwitched(e.From ?? e.To, e.To);
        RebuildMenu();
    }

    /// <summary>Maps the four screen edges to the first connected devices (so edge-switch is usable).</summary>
    private void AutoAssignEdges()
    {
        var connected = _devices.GetConnectedDevices().OrderBy(d => d.Name).ToList();
        ScreenEdge[] edges = { ScreenEdge.Left, ScreenEdge.Right, ScreenEdge.Top, ScreenEdge.Bottom };
        for (int i = 0; i < edges.Length; i++)
            _edge.SetEdgeMapping(edges[i], i < connected.Count ? connected[i].Id : null);
    }

    private void ToggleBroadcast()
    {
        bool on = !_hid.BroadcastMode;
        _hid.SetBroadcastMode(on);
        S.BroadcastMode = on;
        RebuildMenu();
    }

    private void ToggleMic()
    {
        S.MicEnabled = !S.MicEnabled;
        if (S.MicEnabled) TryStart("Mic share", () => _mic.Start());
        else _mic.Stop();
        RebuildMenu();
    }

    private void ToggleMix()
    {
        S.MixMode = S.MixMode == MixMode.Mix ? MixMode.SingleSource : MixMode.Mix;
        _router.SetMixMode(S.MixMode);
        RebuildMenu();
    }

    private void ToggleEdge()
    {
        S.EdgeEnabled = !S.EdgeEnabled;
        if (S.EdgeEnabled) { AutoAssignEdges(); _edge.Start(); } else _edge.Stop();
        RebuildMenu();
    }

    private IAudioEncoder MakeEncoder(MicCodec codec) => codec switch
    {
        MicCodec.G711_ULAW => new G711MuLawEncoder(),
        _ => new OpusAudioEncoder(),
    };

    /// <summary>Resolves an A2DP source BD_ADDR to a known device (matches stored addresses).</summary>
    private Guid? ResolveDeviceByBdAddr(string bdAddr)
    {
        var match = _devices.GetPairedDevices().FirstOrDefault(d =>
            string.Equals(d.BdAddr, bdAddr, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.BleRandomAddr, bdAddr, StringComparison.OrdinalIgnoreCase));
        return match?.Id;
    }

    private List<Device> OrderedDevices()
    {
        var order = S.SwitchOrder;
        var paired = _devices.GetPairedDevices().ToList();
        return order.Count > 0
            ? order.Select(id => paired.FirstOrDefault(d => d.Id == id)).Where(d => d is not null).Cast<Device>().ToList()
            : paired.OrderBy(d => d.Name).ToList();
    }

    // ---------------------------------------------------------------- menu

    private void RebuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("BT-KMA") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());

        var devices = _devices.GetPairedDevices().OrderBy(d => d.Name).ToList();
        if (devices.Count == 0)
        {
            menu.Items.Add(new ToolStripMenuItem("No devices — pair via Windows Bluetooth settings") { Enabled = false });
        }
        else
        {
            var activeId = _devices.ActiveDevice?.Id;
            foreach (var device in devices)
            {
                var item = new ToolStripMenuItem($"{Marker(device, activeId)} {device.Name}  ({device.State})")
                {
                    Tag = device.Id,
                    Checked = device.Id == activeId,
                    Enabled = device.State is DeviceState.Connected or DeviceState.Suspended,
                };
                item.Click += (_, _) => { if (item.Tag is Guid id) _switch.SwitchTo(id); };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Toggle("Broadcast Mode", _hid.BroadcastMode, ToggleBroadcast));
        menu.Items.Add(Toggle("Mic Share", S.MicEnabled, ToggleMic));
        menu.Items.Add(Toggle("Mix Audio", S.MixMode == MixMode.Mix, ToggleMix));
        menu.Items.Add(Toggle("Edge Switching", _edge.IsEnabled, ToggleEdge));
        menu.Items.Add(new ToolStripSeparator());

        var settings = new ToolStripMenuItem("Settings (open config)…");
        settings.Click += (_, _) => OpenSettingsFile();
        menu.Items.Add(settings);

        var quit = new ToolStripMenuItem("Quit");
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);

        var old = _trayIcon.ContextMenuStrip;
        _trayIcon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private static ToolStripMenuItem Toggle(string text, bool on, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Checked = on };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static string Marker(Device d, Guid? activeId) =>
        d.Id == activeId ? "◉"
        : d.State is DeviceState.Connected or DeviceState.Suspended ? "●"
        : d.State is DeviceState.Connecting ? "◌"
        : "✕";

    private void OpenSettingsFile()
    {
        Save();
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Persistence.GetDefaultConfigPath()) { UseShellExecute = true });
        }
        catch { /* no editor association — ignore */ }
    }

    // ---------------------------------------------------------------- lifecycle

    private void Save()
    {
        try
        {
            S.PairedDevices = _devices.GetPairedDevices().ToList();
            S.BroadcastMode = _hid.BroadcastMode;
            _settingsMgr.Save();
        }
        catch { /* best-effort */ }
    }

    private void Quit()
    {
        Save();
        _edge.Stop();
        _hotkeys.Dispose();
        _hotkeyPlatform.Dispose();
        _mic.Stop();
        _a2dp.Stop();
        _router.Stop();
        _hid.Stop();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        ExitThread();
    }

    private void Post(Action action) => _ui.Post(_ => action(), null);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hid.Dispose();
            _sbc.Dispose();
            _a2dpTransport.Dispose();
            _audioSink.Dispose();
            _micCapture.Dispose();
            _micTransport.Dispose();
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
