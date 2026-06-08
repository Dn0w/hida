using System.Text.Json;
using System.Text.Json.Serialization;

namespace BtKvm.Core.Settings;

/// <summary>
/// Config file management with atomic writes and schema versioning
/// (FUNCTION-SPEC.md §16). Writes to a <c>.tmp</c> sibling then renames, so a crash
/// mid-write never corrupts the live config.
/// </summary>
public sealed class Persistence
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _configPath;

    /// <param name="configPath">
    /// Full path to the config file. Defaults to the platform-appropriate location.
    /// </param>
    public Persistence(string? configPath = null)
    {
        _configPath = configPath ?? GetDefaultConfigPath();
    }

    public string ConfigPath => _configPath;

    /// <summary>
    /// Returns the platform-default config path:
    /// Windows <c>%APPDATA%\BtKvm\config.json</c>, macOS/Linux
    /// <c>~/Library/Application Support/BtKvm/config.json</c> or <c>$XDG_CONFIG_HOME</c>.
    /// </summary>
    public static string GetDefaultConfigPath()
    {
        string dir;
        if (OperatingSystem.IsWindows())
        {
            dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BtKvm");
        }
        else if (OperatingSystem.IsMacOS())
        {
            dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "BtKvm");
        }
        else
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            dir = string.IsNullOrEmpty(xdg)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "BtKvm")
                : Path.Combine(xdg, "BtKvm");
        }
        return Path.Combine(dir, "config.json");
    }

    /// <summary>Reads and deserializes config, applying migrations and defaults. Returns defaults if absent.</summary>
    public AppSettings Read()
    {
        if (!File.Exists(_configPath))
            return new AppSettings();

        var json = File.ReadAllText(_configPath);
        return Deserialize(json);
    }

    /// <summary>Writes config atomically (temp file + rename). Creates the directory if needed.</summary>
    public void Write(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = _configPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tmp, json);

        // File.Move with overwrite is atomic on the same volume on Windows and POSIX.
        File.Move(tmp, _configPath, overwrite: true);
    }

    /// <summary>Deserializes config JSON, running the migration chain if the version is outdated.</summary>
    public static AppSettings Deserialize(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                       ?? new AppSettings();

        if (settings.Version < AppSettings.CurrentVersion)
            settings = Migrate(settings);

        return settings;
    }

    /// <summary>Applies incremental schema migrations. No-op while only v1 exists.</summary>
    private static AppSettings Migrate(AppSettings settings)
    {
        // Future: switch on settings.Version and apply v1->v2, v2->v3, ... transforms.
        settings.Version = AppSettings.CurrentVersion;
        return settings;
    }
}
