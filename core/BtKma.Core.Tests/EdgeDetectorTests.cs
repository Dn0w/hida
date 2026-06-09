using BtKma.Core.Models;
using BtKma.Core.Switching;
using Xunit;

namespace BtKma.Core.Tests;

public class EdgeDetectorTests
{
    private sealed class FakeCursor : ICursorMonitor
    {
        public List<MonitorInfo> Monitors { get; } = new();
        public event EventHandler<(int X, int Y)>? CursorMoved;
        public void Start() { }
        public void Stop() { }
        public IReadOnlyList<MonitorInfo> GetMonitors() => Monitors;
        public void Move(int x, int y) => CursorMoved?.Invoke(this, (x, y));
    }

    private static FakeCursor SingleMonitor() =>
        new() { Monitors = { new MonitorInfo("primary", 0, 0, 1920, 1080, true) } };

    [Fact]
    public void CursorAtMappedEdge_TriggersWithDevice()
    {
        var cur = SingleMonitor();
        var det = new EdgeDetector(cur, () => 0);
        var device = Guid.NewGuid();
        det.SetEdgeMapping(ScreenEdge.Left, device);
        det.SetDeadZone(2);

        EdgeTriggeredEventArgs? evt = null;
        det.EdgeTriggered += (_, e) => evt = e;
        det.Process(0, 540, 0);

        Assert.NotNull(evt);
        Assert.Equal(ScreenEdge.Left, evt!.Edge);
        Assert.Equal(device, evt.DeviceId);
    }

    [Fact]
    public void UnmappedEdge_DoesNotTrigger()
    {
        var cur = SingleMonitor();
        var det = new EdgeDetector(cur, () => 0);
        det.SetEdgeMapping(ScreenEdge.Left, Guid.NewGuid());

        EdgeTriggeredEventArgs? evt = null;
        det.EdgeTriggered += (_, e) => evt = e;
        det.Process(1919, 540, 0); // right edge, unmapped

        Assert.Null(evt);
    }

    [Fact]
    public void DwellTime_SuppressesUntilElapsed()
    {
        var cur = SingleMonitor();
        long now = 0;
        var det = new EdgeDetector(cur, () => now);
        det.SetEdgeMapping(ScreenEdge.Right, Guid.NewGuid());
        det.SetDwellTime(200);

        int count = 0;
        det.EdgeTriggered += (_, _) => count++;

        det.Process(1919, 540, now = 0);    // enter zone, dwell not met
        Assert.Equal(0, count);
        det.Process(1919, 541, now = 100);  // still dwelling
        Assert.Equal(0, count);
        det.Process(1919, 542, now = 250);  // dwell met
        Assert.Equal(1, count);
    }

    [Fact]
    public void Debounce_OnlyFiresOncePerEntry()
    {
        var cur = SingleMonitor();
        var det = new EdgeDetector(cur, () => 0);
        det.SetEdgeMapping(ScreenEdge.Left, Guid.NewGuid());

        int count = 0;
        det.EdgeTriggered += (_, _) => count++;

        det.Process(0, 540, 0);
        det.Process(1, 540, 0); // still in zone
        det.Process(0, 540, 0);
        Assert.Equal(1, count);

        det.Process(500, 540, 0); // leave zone
        det.Process(0, 540, 0);   // re-enter
        Assert.Equal(2, count);
    }

    [Fact]
    public void PrimaryOnlyMode_IgnoresSecondaryMonitor()
    {
        var cur = new FakeCursor
        {
            Monitors =
            {
                new MonitorInfo("primary", 0, 0, 1920, 1080, true),
                new MonitorInfo("second", 1920, 0, 1920, 1080, false),
            },
        };
        var det = new EdgeDetector(cur, () => 0);
        det.SetMultiMonitorMode(MultiMonitorMode.PrimaryOnly);
        det.SetEdgeMapping(ScreenEdge.Right, Guid.NewGuid());

        int count = 0;
        det.EdgeTriggered += (_, _) => count++;
        det.Process(3839, 540, 0); // right edge of secondary

        Assert.Equal(0, count);
    }

    [Fact]
    public void SharedEdgeBetweenMonitors_DoesNotTrigger()
    {
        var cur = new FakeCursor
        {
            Monitors =
            {
                new MonitorInfo("a", 0, 0, 1920, 1080, true),
                new MonitorInfo("b", 1920, 0, 1920, 1080, false),
            },
        };
        var det = new EdgeDetector(cur, () => 0);
        det.SetMultiMonitorMode(MultiMonitorMode.AllMonitors);
        det.SetEdgeMapping(ScreenEdge.Right, Guid.NewGuid());

        int count = 0;
        det.EdgeTriggered += (_, _) => count++;
        det.Process(1919, 540, 0); // right edge of A, but B is flush against it

        Assert.Equal(0, count);
    }
}
