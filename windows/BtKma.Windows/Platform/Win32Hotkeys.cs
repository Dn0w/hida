using System.Runtime.InteropServices;
using BtKma.Core.Hotkeys;

namespace BtKma.Windows.Platform;

/// <summary>
/// Global hotkey registration via Win32 RegisterHotKey (FUNCTION-SPEC.md §8). WM_HOTKEY
/// messages are delivered to a hidden message-only <see cref="NativeWindow"/> created on the
/// UI thread, so the owning thread must pump a message loop (Application.Run does).
/// </summary>
public sealed class Win32Hotkeys : IGlobalHotkeys, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private readonly MessageSink _sink;

    public Win32Hotkeys() => _sink = new MessageSink(OnMessage);

    public event EventHandler<int>? HotkeyPressed;

    public bool Register(int id, HotkeyModifiers modifiers, uint virtualKey)
        => RegisterHotKey(_sink.Handle, id, (uint)modifiers | MOD_NOREPEAT, virtualKey);

    public void Unregister(int id) => UnregisterHotKey(_sink.Handle, id);

    private void OnMessage(int wmId)
    {
        if (wmId != 0) HotkeyPressed?.Invoke(this, wmId);
    }

    public void Dispose() => _sink.ReleaseHandle();

    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>Hidden message-only window that receives WM_HOTKEY and forwards the hotkey id.</summary>
    private sealed class MessageSink : NativeWindow
    {
        private readonly Action<int> _onHotkey;

        public MessageSink(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams { Caption = "BtKmaHotkeys", Parent = HWND_MESSAGE });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
                _onHotkey((int)m.WParam);
            base.WndProc(ref m);
        }

        private static readonly IntPtr HWND_MESSAGE = new(-3);
    }
}
