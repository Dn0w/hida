using BtKma.Core.Devices;
using BtKma.Core.Hid;
using BtKma.Core.Models;
using BtKma.Core.Platform;
using BtKma.Core.Switching;
using BtKma.Core.Tests.Fakes;
using Xunit;

namespace BtKma.Core.Tests;

public class QuickSwitchEngineTests
{
    private sealed class Harness
    {
        public FakeBleAdapter Ble { get; } = new();
        public FakeInputCapture Input { get; } = new();
        public HidModule Hid { get; }
        public DeviceManager Devices { get; }
        public QuickSwitchEngine Switch { get; }

        public Harness()
        {
            Hid = new HidModule(Ble, Input);
            Devices = new DeviceManager(Hid);
            Switch = new QuickSwitchEngine(Devices, Hid);
            Hid.Start();
        }

        /// <summary>Pairs a device and simulates it connecting at the given handle.</summary>
        public Device AddConnected(string name, string addr, int handle)
        {
            var d = new Device { Name = name, BleRandomAddr = addr };
            Devices.PairDevice(d);
            Ble.SimulateConnect(d.Id.ToString(), addr, handle);
            return d;
        }
    }

    [Fact]
    public void SwitchTo_ConnectedDevice_SetsActiveHandleAndMarksActive()
    {
        var h = new Harness();
        var ipad = h.AddConnected("iPad", "aa:01", handle: 10);

        var ok = h.Switch.SwitchTo(ipad.Id);

        Assert.True(ok);
        Assert.Equal(10, h.Ble.ActiveHandle);
        Assert.Equal(ipad.Id, h.Devices.ActiveDevice?.Id);
        Assert.Contains(DeviceRole.Hid, ipad.ActiveFeatures);
    }

    [Fact]
    public void EndToEnd_InputRoutesToActiveDeviceAfterSwitch()
    {
        var h = new Harness();
        var ipad = h.AddConnected("iPad", "aa:01", 10);
        var iphone = h.AddConnected("iPhone", "aa:02", 20);

        h.Switch.SwitchTo(ipad.Id);
        h.Input.RaiseKey(new KeyEvent(0x04, true, KeyModifiers.None));

        h.Switch.SwitchTo(iphone.Id);
        h.Input.RaiseKey(new KeyEvent(0x05, true, KeyModifiers.None));

        Assert.Equal(10, h.Ble.KeyboardReports.First().Handle);
        Assert.Equal(20, h.Ble.KeyboardReports.Last().Handle);
    }

    [Fact]
    public void SwitchTo_AlreadyActive_IsNoOp()
    {
        var h = new Harness();
        var ipad = h.AddConnected("iPad", "aa:01", 10);
        h.Switch.SwitchTo(ipad.Id);

        var completedAgain = false;
        h.Switch.SwitchCompleted += (_, _) => completedAgain = true;
        var ok = h.Switch.SwitchTo(ipad.Id);

        Assert.True(ok);
        Assert.False(completedAgain);
    }

    [Fact]
    public void SwitchTo_DisconnectedDevice_Fails()
    {
        var h = new Harness();
        var d = new Device { Name = "Mac", BleRandomAddr = "aa:09" };
        h.Devices.PairDevice(d); // paired but never connected

        SwitchFailedEventArgs? failure = null;
        h.Switch.SwitchFailed += (_, e) => failure = e;
        var ok = h.Switch.SwitchTo(d.Id);

        Assert.False(ok);
        Assert.NotNull(failure);
        Assert.Equal(d.Id, failure!.DeviceId);
    }

    [Fact]
    public void SwitchCompleted_ReportsFromAndTo()
    {
        var h = new Harness();
        var a = h.AddConnected("A", "aa:01", 10);
        var b = h.AddConnected("B", "aa:02", 20);
        h.Switch.SwitchTo(a.Id);

        SwitchCompletedEventArgs? evt = null;
        h.Switch.SwitchCompleted += (_, e) => evt = e;
        h.Switch.SwitchTo(b.Id);

        Assert.NotNull(evt);
        Assert.Equal(a.Id, evt!.From?.Id);
        Assert.Equal(b.Id, evt.To.Id);
    }

    [Fact]
    public void SwitchToNext_CyclesThroughConnectedDevicesAndWraps()
    {
        var h = new Harness();
        var a = h.AddConnected("A", "aa:01", 10);
        var b = h.AddConnected("B", "aa:02", 20);
        var c = h.AddConnected("C", "aa:03", 30);
        h.Switch.SetSwitchOrder(new[] { a.Id, b.Id, c.Id });
        h.Switch.SwitchTo(a.Id);

        h.Switch.SwitchToNext();
        Assert.Equal(b.Id, h.Devices.ActiveDevice?.Id);

        h.Switch.SwitchToNext();
        Assert.Equal(c.Id, h.Devices.ActiveDevice?.Id);

        h.Switch.SwitchToNext(); // wrap
        Assert.Equal(a.Id, h.Devices.ActiveDevice?.Id);
    }

    [Fact]
    public void SwitchToNext_SkipsDisconnectedDevices()
    {
        var h = new Harness();
        var a = h.AddConnected("A", "aa:01", 10);
        var b = new Device { Name = "B", BleRandomAddr = "aa:02" };
        h.Devices.PairDevice(b); // paired, not connected
        var c = h.AddConnected("C", "aa:03", 30);
        h.Switch.SetSwitchOrder(new[] { a.Id, b.Id, c.Id });
        h.Switch.SwitchTo(a.Id);

        h.Switch.SwitchToNext(); // should skip b, land on c

        Assert.Equal(c.Id, h.Devices.ActiveDevice?.Id);
    }

    [Fact]
    public void DeviceDisconnect_ClearsActiveDevice()
    {
        var h = new Harness();
        var a = h.AddConnected("A", "aa:01", 10);
        h.Switch.SwitchTo(a.Id);

        h.Ble.SimulateDisconnect(a.Id.ToString());

        Assert.Null(h.Devices.ActiveDevice);
        Assert.Equal(DeviceState.Lost, a.State);
    }
}
