namespace BtKvm.Core.Platform;

/// <summary>Keyboard modifier bitmask, matching the HID report modifier byte (Usage Page 0x07).</summary>
[Flags]
public enum KeyModifiers : byte
{
    None = 0,
    LeftCtrl = 1 << 0,
    LeftShift = 1 << 1,
    LeftAlt = 1 << 2,
    LeftGui = 1 << 3,
    RightCtrl = 1 << 4,
    RightShift = 1 << 5,
    RightAlt = 1 << 6,
    RightGui = 1 << 7,
}

/// <summary>
/// A platform-neutral keyboard event emitted by IInputCapture.
/// Platform layers translate native scancodes to USB HID Usage IDs (page 0x07)
/// before raising this, so the core never sees OS-specific codes.
/// </summary>
public readonly struct KeyEvent
{
    /// <summary>USB HID Usage ID (Usage Page 0x07). 0 for modifier-only changes.</summary>
    public byte Usage { get; }

    /// <summary>True on key-down, false on key-up.</summary>
    public bool Pressed { get; }

    /// <summary>Current state of all modifier keys at the time of the event.</summary>
    public KeyModifiers Modifiers { get; }

    public KeyEvent(byte usage, bool pressed, KeyModifiers modifiers)
    {
        Usage = usage;
        Pressed = pressed;
        Modifiers = modifiers;
    }
}

/// <summary>Kind of mouse event.</summary>
public enum MouseEventKind
{
    Move,
    Button,
    Wheel,
}

/// <summary>A platform-neutral mouse event emitted by IInputCapture.</summary>
public readonly struct MouseEvent
{
    public MouseEventKind Kind { get; }

    /// <summary>Relative X movement (Move events).</summary>
    public short Dx { get; }

    /// <summary>Relative Y movement (Move events).</summary>
    public short Dy { get; }

    /// <summary>Signed wheel delta (Wheel events).</summary>
    public sbyte Wheel { get; }

    /// <summary>Full button state after this event (Button events).</summary>
    public Models.MouseButtons Buttons { get; }

    public MouseEvent(MouseEventKind kind, short dx, short dy, sbyte wheel, Models.MouseButtons buttons)
    {
        Kind = kind;
        Dx = dx;
        Dy = dy;
        Wheel = wheel;
        Buttons = buttons;
    }

    public static MouseEvent Movement(short dx, short dy) =>
        new(MouseEventKind.Move, dx, dy, 0, Models.MouseButtons.None);

    public static MouseEvent ButtonState(Models.MouseButtons buttons) =>
        new(MouseEventKind.Button, 0, 0, 0, buttons);

    public static MouseEvent WheelScroll(sbyte delta) =>
        new(MouseEventKind.Wheel, 0, 0, delta, Models.MouseButtons.None);
}
