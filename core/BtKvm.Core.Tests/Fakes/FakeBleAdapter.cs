using BtKvm.Core.Models;
using BtKvm.Core.Platform;

namespace BtKvm.Core.Tests.Fakes;

/// <summary>A record of one report delivery, capturing where it went.</summary>
public sealed record SentReport(int? Handle, bool Broadcast, byte[] Bytes, bool IsKeyboard);

/// <summary>
/// In-memory <see cref="IBleAdapter"/> for tests. Records every report sent, tracks the
/// active handle and broadcast mode, and lets tests simulate centrals connecting/dropping.
/// </summary>
public sealed class FakeBleAdapter : IBleAdapter
{
    public bool Started { get; private set; }
    public byte[]? RegisteredReportMap { get; private set; }
    public int? ActiveHandle { get; private set; }
    public bool BroadcastMode { get; private set; }
    public Dictionary<Guid, string> RandomAddresses { get; } = new();
    public List<SentReport> Sent { get; } = new();

    public event EventHandler<CentralConnectedEventArgs>? CentralConnected;
    public event EventHandler<CentralDisconnectedEventArgs>? CentralDisconnected;

    public void Start(byte[] reportMap)
    {
        Started = true;
        RegisteredReportMap = reportMap;
    }

    public void Stop()
    {
        Started = false;
        ActiveHandle = null;
    }

    public void SetRandomAddress(Guid deviceId, string address) =>
        RandomAddresses[deviceId] = address;

    public void SetActiveConnection(int handle) => ActiveHandle = handle;

    public void SetBroadcastMode(bool enabled) => BroadcastMode = enabled;

    public void SendKeyboardReport(HidKeyboardReport report) =>
        Sent.Add(new SentReport(BroadcastMode ? null : ActiveHandle, BroadcastMode, report.ToBytes(), IsKeyboard: true));

    public void SendMouseReport(HidMouseReport report) =>
        Sent.Add(new SentReport(BroadcastMode ? null : ActiveHandle, BroadcastMode, report.ToBytes(), IsKeyboard: false));

    // ---- Test helpers ----

    public void SimulateConnect(string centralId, string address, int handle) =>
        CentralConnected?.Invoke(this, new CentralConnectedEventArgs
        {
            CentralId = centralId,
            Address = address,
            Handle = handle,
        });

    public void SimulateDisconnect(string centralId) =>
        CentralDisconnected?.Invoke(this, new CentralDisconnectedEventArgs { CentralId = centralId });

    public IEnumerable<SentReport> KeyboardReports => Sent.Where(s => s.IsKeyboard);
    public IEnumerable<SentReport> MouseReports => Sent.Where(s => !s.IsKeyboard);
}
