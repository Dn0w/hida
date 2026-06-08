using System.Runtime.InteropServices;
using BtKma.Core.Hid;
using BtKma.Core.Platform;
// Disambiguate from System.Windows.Forms.MouseButtons (pulled in via WinForms ImplicitUsings).
using MouseButtons = BtKma.Core.Models.MouseButtons;

namespace BtKma.Windows.Platform;

/// <summary>
/// Captures physical keyboard + mouse input via global low-level hooks
/// (WH_KEYBOARD_LL / WH_MOUSE_LL) on a dedicated thread with its own message loop,
/// as required for low-level hooks to be serviced. Translates Win32 virtual keys to
/// HID usages through <see cref="Win32KeyMap"/> and raises platform-neutral events.
/// </summary>
public sealed class Win32InputCapture : IInputCapture
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int HC_ACTION = 0;

    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_QUIT = 0x0012;

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _keyboardHook, _mouseHook;

    // Keep delegates alive for the lifetime of the hooks (GC would otherwise collect them).
    private HookProc? _keyboardProc;
    private HookProc? _mouseProc;

    private KeyModifiers _modifiers;
    private MouseButtons _buttons;
    private bool _haveLastPos;
    private int _lastX, _lastY;

    public event EventHandler<KeyEvent>? KeyboardEvent;
    public event EventHandler<MouseEvent>? MouseEvent;

    public void Start()
    {
        if (_thread is not null) return;

        var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => HookThread(ready))
        {
            IsBackground = true,
            Name = "BtKma-InputHooks",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public void Stop()
    {
        if (_thread is null) return;

        // Nudge the hook thread's message loop to exit.
        PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    private void HookThread(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _keyboardProc = KeyboardHookProc;
        _mouseProc = MouseHookProc;

        IntPtr hInstance = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, hInstance, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hInstance, 0);
        ready.Set();

        // Standard message loop — required so the OS can dispatch LL hook callbacks.
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
    }

    private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION)
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            bool pressed = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool released = msg is WM_KEYUP or WM_SYSKEYUP;

            if (pressed || released)
            {
                int vk = (int)data.vkCode;
                if (Win32KeyMap.TryGetModifier(vk, out var mod))
                {
                    if (pressed) _modifiers |= mod;
                    else _modifiers &= ~mod;
                    // Emit a modifier-only event so the translator updates the modifier byte.
                    KeyboardEvent?.Invoke(this, new KeyEvent(0, pressed, _modifiers));
                }
                else if (Win32KeyMap.TryGetUsage(vk, out var usage))
                {
                    KeyboardEvent?.Invoke(this, new KeyEvent(usage, pressed, _modifiers));
                }
            }
        }
        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            switch ((int)wParam)
            {
                case WM_MOUSEMOVE:
                    if (_haveLastPos)
                    {
                        short dx = Clamp16(data.pt.x - _lastX);
                        short dy = Clamp16(data.pt.y - _lastY);
                        if (dx != 0 || dy != 0)
                            MouseEvent?.Invoke(this, Core.Platform.MouseEvent.Movement(dx, dy));
                    }
                    _lastX = data.pt.x;
                    _lastY = data.pt.y;
                    _haveLastPos = true;
                    break;

                case WM_LBUTTONDOWN: SetButton(MouseButtons.Left, true); break;
                case WM_LBUTTONUP: SetButton(MouseButtons.Left, false); break;
                case WM_RBUTTONDOWN: SetButton(MouseButtons.Right, true); break;
                case WM_RBUTTONUP: SetButton(MouseButtons.Right, false); break;
                case WM_MBUTTONDOWN: SetButton(MouseButtons.Middle, true); break;
                case WM_MBUTTONUP: SetButton(MouseButtons.Middle, false); break;

                case WM_MOUSEWHEEL:
                    // High word of mouseData is the signed wheel delta (multiples of 120).
                    short raw = (short)((data.mouseData >> 16) & 0xFFFF);
                    sbyte ticks = (sbyte)Math.Clamp(raw / 120, sbyte.MinValue, sbyte.MaxValue);
                    if (ticks != 0)
                        MouseEvent?.Invoke(this, Core.Platform.MouseEvent.WheelScroll(ticks));
                    break;
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void SetButton(MouseButtons button, bool down)
    {
        if (down) _buttons |= button;
        else _buttons &= ~button;
        MouseEvent?.Invoke(this, Core.Platform.MouseEvent.ButtonState(_buttons));
    }

    private static short Clamp16(int v) => (short)Math.Clamp(v, short.MinValue, short.MaxValue);

    // ---- P/Invoke ----

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
