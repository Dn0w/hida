using BtKvm.Core.Devices;
using BtKvm.Core.Hid;
using BtKvm.Core.Models;
using BtKvm.Core.Settings;
using BtKvm.Core.Switching;
using BtKvm.Windows.Platform;

namespace BtKvm.Windows.Tray;

/// <summary>
/// System-tray host (FUNCTION-SPEC.md §12) for the HID slice. Owns the core object graph,
/// renders the device list, and drives quick-switching from menu clicks. Background events
/// (input-hook thread, WinRT) are marshaled onto the UI thread before touching WinForms.
/// </summary>
public sealed class TrayApplication : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly SynchronizationContext _ui;

    private readonly WinRtBleAdapter _ble;
    private readonly Win32InputCapture _input;
    private readonly HidModule _hid;
    private readonly DeviceManager _devices;
    private readonly QuickSwitchEngine _switch;
    private readonly Persistence _persistence;
    private readonly AppSettings _settings;

    public TrayApplication()
    {
        _ui = SynchronizationContext.Current
              ?? throw new InvalidOperationException("TrayApplication must be created on the UI thread.");

        // ---- Build the core graph ----
        _persistence = new Persistence();
        _settings = _persistence.Read();

        _ble = new WinRtBleAdapter();
        _input = new Win32InputCapture();
        _hid = new HidModule(_ble, _input);
        _devices = new DeviceManager(_hid) { AutoRegisterUnknownCentrals = true };
        _switch = new QuickSwitchEngine(_devices, _hid);

        // Restore previously paired devices and switch order.
        foreach (var device in _settings.PairedDevices)
            _devices.PairDevice(device);
        _switch.SetSwitchOrder(_settings.SwitchOrder);
        _hid.SetBroadcastMode(_settings.BroadcastMode);

        // ---- React to background events on the UI thread ----
        _devices.DeviceStateChanged += (_, _) => Post(RebuildMenu);
        _devices.DeviceAutoRegistered += (_, _) => Post(RebuildMenu);
        _switch.SwitchCompleted += (_, e) => Post(() => OnSwitched(e));
        _switch.SwitchFailed += (_, e) => Post(() =>
            ShowBalloon("Switch failed", e.Reason, ToolTipIcon.Warning));

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = "BT-KVM",
        };
        RebuildMenu();

        // Start advertising + input capture. Failures (e.g. no BT radio) surface as a balloon.
        try
        {
            _hid.Start();
        }
        catch (Exception ex)
        {
            ShowBalloon("BT-KVM failed to start", ex.Message, ToolTipIcon.Error);
        }
    }

    private void RebuildMenu()
    {
        var menu = new ContextMenuStrip();

        var header = new ToolStripMenuItem("BT-KVM") { Enabled = false };
        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());

        var devices = _devices.GetPairedDevices().OrderBy(d => d.Name).ToList();
        if (devices.Count == 0)
        {
            menu.Items.Add(new ToolStripMenuItem("No devices — pair via Windows Bluetooth settings")
            {
                Enabled = false,
            });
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
                item.Click += (_, _) =>
                {
                    if (item.Tag is Guid id) _switch.SwitchTo(id);
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new ToolStripSeparator());

        var broadcast = new ToolStripMenuItem("Broadcast Mode")
        {
            Checked = _hid.BroadcastMode,
            CheckOnClick = true,
        };
        broadcast.Click += (_, _) =>
        {
            _hid.SetBroadcastMode(broadcast.Checked);
            _settings.BroadcastMode = broadcast.Checked;
        };
        menu.Items.Add(broadcast);

        menu.Items.Add(new ToolStripSeparator());

        var quit = new ToolStripMenuItem("Quit");
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);

        var old = _trayIcon.ContextMenuStrip;
        _trayIcon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private static string Marker(Device d, Guid? activeId) =>
        d.Id == activeId ? "◉" :                                  // ◉ active
        d.State is DeviceState.Connected or DeviceState.Suspended ? "●" : // ● connected
        d.State is DeviceState.Connecting ? "◌" :                 // ◌ connecting
        "✕";                                                      // ✕ lost

    private void OnSwitched(SwitchCompletedEventArgs e)
    {
        _trayIcon.Text = $"BT-KVM — {e.To.Name}";
        ShowBalloon("Switched", $"Now controlling {e.To.Name}", ToolTipIcon.Info);
        RebuildMenu();
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        _trayIcon.BalloonTipTitle = title;
        _trayIcon.BalloonTipText = text;
        _trayIcon.BalloonTipIcon = icon;
        _trayIcon.ShowBalloonTip(2000);
    }

    private void Quit()
    {
        try
        {
            // Persist the current device set + preferences before exit.
            _settings.PairedDevices = _devices.GetPairedDevices().ToList();
            _settings.BroadcastMode = _hid.BroadcastMode;
            _persistence.Write(_settings);
        }
        catch
        {
            // Best-effort persistence; never block shutdown on a write error.
        }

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
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
