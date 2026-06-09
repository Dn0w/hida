using BtKma.Core.Devices;
using BtKma.Core.Settings;
using Xunit;

namespace BtKma.Core.Tests;

public class ConnectionPriorityManagerTests
{
    [Fact]
    public void OverCapacity_EvictsLowestPriority()
    {
        var m = new ConnectionPriorityManager();
        m.Init(2);
        m.SetEvictionPolicy(EvictionPolicy.LowestPriority);
        var hi = Guid.NewGuid(); var mid = Guid.NewGuid(); var lo = Guid.NewGuid();
        m.Register(hi, 1); m.Register(mid, 2); m.Register(lo, 3);
        m.MarkConnected(hi); m.MarkConnected(mid); m.MarkConnected(lo);

        var plan = m.Evaluate();

        Assert.Contains(lo, plan.ToEvict);
        Assert.Single(plan.ToEvict);
    }

    [Fact]
    public void FreeSlots_ConnectHighestPriorityWaiting()
    {
        var m = new ConnectionPriorityManager();
        m.Init(2);
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        m.Register(a, 1); m.Register(b, 2); m.Register(c, 3); // none connected

        var plan = m.Evaluate();

        Assert.Equal(2, plan.ToConnect.Count);
        Assert.Contains(a, plan.ToConnect);
        Assert.Contains(b, plan.ToConnect);
        Assert.DoesNotContain(c, plan.ToConnect);
    }

    [Fact]
    public void ManualPolicy_NeverEvicts()
    {
        var m = new ConnectionPriorityManager();
        m.Init(1);
        m.SetEvictionPolicy(EvictionPolicy.Manual);
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        m.Register(a, 1); m.Register(b, 2);
        m.MarkConnected(a); m.MarkConnected(b);

        Assert.Empty(m.Evaluate().ToEvict);
    }

    [Fact]
    public void Lru_EvictsLeastRecentlyUsed()
    {
        long now = 0;
        var m = new ConnectionPriorityManager(() => now);
        m.Init(1);
        m.SetEvictionPolicy(EvictionPolicy.LeastRecentlyUsed);
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        m.Register(a, 1); m.Register(b, 1);
        now = 10; m.MarkConnected(a);
        now = 20; m.MarkConnected(b);
        now = 30; m.Touch(b); // b used more recently

        Assert.Contains(a, m.Evaluate().ToEvict);
    }
}

public class SettingsManagerTests : IDisposable
{
    private readonly string _path;

    public SettingsManagerTests()
    {
        _path = Path.Combine(Path.GetTempPath(), "btkma-sm-" + Guid.NewGuid().ToString("N"), "config.json");
    }

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void SetThenGet_RoundTripsAndPersists()
    {
        var sm = new SettingsManager(new Persistence(_path));
        sm.Set("MasterVolume", 0.42f);

        Assert.Equal(0.42f, sm.Get<float>("MasterVolume"));
        // New instance reads from disk.
        Assert.Equal(0.42f, new SettingsManager(new Persistence(_path)).Get<float>("MasterVolume"));
    }

    [Fact]
    public void Get_UnknownKey_Throws()
    {
        var sm = new SettingsManager(new Persistence(_path));
        Assert.Throws<ArgumentException>(() => sm.Get<int>("NopeNotAKey"));
    }

    [Fact]
    public void Reset_RestoresDefaultsButKeepsPairedDevices()
    {
        var sm = new SettingsManager(new Persistence(_path));
        sm.Current.PairedDevices.Add(new Models.Device { Name = "iPad" });
        sm.Set("MicGain", 1.8f);

        sm.Reset();

        Assert.Equal(1.0f, sm.Current.MicGain);          // back to default
        Assert.Single(sm.Current.PairedDevices);          // devices preserved
    }
}
