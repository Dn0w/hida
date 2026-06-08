namespace BtKma.Core.Hid;

/// <summary>
/// Static HID report-map descriptors advertised via the Report Map characteristic (0x2A4B).
/// A single composite descriptor exposes both a keyboard (Report ID 1) and a mouse
/// (Report ID 2) collection, matching the input report layouts in
/// <see cref="Models.HidKeyboardReport"/> and <see cref="Models.HidMouseReport"/>.
/// </summary>
public static class HidDescriptors
{
    /// <summary>Report ID prefixed to keyboard reports when sent over the shared Report characteristic.</summary>
    public const byte KeyboardReportId = 1;

    /// <summary>Report ID prefixed to mouse reports when sent over the shared Report characteristic.</summary>
    public const byte MouseReportId = 2;

    /// <summary>
    /// Composite keyboard + mouse report map. Layout:
    ///   Keyboard (ID 1): 1 byte modifiers, 1 byte reserved, 6 bytes keycodes.
    ///   Mouse    (ID 2): 1 byte buttons (3 used), 2 bytes X, 2 bytes Y, 1 byte wheel.
    /// </summary>
    public static byte[] CompositeKeyboardMouse { get; } =
    [
        // ---- Keyboard collection ----
        0x05, 0x01,       // Usage Page (Generic Desktop)
        0x09, 0x06,       // Usage (Keyboard)
        0xA1, 0x01,       // Collection (Application)
        0x85, KeyboardReportId, //   Report ID (1)
        // Modifier byte
        0x05, 0x07,       //   Usage Page (Keyboard/Keypad)
        0x19, 0xE0,       //   Usage Minimum (LeftControl)
        0x29, 0xE7,       //   Usage Maximum (RightGUI)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, 0x01,       //   Logical Maximum (1)
        0x75, 0x01,       //   Report Size (1)
        0x95, 0x08,       //   Report Count (8)
        0x81, 0x02,       //   Input (Data, Var, Abs) — modifiers
        // Reserved byte
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x01,       //   Report Count (1)
        0x81, 0x01,       //   Input (Const) — reserved
        // 6 key array
        0x75, 0x08,       //   Report Size (8)
        0x95, 0x06,       //   Report Count (6)
        0x15, 0x00,       //   Logical Minimum (0)
        0x25, 0xFF,       //   Logical Maximum (255)
        0x05, 0x07,       //   Usage Page (Keyboard/Keypad)
        0x19, 0x00,       //   Usage Minimum (0)
        0x29, 0xFF,       //   Usage Maximum (255)
        0x81, 0x00,       //   Input (Data, Array) — keys
        0xC0,             // End Collection

        // ---- Mouse collection ----
        0x05, 0x01,       // Usage Page (Generic Desktop)
        0x09, 0x02,       // Usage (Mouse)
        0xA1, 0x01,       // Collection (Application)
        0x85, MouseReportId,    //   Report ID (2)
        0x09, 0x01,       //   Usage (Pointer)
        0xA1, 0x00,       //   Collection (Physical)
        // Buttons (3)
        0x05, 0x09,       //     Usage Page (Buttons)
        0x19, 0x01,       //     Usage Minimum (1)
        0x29, 0x03,       //     Usage Maximum (3)
        0x15, 0x00,       //     Logical Minimum (0)
        0x25, 0x01,       //     Logical Maximum (1)
        0x75, 0x01,       //     Report Size (1)
        0x95, 0x03,       //     Report Count (3)
        0x81, 0x02,       //     Input (Data, Var, Abs) — buttons
        // Button padding (5 bits)
        0x75, 0x05,       //     Report Size (5)
        0x95, 0x01,       //     Report Count (1)
        0x81, 0x01,       //     Input (Const) — padding
        // X, Y (16-bit relative)
        0x05, 0x01,       //     Usage Page (Generic Desktop)
        0x09, 0x30,       //     Usage (X)
        0x09, 0x31,       //     Usage (Y)
        0x16, 0x01, 0x80, //     Logical Minimum (-32767)
        0x26, 0xFF, 0x7F, //     Logical Maximum (32767)
        0x75, 0x10,       //     Report Size (16)
        0x95, 0x02,       //     Report Count (2)
        0x81, 0x06,       //     Input (Data, Var, Rel) — X, Y
        // Wheel (8-bit relative)
        0x09, 0x38,       //     Usage (Wheel)
        0x15, 0x81,       //     Logical Minimum (-127)
        0x25, 0x7F,       //     Logical Maximum (127)
        0x75, 0x08,       //     Report Size (8)
        0x95, 0x01,       //     Report Count (1)
        0x81, 0x06,       //     Input (Data, Var, Rel) — wheel
        0xC0,             //   End Collection
        0xC0,             // End Collection
    ];
}
