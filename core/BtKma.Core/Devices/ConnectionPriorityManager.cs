namespace BtKma.Core.Devices;

/// <summary>Policy for choosing which device loses its slot when capacity is exceeded.</summary>
public enum EvictionPolicy
{
    LeastRecentlyUsed,
    LowestPriority,
    Manual,
}

/// <summary>A computed plan of connection changes to bring slots in line with priorities.</summary>
public sealed record SlotPlan(IReadOnlyList<Guid> ToConnect, IReadOnlyList<Guid> ToEvict)
{
    public static readonly SlotPlan Empty = new(Array.Empty<Guid>(), Array.Empty<Guid>());
    public bool IsNoOp => ToConnect.Count == 0 && ToEvict.Count == 0;
}

/// <summary>
/// Decides which paired devices hold the limited radio connection slots (FUNCTION-SPEC.md §11).
/// Pure/deterministic: callers feed device priority + connection/usage state and ask for a plan.
/// </summary>
public sealed class ConnectionPriorityManager
{
    private sealed class Entry
    {
        public int Priority;        // lower = higher priority
        public bool Connected;
        public bool WantsConnection = true;
        public long LastUsedMs;
    }

    private readonly Dictionary<Guid, Entry> _devices = new();
    private readonly Func<long> _nowMs;
    private int _maxSlots = 7;

    public ConnectionPriorityManager(Func<long>? nowMs = null) =>
        _nowMs = nowMs ?? (() => Environment.TickCount64);

    public EvictionPolicy Policy { get; private set; } = EvictionPolicy.LeastRecentlyUsed;

    /// <summary>Fired after <see cref="Evaluate"/> when a slot opens up (eviction or disconnect).</summary>
    public event EventHandler? SlotAvailable;

    public void Init(int maxSlots) => _maxSlots = Math.Max(1, maxSlots);
    public void SetEvictionPolicy(EvictionPolicy policy) => Policy = policy;

    public void Register(Guid deviceId, int priority, bool wantsConnection = true)
    {
        var e = Get(deviceId);
        e.Priority = priority;
        e.WantsConnection = wantsConnection;
    }

    public void Remove(Guid deviceId) => _devices.Remove(deviceId);

    public void SetPriority(Guid deviceId, int priority) => Get(deviceId).Priority = priority;

    public void MarkConnected(Guid deviceId)
    {
        var e = Get(deviceId);
        e.Connected = true;
        e.LastUsedMs = _nowMs();
    }

    public void MarkDisconnected(Guid deviceId)
    {
        if (_devices.TryGetValue(deviceId, out var e)) e.Connected = false;
    }

    /// <summary>Updates last-used time (drives LRU eviction).</summary>
    public void Touch(Guid deviceId)
    {
        if (_devices.TryGetValue(deviceId, out var e)) e.LastUsedMs = _nowMs();
    }

    public IReadOnlyList<Guid> GetActiveSlots() =>
        _devices.Where(kv => kv.Value.Connected).Select(kv => kv.Key).ToList();

    /// <summary>
    /// Computes the connect/evict actions needed so the highest-priority devices occupy the
    /// available slots. With <see cref="EvictionPolicy.Manual"/>, never auto-evicts.
    /// </summary>
    public SlotPlan Evaluate()
    {
        var connected = _devices.Where(kv => kv.Value.Connected)
                                .Select(kv => kv.Key).ToList();
        var toEvict = new List<Guid>();

        // 1) Over capacity → evict, unless Manual.
        if (Policy != EvictionPolicy.Manual && connected.Count > _maxSlots)
        {
            int overflow = connected.Count - _maxSlots;
            foreach (var id in OrderForEviction(connected).Take(overflow))
                toEvict.Add(id);
        }

        // 2) Fill remaining slots with highest-priority waiting devices.
        var remainingConnected = connected.Except(toEvict).ToHashSet();
        int free = _maxSlots - remainingConnected.Count;
        var waiting = _devices
            .Where(kv => kv.Value.WantsConnection && !kv.Value.Connected)
            .OrderBy(kv => kv.Value.Priority)
            .ThenByDescending(kv => kv.Value.LastUsedMs)
            .Select(kv => kv.Key);

        var toConnect = waiting.Take(Math.Max(0, free)).ToList();

        // 3) Priority preemption: a waiting higher-priority device can bump a connected
        //    lower-priority one (LowestPriority policy only — LRU/Manual don't preempt).
        if (Policy == EvictionPolicy.LowestPriority && free <= 0)
        {
            var stillWaiting = _devices
                .Where(kv => kv.Value.WantsConnection && !kv.Value.Connected && !toConnect.Contains(kv.Key))
                .OrderBy(kv => kv.Value.Priority).ToList();
            var connectedByWorst = remainingConnected
                .Select(id => (id, prio: _devices[id].Priority))
                .OrderByDescending(t => t.prio).ToList();

            foreach (var w in stillWaiting)
            {
                if (connectedByWorst.Count == 0) break;
                var worst = connectedByWorst[0];
                if (w.Value.Priority < worst.prio) // strictly higher priority
                {
                    toEvict.Add(worst.id);
                    toConnect.Add(w.Key);
                    connectedByWorst.RemoveAt(0);
                }
            }
        }

        var plan = new SlotPlan(toConnect, toEvict);
        if (toEvict.Count > 0) SlotAvailable?.Invoke(this, EventArgs.Empty);
        return plan;
    }

    private IEnumerable<Guid> OrderForEviction(IEnumerable<Guid> connected) =>
        Policy == EvictionPolicy.LowestPriority
            ? connected.OrderByDescending(id => _devices[id].Priority)
                       .ThenBy(id => _devices[id].LastUsedMs)
            : connected.OrderBy(id => _devices[id].LastUsedMs); // LRU

    private Entry Get(Guid id)
    {
        if (!_devices.TryGetValue(id, out var e))
            _devices[id] = e = new Entry { LastUsedMs = _nowMs() };
        return e;
    }
}
