using BtKvm.Core.Models;
using BtKvm.Core.Platform;

namespace BtKvm.Core.Hid;

/// <summary>
/// Manages the PC as a BLE GATT HID peripheral (FUNCTION-SPEC.md §2).
/// Wires physical input capture to HID report delivery through the platform
/// <see cref="IBleAdapter"/>, and tracks the active connection / broadcast state.
/// Platform-agnostic: all OS specifics live behind the injected adapters.
/// </summary>
public sealed class HidModule : IDisposable
{
    private readonly IBleAdapter _ble;
    private readonly IInputCapture _input;
    private readonly InputTranslator _translator = new();

    private bool _started;
    private int? _activeHandle;

    public HidModule(IBleAdapter ble, IInputCapture input)
    {
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _input = input ?? throw new ArgumentNullException(nameof(input));
    }

    /// <summary>Whether HID input is currently being captured and forwarded.</summary>
    public bool IsStarted => _started;

    /// <summary>Active connection handle receiving reports, or null if none selected.</summary>
    public int? ActiveHandle => _activeHandle;

    /// <summary>Whether reports are broadcast to all connected centrals.</summary>
    public bool BroadcastMode { get; private set; }

    /// <summary>Re-raised when a central connects (after the adapter matches its address).</summary>
    public event EventHandler<CentralConnectedEventArgs>? CentralConnected;

    /// <summary>Re-raised when a central disconnects.</summary>
    public event EventHandler<CentralDisconnectedEventArgs>? CentralDisconnected;

    /// <summary>
    /// Registers the GATT HID service, begins advertising, and installs input hooks.
    /// Idempotent: a second call while started is a no-op.
    /// </summary>
    public void Start()
    {
        if (_started) return;

        _ble.CentralConnected += OnCentralConnected;
        _ble.CentralDisconnected += OnCentralDisconnected;
        _input.KeyboardEvent += OnKeyboardEvent;
        _input.MouseEvent += OnMouseEvent;

        _ble.Start(HidDescriptors.CompositeKeyboardMouse);
        _input.Start();
        _started = true;
    }

    /// <summary>Stops input capture and tears down the GATT service.</summary>
    public void Stop()
    {
        if (!_started) return;

        _input.Stop();
        _ble.Stop();

        _ble.CentralConnected -= OnCentralConnected;
        _ble.CentralDisconnected -= OnCentralDisconnected;
        _input.KeyboardEvent -= OnKeyboardEvent;
        _input.MouseEvent -= OnMouseEvent;

        _activeHandle = null;
        _started = false;
    }

    /// <summary>
    /// Selects which connection handle receives HID reports (target &lt; 1ms: a pointer swap).
    /// Resets translator state so held keys don't bleed across the switch.
    /// </summary>
    public void SetActiveConnection(int handle)
    {
        _activeHandle = handle;
        _translator.Reset();
        _ble.SetActiveConnection(handle);
    }

    /// <summary>Enables/disables broadcast mode (identical reports to all connected centrals).</summary>
    public void SetBroadcastMode(bool enabled)
    {
        BroadcastMode = enabled;
        _ble.SetBroadcastMode(enabled);
    }

    /// <summary>Configures the BLE random address advertised to a specific device.</summary>
    public void SetRandomAddress(Guid deviceId, string address) =>
        _ble.SetRandomAddress(deviceId, address);

    private void OnKeyboardEvent(object? sender, KeyEvent ev)
    {
        if (!CanSend) return;
        var report = _translator.ApplyKey(ev);
        if (report is { } r)
            _ble.SendKeyboardReport(r);
    }

    private void OnMouseEvent(object? sender, MouseEvent ev)
    {
        if (!CanSend) return;
        _ble.SendMouseReport(_translator.ApplyMouse(ev));
    }

    // Reports are only meaningful when broadcasting or when a target is selected.
    private bool CanSend => BroadcastMode || _activeHandle is not null;

    private void OnCentralConnected(object? sender, CentralConnectedEventArgs e) =>
        CentralConnected?.Invoke(this, e);

    private void OnCentralDisconnected(object? sender, CentralDisconnectedEventArgs e)
    {
        CentralDisconnected?.Invoke(this, e);
    }

    public void Dispose() => Stop();
}
