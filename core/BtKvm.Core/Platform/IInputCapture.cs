namespace BtKvm.Core.Platform;

/// <summary>
/// Platform abstraction for capturing physical keyboard and mouse input
/// (FUNCTION-SPEC.md, IInputCapture). Implemented per-platform:
/// WH_KEYBOARD_LL / WH_MOUSE_LL (Windows), CGEvent tap (macOS).
/// Native scancodes are translated to HID usages before events are raised.
/// </summary>
public interface IInputCapture
{
    /// <summary>Installs the OS-level input hooks / event taps.</summary>
    void Start();

    /// <summary>Removes the input hooks / event taps.</summary>
    void Stop();

    event EventHandler<KeyEvent> KeyboardEvent;
    event EventHandler<MouseEvent> MouseEvent;
}
