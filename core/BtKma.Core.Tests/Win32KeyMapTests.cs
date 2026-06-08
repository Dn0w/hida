using BtKma.Core.Hid;
using BtKma.Core.Platform;
using Xunit;

namespace BtKma.Core.Tests;

public class Win32KeyMapTests
{
    [Theory]
    [InlineData(0x41, 0x04)] // A
    [InlineData(0x5A, 0x1D)] // Z
    [InlineData(0x31, 0x1E)] // 1
    [InlineData(0x39, 0x26)] // 9
    [InlineData(0x30, 0x27)] // 0
    [InlineData(0x0D, 0x28)] // Enter
    [InlineData(0x1B, 0x29)] // Escape
    [InlineData(0x20, 0x2C)] // Space
    [InlineData(0x70, 0x3A)] // F1
    [InlineData(0x7B, 0x45)] // F12
    [InlineData(0x27, 0x4F)] // Right arrow
    [InlineData(0x26, 0x52)] // Up arrow
    public void TryGetUsage_MapsKnownKeys(int vk, byte expectedUsage)
    {
        Assert.True(Win32KeyMap.TryGetUsage(vk, out var usage));
        Assert.Equal(expectedUsage, usage);
    }

    [Fact]
    public void TryGetUsage_UnknownKey_ReturnsFalse()
    {
        Assert.False(Win32KeyMap.TryGetUsage(0xFF, out _));
    }

    [Fact]
    public void Letters_AreContiguousAndComplete()
    {
        for (int vk = 0x41; vk <= 0x5A; vk++)
        {
            Assert.True(Win32KeyMap.TryGetUsage(vk, out var usage));
            Assert.Equal((byte)(0x04 + (vk - 0x41)), usage);
        }
    }

    [Theory]
    [InlineData(0xA2, KeyModifiers.LeftCtrl)]
    [InlineData(0xA3, KeyModifiers.RightCtrl)]
    [InlineData(0xA0, KeyModifiers.LeftShift)]
    [InlineData(0xA1, KeyModifiers.RightShift)]
    [InlineData(0xA4, KeyModifiers.LeftAlt)]
    [InlineData(0xA5, KeyModifiers.RightAlt)]
    [InlineData(0x5B, KeyModifiers.LeftGui)]
    [InlineData(0x5C, KeyModifiers.RightGui)]
    public void TryGetModifier_MapsModifierKeys(int vk, KeyModifiers expected)
    {
        Assert.True(Win32KeyMap.TryGetModifier(vk, out var mod));
        Assert.Equal(expected, mod);
    }

    [Fact]
    public void ModifierKeys_AreNotAlsoUsageKeys()
    {
        // A modifier VK must not also produce a key-array usage, or it'd be double-counted.
        foreach (var vk in new[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
            Assert.False(Win32KeyMap.TryGetUsage(vk, out _));
    }

    [Fact]
    public void NoDuplicateUsages_AcrossMappedKeys()
    {
        var seen = new HashSet<byte>();
        for (int vk = 0; vk <= 0xFF; vk++)
        {
            if (Win32KeyMap.TryGetUsage(vk, out var usage))
                Assert.True(seen.Add(usage), $"Duplicate HID usage 0x{usage:X2} for VK 0x{vk:X2}");
        }
    }
}
