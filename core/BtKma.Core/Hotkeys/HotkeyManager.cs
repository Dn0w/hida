namespace BtKma.Core.Hotkeys;

/// <summary>Global actions that can be bound to a hotkey (FUNCTION-SPEC.md §8).</summary>
public enum HotkeyAction
{
    SwitchDevice1,
    SwitchDevice2,
    SwitchDevice3,
    SwitchDevice4,
    SwitchDevice5,
    SwitchDevice6,
    SwitchDevice7,
    SwitchNext,
    SwitchPrevious,
    ToggleBroadcast,
    ToggleMic,
    ShowSettings,
    ShowOverlay,
}

/// <summary>Modifier bitmask for a hotkey combo (matches Win32 MOD_* values).</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
}

/// <summary>An immutable key combination: modifiers + a virtual key code.</summary>
public readonly record struct KeyCombo(HotkeyModifiers Modifiers, uint VirtualKey)
{
    public bool IsEmpty => VirtualKey == 0;
}

/// <summary>
/// Platform abstraction for OS-level global hotkey registration.
/// Windows: RegisterHotKey/UnregisterHotKey. macOS: Carbon RegisterEventHotKey.
/// The platform raises <see cref="HotkeyPressed"/> with the opaque id supplied at register time.
/// </summary>
public interface IGlobalHotkeys
{
    /// <summary>Registers a system-wide hotkey; returns false on conflict.</summary>
    bool Register(int id, HotkeyModifiers modifiers, uint virtualKey);

    /// <summary>Removes a previously registered hotkey.</summary>
    void Unregister(int id);

    /// <summary>Fired (id) when a registered hotkey is pressed.</summary>
    event EventHandler<int> HotkeyPressed;
}

/// <summary>
/// Maps <see cref="HotkeyAction"/>s to key combos and surfaces presses as semantic events
/// (FUNCTION-SPEC.md §8). All OS specifics live behind <see cref="IGlobalHotkeys"/>.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly IGlobalHotkeys _platform;
    private readonly Dictionary<HotkeyAction, KeyCombo> _bindings = new();
    private readonly Dictionary<int, HotkeyAction> _idToAction = new();
    private readonly Dictionary<HotkeyAction, int> _actionToId = new();
    private int _nextId = 1;

    public HotkeyManager(IGlobalHotkeys platform)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _platform.HotkeyPressed += OnHotkeyPressed;
    }

    /// <summary>Fired when a bound action's hotkey is pressed.</summary>
    public event EventHandler<HotkeyAction>? ActionTriggered;

    /// <summary>
    /// Registers a system-wide hotkey for an action. Replaces any existing binding for the
    /// action. Returns false (and leaves the action unbound) if the OS rejects the combo.
    /// </summary>
    public bool Register(HotkeyAction action, KeyCombo combo)
    {
        if (combo.IsEmpty) throw new ArgumentException("Combo must specify a key.", nameof(combo));

        Unregister(action); // replace any prior binding

        int id = _nextId++;
        if (!_platform.Register(id, combo.Modifiers, combo.VirtualKey))
            return false;

        _bindings[action] = combo;
        _idToAction[id] = action;
        _actionToId[action] = id;
        return true;
    }

    /// <summary>Removes the hotkey bound to an action, if any.</summary>
    public void Unregister(HotkeyAction action)
    {
        if (!_actionToId.TryGetValue(action, out var id)) return;
        _platform.Unregister(id);
        _actionToId.Remove(action);
        _idToAction.Remove(id);
        _bindings.Remove(action);
    }

    /// <summary>Removes all hotkeys (e.g. on quit).</summary>
    public void UnregisterAll()
    {
        foreach (var id in _idToAction.Keys.ToList())
            _platform.Unregister(id);
        _idToAction.Clear();
        _actionToId.Clear();
        _bindings.Clear();
    }

    /// <summary>Current action → combo bindings.</summary>
    public IReadOnlyDictionary<HotkeyAction, KeyCombo> GetRegistered() => _bindings;

    /// <summary>
    /// Tests whether a combo can be registered without conflict, without leaving it bound.
    /// </summary>
    public bool IsAvailable(KeyCombo combo)
    {
        if (combo.IsEmpty) return false;
        int id = _nextId++;
        if (!_platform.Register(id, combo.Modifiers, combo.VirtualKey))
            return false;
        _platform.Unregister(id);
        return true;
    }

    private void OnHotkeyPressed(object? sender, int id)
    {
        if (_idToAction.TryGetValue(id, out var action))
            ActionTriggered?.Invoke(this, action);
    }

    public void Dispose()
    {
        _platform.HotkeyPressed -= OnHotkeyPressed;
        UnregisterAll();
    }
}
