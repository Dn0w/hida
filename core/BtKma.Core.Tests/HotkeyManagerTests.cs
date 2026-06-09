using BtKma.Core.Hotkeys;
using Xunit;

namespace BtKma.Core.Tests;

public class HotkeyManagerTests
{
    private sealed class FakeHotkeys : IGlobalHotkeys
    {
        public HashSet<int> Registered { get; } = new();
        public HashSet<(HotkeyModifiers, uint)> Taken { get; } = new();
        public event EventHandler<int>? HotkeyPressed;

        public bool Register(int id, HotkeyModifiers m, uint vk)
        {
            if (Taken.Contains((m, vk))) return false; // simulate OS conflict
            Taken.Add((m, vk));
            Registered.Add(id);
            return true;
        }

        public void Unregister(int id) => Registered.Remove(id);
        public void Press(int id) => HotkeyPressed?.Invoke(this, id);
    }

    [Fact]
    public void Register_ThenPress_FiresAction()
    {
        var fake = new FakeHotkeys();
        var mgr = new HotkeyManager(fake);
        HotkeyAction? fired = null;
        mgr.ActionTriggered += (_, a) => fired = a;

        Assert.True(mgr.Register(HotkeyAction.SwitchNext, new KeyCombo(HotkeyModifiers.Control, 0x4E)));
        fake.Press(fake.Registered.Single());

        Assert.Equal(HotkeyAction.SwitchNext, fired);
        Assert.Single(mgr.GetRegistered());
    }

    [Fact]
    public void Register_Conflict_ReturnsFalseAndLeavesUnbound()
    {
        var fake = new FakeHotkeys();
        var mgr = new HotkeyManager(fake);
        var combo = new KeyCombo(HotkeyModifiers.Alt, 0x70);
        fake.Register(999, combo.Modifiers, combo.VirtualKey); // pre-occupy

        Assert.False(mgr.Register(HotkeyAction.ShowSettings, combo));
        Assert.Empty(mgr.GetRegistered());
    }

    [Fact]
    public void Register_ReplacesPriorBindingForSameAction()
    {
        var fake = new FakeHotkeys();
        var mgr = new HotkeyManager(fake);
        mgr.Register(HotkeyAction.SwitchNext, new KeyCombo(HotkeyModifiers.Control, 0x41));
        mgr.Register(HotkeyAction.SwitchNext, new KeyCombo(HotkeyModifiers.Control, 0x42));

        Assert.Single(mgr.GetRegistered());
        Assert.Equal(0x42u, mgr.GetRegistered()[HotkeyAction.SwitchNext].VirtualKey);
    }

    [Fact]
    public void IsAvailable_DoesNotLeaveComboRegistered()
    {
        var fake = new FakeHotkeys();
        var mgr = new HotkeyManager(fake);

        Assert.True(mgr.IsAvailable(new KeyCombo(HotkeyModifiers.Win, 0x44)));
        Assert.Empty(fake.Registered);
    }

    [Fact]
    public void UnregisterAll_ClearsEverything()
    {
        var fake = new FakeHotkeys();
        var mgr = new HotkeyManager(fake);
        mgr.Register(HotkeyAction.SwitchNext, new KeyCombo(HotkeyModifiers.Control, 0x41));
        mgr.Register(HotkeyAction.SwitchPrevious, new KeyCombo(HotkeyModifiers.Control, 0x42));

        mgr.UnregisterAll();

        Assert.Empty(mgr.GetRegistered());
        Assert.Empty(fake.Registered);
    }
}
