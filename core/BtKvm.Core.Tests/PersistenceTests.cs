using BtKvm.Core.Models;
using BtKvm.Core.Settings;
using Xunit;

namespace BtKvm.Core.Tests;

public class PersistenceTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public PersistenceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "btkvm-test-" + Guid.NewGuid().ToString("N"));
        _path = Path.Combine(_dir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Read_WhenNoFile_ReturnsDefaults()
    {
        var p = new Persistence(_path);

        var settings = p.Read();

        Assert.Equal(AppSettings.CurrentVersion, settings.Version);
        Assert.Empty(settings.PairedDevices);
        Assert.True(settings.HotkeyEnabled);
    }

    [Fact]
    public void Write_CreatesDirectoryAndFile()
    {
        var p = new Persistence(_path);

        p.Write(new AppSettings());

        Assert.True(File.Exists(_path));
    }

    [Fact]
    public void WriteThenRead_RoundTripsDevicesAndSwitchOrder()
    {
        var p = new Persistence(_path);
        var ipad = new Device { Name = "iPad", BleRandomAddr = "aa:01", Type = DeviceType.IPad };
        var settings = new AppSettings
        {
            PairedDevices = { ipad },
            SwitchOrder = { ipad.Id },
            BroadcastMode = true,
            EdgeDeadZone = 7,
        };

        p.Write(settings);
        var loaded = p.Read();

        var loadedDevice = Assert.Single(loaded.PairedDevices);
        Assert.Equal("iPad", loadedDevice.Name);
        Assert.Equal(DeviceType.IPad, loadedDevice.Type);
        Assert.Equal(ipad.Id, Assert.Single(loaded.SwitchOrder));
        Assert.True(loaded.BroadcastMode);
        Assert.Equal(7, loaded.EdgeDeadZone);
    }

    [Fact]
    public void Write_IsAtomic_NoLeftoverTempFile()
    {
        var p = new Persistence(_path);

        p.Write(new AppSettings());

        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void Write_OverwritesExistingConfig()
    {
        var p = new Persistence(_path);
        p.Write(new AppSettings { EdgeDeadZone = 1 });
        p.Write(new AppSettings { EdgeDeadZone = 15 });

        Assert.Equal(15, p.Read().EdgeDeadZone);
    }

    [Fact]
    public void Deserialize_OlderVersion_IsMigratedToCurrent()
    {
        // A v0 document missing newer fields should load and be bumped to current.
        const string legacy = """{ "Version": 0, "PairedDevices": [] }""";

        var settings = Persistence.Deserialize(legacy);

        Assert.Equal(AppSettings.CurrentVersion, settings.Version);
    }

    [Fact]
    public void EnumsSerializeAsStrings()
    {
        var p = new Persistence(_path);
        p.Write(new AppSettings { PairedDevices = { new Device { Type = DeviceType.Android } } });

        var json = File.ReadAllText(_path);
        Assert.Contains("Android", json);       // string, not numeric enum
        Assert.DoesNotContain("\"Type\": 3", json);
    }
}
