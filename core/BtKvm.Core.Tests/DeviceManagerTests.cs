using BtKvm.Core.Devices;
using BtKvm.Core.Hid;
using BtKvm.Core.Models;
using BtKvm.Core.Tests.Fakes;
using Xunit;

namespace BtKvm.Core.Tests;

public class DeviceManagerTests
{
    private static (DeviceManager dm, FakeBleAdapter ble, HidModule hid) New()
    {
        var ble = new FakeBleAdapter();
        var hid = new HidModule(ble, new FakeInputCapture());
        hid.Start();
        return (new DeviceManager(hid), ble, hid);
    }

    [Fact]
    public void PairedCentral_Connecting_BecomesConnectedWithHandle()
    {
        var (dm, ble, _) = New();
        var d = dm.PairDevice(new Device { Name = "iPad", BleRandomAddr = "aa:01" });

        ble.SimulateConnect(d.Id.ToString(), "aa:01", handle: 5);

        Assert.Equal(DeviceState.Connected, d.State);
        Assert.Equal(5, dm.GetHandle(d.Id));
        Assert.Single(dm.GetConnectedDevices());
    }

    [Fact]
    public void UnknownCentral_WithoutAutoRegister_IsIgnored()
    {
        var (dm, ble, _) = New();

        ble.SimulateConnect("x", "unknown:addr", handle: 9);

        Assert.Empty(dm.GetPairedDevices());
    }

    [Fact]
    public void UnknownCentral_WithAutoRegister_CreatesConnectedDevice()
    {
        var (dm, ble, _) = New();
        dm.AutoRegisterUnknownCentrals = true;
        Device? registered = null;
        dm.DeviceAutoRegistered += (_, d) => registered = d;

        ble.SimulateConnect("x", "aa:99", handle: 9);

        Assert.NotNull(registered);
        Assert.Equal("aa:99", registered!.BleRandomAddr);
        Assert.Equal(DeviceState.Connected, registered.State);
        Assert.Equal(9, dm.GetHandle(registered.Id));
    }

    [Fact]
    public void Unpair_RemovesDeviceAndHandle()
    {
        var (dm, ble, _) = New();
        var d = dm.PairDevice(new Device { Name = "iPad", BleRandomAddr = "aa:01" });
        ble.SimulateConnect(d.Id.ToString(), "aa:01", 5);

        dm.UnpairDevice(d.Id);

        Assert.Empty(dm.GetPairedDevices());
        Assert.Null(dm.GetHandle(d.Id));
    }
}
