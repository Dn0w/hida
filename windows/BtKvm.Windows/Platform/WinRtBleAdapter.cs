using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using BtKvm.Core.Hid;
using BtKvm.Core.Models;
using BtKvm.Core.Platform;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace BtKvm.Windows.Platform;

/// <summary>
/// Implements the BLE GATT HID peripheral role on Windows via WinRT
/// <see cref="GattServiceProvider"/> (requires Windows 10 1703+). Exposes the HID
/// service (0x1812) with separate Report characteristics for keyboard (Report ID 1) and
/// mouse (Report ID 2), and routes input reports to subscribed centrals via GATT Notify.
/// </summary>
/// <remarks>
/// Known WinRT limitations (cannot be worked around in user mode, documented for honesty):
/// <list type="bullet">
/// <item>WinRT advertises a single peripheral identity; per-device BLE random addresses
/// (<see cref="SetRandomAddress"/>) are not settable here — that needs the Multi-Adapter
/// path. The method stores the value but has no radio effect.</item>
/// <item>Windows' support for acting as a HID-over-GATT *peripheral* is limited; some
/// central OSes accept it, others ignore the HID service. This is why runtime testing on
/// real hardware is required.</item>
/// </list>
/// </remarks>
public sealed class WinRtBleAdapter : IBleAdapter
{
    // 16-bit Bluetooth SIG UUIDs expanded to full 128-bit form.
    private static readonly Guid HidServiceUuid = Uuid16(0x1812);
    private static readonly Guid ReportMapUuid = Uuid16(0x2A4B);
    private static readonly Guid ReportUuid = Uuid16(0x2A4D);
    private static readonly Guid HidInformationUuid = Uuid16(0x2A4A);
    private static readonly Guid HidControlPointUuid = Uuid16(0x2A4C);
    private static readonly Guid ProtocolModeUuid = Uuid16(0x2A4E);
    private static readonly Guid ReportReferenceUuid = Uuid16(0x2908);

    private const byte ReportTypeInput = 0x01;

    private GattServiceProvider? _provider;
    private GattLocalCharacteristic? _keyboardReport;
    private GattLocalCharacteristic? _mouseReport;

    // Subscribed centrals, keyed by a stable handle we assign.
    private readonly ConcurrentDictionary<int, GattSubscribedClient> _clients = new();
    private readonly Dictionary<string, int> _deviceIdToHandle = new();
    private readonly Dictionary<Guid, string> _randomAddresses = new();
    private int _nextHandle = 1;
    private int? _activeHandle;
    private bool _broadcast;

    public event EventHandler<CentralConnectedEventArgs>? CentralConnected;
    public event EventHandler<CentralDisconnectedEventArgs>? CentralDisconnected;

    public void Start(byte[] reportMap)
    {
        InitializeAsync(reportMap).GetAwaiter().GetResult();
    }

    public void Stop()
    {
        try
        {
            _provider?.StopAdvertising();
        }
        finally
        {
            _provider = null;
            _keyboardReport = null;
            _mouseReport = null;
            _clients.Clear();
            _deviceIdToHandle.Clear();
            _activeHandle = null;
        }
    }

    public void SetRandomAddress(Guid deviceId, string address) =>
        _randomAddresses[deviceId] = address; // stored only; see remarks on WinRT limitation

    public void SetActiveConnection(int handle) => _activeHandle = handle;

    public void SetBroadcastMode(bool enabled) => _broadcast = enabled;

    public void SendKeyboardReport(HidKeyboardReport report) =>
        Notify(_keyboardReport, report.ToBytes());

    public void SendMouseReport(HidMouseReport report) =>
        Notify(_mouseReport, report.ToBytes());

    private async Task InitializeAsync(byte[] reportMap)
    {
        var providerResult = await GattServiceProvider.CreateAsync(HidServiceUuid);
        if (providerResult.Error != BluetoothError.Success)
            throw new InvalidOperationException($"Failed to create HID GATT service: {providerResult.Error}");

        _provider = providerResult.ServiceProvider;
        var service = _provider.Service;

        // Report Map (0x2A4B) — read-only static value describing the HID layout.
        await CreateReadCharacteristicAsync(service, ReportMapUuid, reportMap);

        // HID Information (0x2A4A): bcdHID=0x0111, country=0, flags=0x02 (NormallyConnectable).
        await CreateReadCharacteristicAsync(service, HidInformationUuid, [0x11, 0x01, 0x00, 0x02]);

        // Protocol Mode (0x2A4E): 0x01 = Report Protocol.
        await CreateReadCharacteristicAsync(service, ProtocolModeUuid, [0x01],
            extraProps: GattCharacteristicProperties.WriteWithoutResponse);

        // HID Control Point (0x2A4C): write-without-response; suspend/exit-suspend (ignored here).
        await CreateCharacteristicAsync(service, HidControlPointUuid,
            GattCharacteristicProperties.WriteWithoutResponse, staticValue: null);

        // Input Report characteristics — Notify, each tagged with a Report Reference descriptor.
        _keyboardReport = await CreateInputReportAsync(service, HidDescriptors.KeyboardReportId);
        _mouseReport = await CreateInputReportAsync(service, HidDescriptors.MouseReportId);

        // Connection tracking is driven by subscriptions to the keyboard report characteristic.
        _keyboardReport.SubscribedClientsChanged += OnSubscribedClientsChanged;

        var advParams = new GattServiceProviderAdvertisingParameters
        {
            IsConnectable = true,
            IsDiscoverable = true,
        };
        _provider.StartAdvertising(advParams);
    }

