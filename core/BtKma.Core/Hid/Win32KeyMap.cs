using BtKma.Core.Platform;

namespace BtKma.Core.Hid;

/// <summary>
/// Pure, platform-agnostic translation from Windows Virtual-Key codes to USB HID
/// Usage IDs (Usage Page 0x07) and modifier bits. Lives in the core (not the Windows
/// project) so the mapping can be unit-tested on any OS — it references no Win32 APIs,
/// only integer key codes. The Windows input-capture layer consumes it.
/// </summary>
public static class Win32KeyMap
{
    // Virtual-Key codes for modifiers (winuser.h).
    private const int VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4, VK_RMENU = 0xA5;       // Alt
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    private static readonly Dictionary<int, KeyModifiers> Modifiers = new()
    {
        [VK_LCONTROL] = KeyModifiers.LeftCtrl,
        [VK_RCONTROL] = KeyModifiers.RightCtrl,
        [VK_LSHIFT] = KeyModifiers.LeftShift,
        [VK_RSHIFT] = KeyModifiers.RightShift,
        [VK_LMENU] = KeyModifiers.LeftAlt,
        [VK_RMENU] = KeyModifiers.RightAlt,
        [VK_LWIN] = KeyModifiers.LeftGui,
        [VK_RWIN] = KeyModifiers.RightGui,
    };

    private static readonly Dictionary<int, byte> Usages = BuildUsageTable();

    /// <summary>True if the virtual key is a modifier; returns its modifier bit.</summary>
    public static bool TryGetModifier(int virtualKey, out KeyModifiers modifier) =>
        Modifiers.TryGetValue(virtualKey, out modifier);

    /// <summary>True if the virtual key maps to a HID usage; returns the usage code.</summary>
    public static bool TryGetUsage(int virtualKey, out byte usage) =>
        Usages.TryGetValue(virtualKey, out usage);

    private static Dictionary<int, byte> BuildUsageTable()
    {
        var map = new Dictionary<int, byte>();

        // Letters: VK 'A'(0x41)..'Z'(0x5A) -> HID 0x04..0x1D
        for (int vk = 0x41; vk <= 0x5A; vk++)
            map[vk] = (byte)(0x04 + (vk - 0x41));

        // Digits 1..9: VK '1'(0x31)..'9'(0x39) -> HID 0x1E..0x26
        for (int vk = 0x31; vk <= 0x39; vk++)
            map[vk] = (byte)(0x1E + (vk - 0x31));
        map[0x30] = 0x27; // '0' -> HID 0x27

        // Function keys F1(VK 0x70)..F12(0x7B) -> HID 0x3A..0x45
        for (int i = 0; i < 12; i++)
            map[0x70 + i] = (byte)(0x3A + i);

        // Control / whitespace keys
        map[0x0D] = 0x28; // Enter / Return
        map[0x1B] = 0x29; // Escape
        map[0x08] = 0x2A; // Backspace
        map[0x09] = 0x2B; // Tab
        map[0x20] = 0x2C; // Space

        // OEM punctuation (US layout)
        map[0xBD] = 0x2D; // VK_OEM_MINUS  -
        map[0xBB] = 0x2E; // VK_OEM_PLUS   =
        map[0xDB] = 0x2F; // VK_OEM_4      [
        map[0xDD] = 0x30; // VK_OEM_6      ]
        map[0xDC] = 0x31; // VK_OEM_5      \
        map[0xBA] = 0x33; // VK_OEM_1      ;
        map[0xDE] = 0x34; // VK_OEM_7      '
        map[0xC0] = 0x35; // VK_OEM_3      `
        map[0xBC] = 0x36; // VK_OEM_COMMA  ,
        map[0xBE] = 0x37; // VK_OEM_PERIOD .
        map[0xBF] = 0x38; // VK_OEM_2      /

        // Navigation / editing
        map[0x2D] = 0x49; // Insert
        map[0x2E] = 0x4C; // Delete
        map[0x24] = 0x4A; // Home
        map[0x23] = 0x4D; // End
        map[0x21] = 0x4B; // Page Up
        map[0x22] = 0x4E; // Page Down
        map[0x27] = 0x4F; // Right Arrow
        map[0x25] = 0x50; // Left Arrow
        map[0x28] = 0x51; // Down Arrow
        map[0x26] = 0x52; // Up Arrow
        map[0x14] = 0x39; // Caps Lock

        return map;
    }
}
