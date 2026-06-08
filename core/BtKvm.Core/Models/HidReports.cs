namespace BtKvm.Core.Models;

/// <summary>
/// Standard 8-byte boot-protocol-compatible keyboard input report:
/// [modifiers][reserved][key0..key5]. Keycodes are USB HID Usage IDs
/// (Usage Page 0x07). At most 6 simultaneous non-modifier keys (6KRO).
/// </summary>
public readonly struct HidKeyboardReport
{
    public const int Size = 8;
    public const int MaxKeys = 6;

    public byte Modifiers { get; }

    /// <summary>Up to 6 pressed key usage codes. Always length 6; 0x00 = empty slot.</summary>
    public IReadOnlyList<byte> Keys { get; }

    public HidKeyboardReport(byte modifiers, IReadOnlyList<byte> keys)
    {
        if (keys.Count > MaxKeys)
            throw new ArgumentException($"At most {MaxKeys} keys allowed.", nameof(keys));
        Modifiers = modifiers;
        Keys = keys;
    }

    /// <summary>A report with no keys or modifiers pressed.</summary>
    public static HidKeyboardReport Empty { get; } =
        new(0, Array.Empty<byte>());

    /// <summary>Serializes to the 8-byte wire format sent over GATT Notify.</summary>
    public byte[] ToBytes()
    {
        var buf = new byte[Size];
        buf[0] = Modifiers;
        // buf[1] reserved = 0
        for (int i = 0; i < Keys.Count && i < MaxKeys; i++)
            buf[2 + i] = Keys[i];
        return buf;
    }
}

/// <summary>Mouse button bitmask (matches HID button usage order).</summary>
[Flags]
public enum MouseButtons : byte
{
    None = 0,
    Left = 1 << 0,
    Right = 1 << 1,
    Middle = 1 << 2,
}

/// <summary>
/// 6-byte relative mouse report: [buttons][dx(int16 LE)][dy(int16 LE)][wheel(int8)].
/// dx/dy are relative movement deltas; wheel is a signed scroll delta.
/// </summary>
public readonly struct HidMouseReport
{
    public const int Size = 6;

    public MouseButtons Buttons { get; }
    public short Dx { get; }
    public short Dy { get; }
    public sbyte Wheel { get; }

    public HidMouseReport(MouseButtons buttons, short dx, short dy, sbyte wheel)
    {
        Buttons = buttons;
        Dx = dx;
        Dy = dy;
        Wheel = wheel;
    }

    /// <summary>Serializes to the 6-byte wire format sent over GATT Notify.</summary>
    public byte[] ToBytes()
    {
        var buf = new byte[Size];
        buf[0] = (byte)Buttons;
        buf[1] = (byte)(Dx & 0xFF);
        buf[2] = (byte)((Dx >> 8) & 0xFF);
        buf[3] = (byte)(Dy & 0xFF);
        buf[4] = (byte)((Dy >> 8) & 0xFF);
        buf[5] = (byte)Wheel;
        return buf;
    }
}
