using BtKvm.Core.Hid;
using BtKvm.Core.Models;
using BtKvm.Core.Platform;
using Xunit;

namespace BtKvm.Core.Tests;

public class InputTranslatorTests
{
    [Fact]
    public void KeyDown_ProducesEightByteReportWithUsageInFirstSlot()
    {
        var t = new InputTranslator();
        const byte usageA = 0x04; // HID usage for 'a'

        var report = t.ApplyKey(new KeyEvent(usageA, pressed: true, KeyModifiers.None));

        Assert.NotNull(report);
        var bytes = report!.Value.ToBytes();
        Assert.Equal(HidKeyboardReport.Size, bytes.Length);
        Assert.Equal(0, bytes[0]);        // no modifiers
        Assert.Equal(0, bytes[1]);        // reserved
        Assert.Equal(usageA, bytes[2]);   // first key slot
    }

    [Fact]
    public void Modifiers_AreEncodedInFirstByte()
    {
        var t = new InputTranslator();
        var mods = KeyModifiers.LeftCtrl | KeyModifiers.LeftShift;

        var report = t.ApplyKey(new KeyEvent(0x06 /*c*/, pressed: true, mods));

        Assert.NotNull(report);
        Assert.Equal((byte)mods, report!.Value.ToBytes()[0]);
    }

    [Fact]
    public void KeyUp_RemovesKeyFromReport()
    {
        var t = new InputTranslator();
        t.ApplyKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        var report = t.ApplyKey(new KeyEvent(0x04, pressed: false, KeyModifiers.None));

        Assert.NotNull(report);
        Assert.All(report!.Value.Keys, k => Assert.Equal(0, k));
        Assert.DoesNotContain(report.Value.Keys, k => k != 0);
    }

    [Fact]
    public void RepeatedKeyDown_WithNoChange_ReturnsNull()
    {
        var t = new InputTranslator();
        t.ApplyKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        var second = t.ApplyKey(new KeyEvent(0x04, pressed: true, KeyModifiers.None));

        Assert.Null(second);
    }

    [Fact]
    public void SixthKey_FitsButSeventhIsDropped()
    {
        var t = new InputTranslator();
        for (byte u = 0x04; u < 0x04 + 6; u++)
            t.ApplyKey(new KeyEvent(u, pressed: true, KeyModifiers.None));

        var overflow = t.ApplyKey(new KeyEvent(0x20, pressed: true, KeyModifiers.None));

        // No state change -> null, and the held set is still the first six.
        Assert.Null(overflow);
        Assert.Equal(6, t.BuildKeyboardReport().Keys.Count(k => k != 0));
    }

    [Fact]
    public void MouseMove_EncodesSignedDeltasLittleEndian()
    {
        var t = new InputTranslator();

        var report = t.ApplyMouse(MouseEvent.Movement(dx: -1, dy: 300));
        var bytes = report.ToBytes();

        Assert.Equal(HidMouseReport.Size, bytes.Length);
        Assert.Equal(0xFF, bytes[1]); // -1 low byte
        Assert.Equal(0xFF, bytes[2]); // -1 high byte
        Assert.Equal(300 & 0xFF, bytes[3]);
        Assert.Equal((300 >> 8) & 0xFF, bytes[4]);
    }

    [Fact]
    public void MouseButtons_PersistAcrossSubsequentMove()
    {
        var t = new InputTranslator();
        t.ApplyMouse(MouseEvent.ButtonState(MouseButtons.Left));

        var moveWhileHeld = t.ApplyMouse(MouseEvent.Movement(5, 5));

        Assert.Equal(MouseButtons.Left, moveWhileHeld.Buttons);
    }

    [Fact]
    public void Reset_ClearsHeldKeysAndButtons()
    {
        var t = new InputTranslator();
        t.ApplyKey(new KeyEvent(0x04, pressed: true, KeyModifiers.LeftCtrl));
        t.ApplyMouse(MouseEvent.ButtonState(MouseButtons.Right));

        t.Reset();

        var kb = t.BuildKeyboardReport();
        Assert.Equal(0, kb.Modifiers);
        Assert.DoesNotContain(kb.Keys, k => k != 0);
        Assert.Equal(MouseButtons.None, t.ApplyMouse(MouseEvent.Movement(1, 1)).Buttons);
    }
}
