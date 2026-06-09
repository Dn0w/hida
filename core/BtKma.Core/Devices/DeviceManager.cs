using BtKma.Core.Hid;
using BtKma.Core.Models;
using BtKma.Core.Platform;

namespace BtKma.Core.Devices;

/// <summary>
/// Central registry of paired/connected devices (FUNCTION-SPEC.md §1), scoped to the
/// HID vertical slice. Audio/mic wiring is intentionally omitted for now.
/// Maps incoming BLE connections to known devices and tracks their connection handles.
/// </summary>
public sealed class DeviceManager
{
    private readonly HidModule _hid;
    private readonly Dictionary<Guid, Device> _devices = new();
    private readonly Dictionary<Guid, int> _handles = new();   // deviceId -> BLE connection handle
    private readonly Dictionary<string, Guid> _addrIndex = new(StringComparer.OrdinalIgnoreCase);

    private Guid? _activeDeviceId;

    public DeviceManager(HidModule hid)
    {
        _hid = hid ?? throw new ArgumentNullException(nameof(hid));
        _hid.CentralConnected += OnCentralConnected;
        _hid.CentralDisconnected += OnCentralDisconnected;
    }

    public event EventHandler<Device>? DeviceStateChanged;

    /// <summary>
    /// When true, a central that connects with an unknown address is auto-registered as a
    /// new paired device. Useful for the HID slice / demo where pairing happens via the OS
    /// Bluetooth settings rather than an in-app pairing flow.
    /// </summary>
    public bool AutoRegisterUnknownCentrals { get; set; }

    /// <summary>Raised when a central is auto-registered, so the UI/persistence can react.</summary>
    public event EventHandler<Device>? DeviceAutoRegistered;

    /// <summary>The device currently receiving HID input, or null.</summary>
    public Device? ActiveDevice => _activeDeviceId is { } id ? _devices.GetValueOrDefault(id) : null;

    /// <summary>Adds a paired device to the registry and indexes its BLE address.</summary>
    public Device PairDevice(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _devices[device.Id] = device;
        if (!string.IsNullOrEmpty(device.BleRandomAddr))
            _addrIndex[device.BleRandomAddr] = device.Id;
        device.State = DeviceState.Paired;
        _hid.SetRandomAddress(device.Id, device.BleRandomAddr);
        RaiseStateChanged(device);
        return device;
    }

    /// <summary>Removes a device and frees any connection slot it held.</summary>
    public void UnpairDevice(Guid deviceId)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return;
        _handles.Remove(deviceId);
        if (!string.IsNullOrEmpty(device.BleRandomAddr))
            _addrIndex.Remove(device.BleRandomAddr);
        _devices.Remove(deviceId);
        if (_activeDeviceId == deviceId)
            _activeDeviceId = null;
    }

    public IReadOnlyCollection<Device> GetPairedDevices() => _devices.Values.ToList();

    public IReadOnlyCollection<Device> GetConnectedDevices() =>
        _devices.Values
            .Where(d => d.State is DeviceState.Connected or DeviceState.Suspended)
            .ToList();

    public Device? GetDevice(Guid deviceId) => _devices.GetValueOrDefault(deviceId);

    /// <summary>Resolves the live BLE connection handle for a connected device, or null.</summary>
    public int? GetHandle(Guid deviceId) =>
        _handles.TryGetValue(deviceId, out var h) ? h : null;

    /// <summary>
    /// Records that a device is now the active HID target. Called by the QuickSwitchEngine
    /// after it performs the actual handle swap.
    /// </summary>
    public void MarkActive(Guid deviceId)
    {
        if (!_devices.ContainsKey(deviceId)) return;

        if (_activeDeviceId is { } prev && _devices.TryGetValue(prev, out var prevDevice))
        {
            prevDevice.ActiveFeatures.Remove(DeviceRole.Hid);
            RaiseStateChanged(prevDevice);
        }

        _activeDeviceId = deviceId;
        var device = _devices[deviceId];
        device.ActiveFeatures.Add(DeviceRole.Hid);
        RaiseStateChanged(device);
    }

    /// <summary>Updates which features (HID/Audio/Mic) are enabled for a device.</summary>
    public void SetDeviceRole(Guid deviceId, IEnumerable<DeviceRole> roles)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return;
        device.Roles.Clear();
        foreach (var r in roles) device.Roles.Add(r);
        RaiseStateChanged(device);
    }

    /// <summary>Updates per-device volume (0.0–1.0). Fires <see cref="DeviceVolumeChanged"/>.</summary>
    public void SetDeviceVolume(Guid deviceId, float level)
    {
        if (!_devices.TryGetValue(deviceId, out var device)) return;
        device.Volume = Math.Clamp(level, 0f, 1f);
        DeviceVolumeChanged?.Invoke(this, (deviceId, device.Volume));
    }

    /// <summary>Raised when a device's volume changes, so the AudioRouter can be updated.</summary>
    public event EventHandler<(Guid DeviceId, float Level)>? DeviceVolumeChanged;

    private void OnCentralConnected(object? sender, CentralConnectedEventArgs e)
    {
        if (!_addrIndex.TryGetValue(e.Address, out var deviceId))
        {
            if (!AutoRegisterUnknownCentrals) return;  // unknown central, not registering
            deviceId = AutoRegister(e.Address);
        }
        if (!_devices.TryGetValue(deviceId, out var device)) return;

        _handles[deviceId] = e.Handle;
        device.State = DeviceState.Connected;
        device.LastSeen = DateTimeOffset.UtcNow;
        RaiseStateChanged(device);
    }

    private void OnCentralDisconnected(object? sender, CentralDisconnectedEventArgs e)
    {
        // CentralId is the device id string in this slice.
        if (!Guid.TryParse(e.CentralId, out var deviceId)) return;
        if (!_devices.TryGetValue(deviceId, out var device)) return;

        _handles.Remove(deviceId);
        device.State = DeviceState.Lost;
        if (_activeDeviceId == deviceId)
            _activeDeviceId = null;
        RaiseStateChanged(device);
    }

    private Guid AutoRegister(string address)
    {
        var device = new Device
        {
            Name = $"Device {address}",
            BleRandomAddr = address,
            State = DeviceState.Paired,
        };
        _devices[device.Id] = device;
        _addrIndex[address] = device.Id;
        DeviceAutoRegistered?.Invoke(this, device);
        return device.Id;
    }

    private void RaiseStateChanged(Device device) => DeviceStateChanged?.Invoke(this, device);
}
