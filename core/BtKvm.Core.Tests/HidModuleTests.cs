using BtKvm.Core.Hid;
using BtKvm.Core.Models;
using BtKvm.Core.Platform;
using BtKvm.Core.Tests.Fakes;
using Xunit;

namespace BtKvm.Core.Tests;

public class HidModuleTests
{
    private static (HidModule hid, FakeBleAdapter ble, FakeInputCapture input) NewModule()
    {
        var ble = new FakeBleAdapter();
        var input = new FakeInputCapture();
        var hid = new HidModule(ble, input);
        return (hid, ble, input);
    }

    [Fact]
    public void Start_RegistersReportMapAndInstallsHooks()
    {
        var (hid, ble, input) = NewModule();

        hid.Start();

        Assert.True(hid.IsStarted);
        Assert.True(ble.Started);
        Assert.True(input.Started);
        Assert.Same(HidDescriptors.CompositeKeyboardMouse, ble.RegisteredReportMap);
    }

    [Fact]
    public void NoActiveConnection_DropsReports()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();

        input.RaiseKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        Assert.Empty(ble.Sent);
    }

    [Fact]
    public void WithActiveConnection_ForwardsToThatHandle()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();
        hid.SetActiveConnection(handle: 42);

        input.RaiseKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));
        input.RaiseMouse(MouseEvent.Movement(3, 4));

        Assert.Equal(2, ble.Sent.Count);
        Assert.All(ble.Sent, s => Assert.Equal(42, s.Handle));
        Assert.Single(ble.KeyboardReports);
        Assert.Single(ble.MouseReports);
    }

    [Fact]
    public void SwitchingActiveConnection_RedirectsSubsequentReports()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();

        hid.SetActiveConnection(1);
        input.RaiseKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        hid.SetActiveConnection(2);
        input.RaiseKey(new KeyEvent(0x05, pressed: true, KeyModifiers.None));

        Assert.Equal(1, ble.Sent[0].Handle);
        Assert.Equal(2, ble.Sent[1].Handle);
    }

    [Fact]
    public void BroadcastMode_MarksReportsAsBroadcast()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();
        hid.SetBroadcastMode(true);

        input.RaiseKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        var sent = Assert.Single(ble.Sent);
        Assert.True(sent.Broadcast);
        Assert.True(ble.BroadcastMode);
    }

    [Fact]
    public void SettingActiveConnection_ResetsHeldKeys_NoStuckKeysAcrossSwitch()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();
        hid.SetActiveConnection(1);
        input.RaiseKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None)); // hold 'a'

        hid.SetActiveConnection(2);
        // Press another key on the new target; report must not still contain 'a'.
        input.RaiseKey(new KeyEvent(0x05, pressed: true, KeyModifiers.None));

        var lastKb = ble.KeyboardReports.Last().Bytes;
        Assert.DoesNotContain((byte)0x04, lastKb[2..]); // 'a' not present
        Assert.Contains((byte)0x05, lastKb[2..]);       // 'b' present
    }

    [Fact]
    public void Stop_StopsCaptureAndAdapter()
    {
        var (hid, ble, input) = NewModule();
        hid.Start();

        hid.Stop();

        Assert.False(hid.IsStarted);
        Assert.False(ble.Started);
        Assert.False(input.Started);
    }

    [Fact]
    public void CentralConnected_IsReExposed()
    {
        var (hid, ble, _) = NewModule();
        hid.Start();
        CentralConnectedEventArgs? seen = null;
        hid.CentralConnected += (_, e) => seen = e;

        ble.SimulateConnect("dev-1", "aa:bb", handle: 7);

        Assert.NotNull(seen);
        Assert.Equal(7, seen!.Handle);
    }
}
