using BtKma.Core.Platform;

namespace BtKma.Core.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IInputCapture"/> for tests. Lets a test inject keyboard/mouse
/// events as if they came from the OS hooks.
/// </summary>
public sealed class FakeInputCapture : IInputCapture
{
    public bool Started { get; private set; }

    public event EventHandler<KeyEvent>? KeyboardEvent;
    public event EventHandler<MouseEvent>? MouseEvent;

    public void Start() => Started = true;
    public void Stop() => Started = false;

    public void RaiseKey(KeyEvent ev) => KeyboardEvent?.Invoke(this, ev);
    public void RaiseMouse(MouseEvent ev) => MouseEvent?.Invoke(this, ev);
}