    private async Task<GattLocalCharacteristic> CreateInputReportAsync(
        GattLocalService service, byte reportId)
    {
        var ch = await CreateCharacteristicAsync(service, ReportUuid,
            GattCharacteristicProperties.Notify | GattCharacteristicProperties.Read,
            staticValue: null);

        // Report Reference descriptor (0x2908): [reportId, reportType=Input].
        var descParams = new GattLocalDescriptorParameters
        {
            StaticValue = ToBuffer([reportId, ReportTypeInput]),
            ReadProtectionLevel = GattProtectionLevel.Plain,
        };
        var descResult = await ch.CreateDescriptorAsync(ReportReferenceUuid, descParams);
        if (descResult.Error != BluetoothError.Success)
            throw new InvalidOperationException($"Report Reference descriptor failed: {descResult.Error}");

        return ch;
    }

    private static async Task CreateReadCharacteristicAsync(
        GattLocalService service, Guid uuid, byte[] value,
        GattCharacteristicProperties extraProps = GattCharacteristicProperties.None)
    {
        await CreateCharacteristicAsync(service, uuid,
            GattCharacteristicProperties.Read | extraProps, ToBuffer(value));
    }

    private static async Task<GattLocalCharacteristic> CreateCharacteristicAsync(
        GattLocalService service, Guid uuid, GattCharacteristicProperties props, IBuffer? staticValue)
    {
        var parameters = new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = props,
            ReadProtectionLevel = GattProtectionLevel.Plain,
            WriteProtectionLevel = GattProtectionLevel.Plain,
        };
        if (staticValue is not null)
            parameters.StaticValue = staticValue;

        var result = await service.CreateCharacteristicAsync(uuid, parameters);
        if (result.Error != BluetoothError.Success)
            throw new InvalidOperationException($"Failed to create characteristic {uuid}: {result.Error}");
        return result.Characteristic;
    }

    private void OnSubscribedClientsChanged(GattLocalCharacteristic sender, object args)
    {
        var current = sender.SubscribedClients;
        var currentIds = new HashSet<string>(current.Select(c => c.Session.DeviceId.Id));

        // New subscriptions -> CentralConnected.
        foreach (var client in current)
        {
            var id = client.Session.DeviceId.Id;
            if (_deviceIdToHandle.ContainsKey(id)) continue;

            int handle = Interlocked.Increment(ref _nextHandle);
            _deviceIdToHandle[id] = handle;
            _clients[handle] = client;

            // No live BLE address from WinRT; surface the device id as both id and address
            // so the DeviceManager can match what it persisted at pair time.
            CentralConnected?.Invoke(this, new CentralConnectedEventArgs
            {
                CentralId = id,
                Address = id,
                Handle = handle,
            });
        }

        // Dropped subscriptions -> CentralDisconnected.
        foreach (var (id, handle) in _deviceIdToHandle.Where(kv => !currentIds.Contains(kv.Key)).ToList())
        {
            _deviceIdToHandle.Remove(id);
            _clients.TryRemove(handle, out _);
            if (_activeHandle == handle) _activeHandle = null;
            CentralDisconnected?.Invoke(this, new CentralDisconnectedEventArgs { CentralId = id });
        }
    }

    private void Notify(GattLocalCharacteristic? characteristic, byte[] payload)
    {
        if (characteristic is null) return;
        var buffer = ToBuffer(payload);

        if (_broadcast)
        {
            // Fire-and-forget to all subscribers.
            _ = characteristic.NotifyValueAsync(buffer);
            return;
        }

        if (_activeHandle is { } h && _clients.TryGetValue(h, out var client))
            _ = characteristic.NotifyValueAsync(buffer, client);
    }

    private static IBuffer ToBuffer(byte[] bytes) => bytes.AsBuffer();

    private static Guid Uuid16(ushort id) =>
        new(id, 0x0000, 0x1000, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB);
}
