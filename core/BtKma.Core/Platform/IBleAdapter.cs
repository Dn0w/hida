using BtKma.Core.Models;

namespace BtKma.Core.Platform;

/// <summary>Raised when a remote central connects to the HID GATT service.</summary>
public sealed class CentralConnectedEventArgs : EventArgs
{
    public required string CentralId { get; init; }

    /// <summary>BLE address the central connected with (matches a Device.BleRandomAddr).</summary>
    public required string Address { get; init; }

    /// <summary>Opaque connection handle used to address this central for reports.</summary>
    public required int Handle { get; init; }
}

public sealed class CentralDisconnectedEventArgs : EventArgs
{
    public required string CentralId { get; init; }
}

/// <summary>
/// Platform abstraction for the BLE GATT HID peripheral role (FUNCTION-SPEC.md §2).
/// Implemented per-platform: WinRT GattServiceProvider (Windows),
/// CBPeripheralManager (macOS). The core only ever calls this interface.
/// </summary>
public interface IBleAdapter
{
    /// <summary>Registers the HID GATT service (using <paramref name="reportMap"/>) and begins advertising.</summary>
    void Start(byte[] reportMap);

    /// <summary>Unregisters the GATT service and stops advertising; closes all connections.</summary>
    void Stop();

    /// <summary>Sets the BLE random address advertised specifically to a given device.</summary>
    void SetRandomAddress(Guid deviceId, string address);

    /// <summary>Selects which connection handle receives HID reports when not in broadcast mode.</summary>
    void SetActiveConnection(int handle);

    /// <summary>When true, reports go to every connected central; when false, only the active one.</summary>
    void SetBroadcastMode(bool enabled);

    /// <summary>Sends a keyboard input report via GATT Notify (active connection, or all if broadcasting).</summary>
    void SendKeyboardReport(HidKeyboardReport report);

    /// <summary>Sends a mouse input report via GATT Notify (active connection, or all if broadcasting).</summary>
    void SendMouseReport(HidMouseReport report);

    event EventHandler<CentralConnectedEventArgs> CentralConnected;
    event EventHandler<CentralDisconnectedEventArgs> CentralDisconnected;
}
