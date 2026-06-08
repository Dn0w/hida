using BtKma.Core.Models;
using BtKma.Core.Platform;

namespace BtKma.Core.Hid;

/// <summary>
/// Converts the stream of platform-neutral <see cref="KeyEvent"/> / <see cref="MouseEvent"/>
/// values into HID reports. Keyboard state is stateful (tracks currently-held keys to build
/// the 6-key array); mouse events map directly to relative reports.
/// Not thread-safe — drive it from a single input thread.
/// </summary>
public sealed class InputTranslator
{
    // Held non-modifier key usages, in press order, capped at MaxKeys (6KRO).
    private readonly List<byte> _pressedKeys = new(HidKeyboardReport.MaxKeys);
    private KeyModifiers _modifiers;
    private MouseButtons _mouseButtons;

    /// <summary>
    /// Applies a keyboard event and returns the resulting full keyboard report.
    /// Returns null when the event causes no change (e.g. key already at rollover limit,
    /// or a repeat of an already-held key with unchanged modifiers).
    /// </summary>
    public HidKeyboardReport? ApplyKey(KeyEvent ev)
    {
        bool changed = false;

        if (ev.Modifiers != _modifiers)
        {
            _modifiers = ev.Modifiers;
            changed = true;
        }

        if (ev.Usage != 0)
        {
            if (ev.Pressed)
            {
                if (!_pressedKeys.Contains(ev.Usage))
                {
                    if (_pressedKeys.Count >= HidKeyboardReport.MaxKeys)
                    {
                        // Rollover overflow: per HID spec the array should report ErrorRollOver
                        // for all slots. We keep it simple and ignore extra keys.
                        return changed ? BuildKeyboardReport() : null;
                    }
                    _pressedKeys.Add(ev.Usage);
                    changed = true;
                }
            }
            else
            {
                changed |= _pressedKeys.Remove(ev.Usage);
            }
        }

        return changed ? BuildKeyboardReport() : null;
    }

    /// <summary>Current keyboard report reflecting all held keys and modifiers.</summary>
    public HidKeyboardReport BuildKeyboardReport() =>
        new((byte)_modifiers, _pressedKeys.ToArray());

    /// <summary>
    /// Applies a mouse event and returns the resulting mouse report.
    /// Button state is retained across events so movement reports carry held buttons.
    /// </summary>
    public HidMouseReport ApplyMouse(MouseEvent ev)
    {
        switch (ev.Kind)
        {
            case MouseEventKind.Button:
                _mouseButtons = ev.Buttons;
                return new HidMouseReport(_mouseButtons, 0, 0, 0);
            case MouseEventKind.Move:
                return new HidMouseReport(_mouseButtons, ev.Dx, ev.Dy, 0);
            case MouseEventKind.Wheel:
                return new HidMouseReport(_mouseButtons, 0, 0, ev.Wheel);
            default:
                throw new ArgumentOutOfRangeException(nameof(ev), ev.Kind, "Unknown mouse event kind.");
        }
    }

    /// <summary>Clears all held keys/buttons/modifiers (e.g. on device switch to avoid stuck keys).</summary>
    public void Reset()
    {
        _pressedKeys.Clear();
        _modifiers = KeyModifiers.None;
        _mouseButtons = MouseButtons.None;
    }
}
