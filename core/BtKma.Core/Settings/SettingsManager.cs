using System.Reflection;

namespace BtKma.Core.Settings;

/// <summary>
/// Single source of truth for app configuration (FUNCTION-SPEC.md §13). Wraps
/// <see cref="Persistence"/> with an in-memory <see cref="AppSettings"/>, typed get/set by
/// property name, and a reset that preserves the paired-device list.
/// </summary>
public sealed class SettingsManager
{
    private readonly Persistence _persistence;

    public SettingsManager(Persistence? persistence = null)
    {
        _persistence = persistence ?? new Persistence();
        Current = _persistence.Read();
    }

    /// <summary>The live settings object. Mutate then call <see cref="Save"/>, or use <see cref="Set"/>.</summary>
    public AppSettings Current { get; private set; }

    public AppSettings Load()
    {
        Current = _persistence.Read();
        return Current;
    }

    public void Save() => _persistence.Write(Current);

    public void Save(AppSettings settings)
    {
        Current = settings ?? throw new ArgumentNullException(nameof(settings));
        _persistence.Write(Current);
    }

    /// <summary>Type-safe getter for a single setting by property name.</summary>
    public T? Get<T>(string key)
    {
        var prop = FindProperty(key);
        return (T?)prop.GetValue(Current);
    }

    /// <summary>Updates a single setting by property name and auto-saves.</summary>
    public void Set<T>(string key, T value)
    {
        var prop = FindProperty(key);
        prop.SetValue(Current, value);
        Save();
    }

    /// <summary>Restores all settings to defaults, preserving the paired-device list.</summary>
    public void Reset()
    {
        var keepDevices = Current.PairedDevices;
        Current = new AppSettings { PairedDevices = keepDevices };
        Save();
    }

    private static PropertyInfo FindProperty(string key)
    {
        var prop = typeof(AppSettings).GetProperty(key,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        return prop ?? throw new ArgumentException($"Unknown setting '{key}'.", nameof(key));
    }
}
