using System.Diagnostics;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemSpike"/> record
///     is one run of a system that took far longer than its usual runs, with what may explain it.
/// </summary>
/// <param name="Timestamp">When the run ended, in <see cref="Stopwatch"/> ticks, the clock of the execution trace.</param>
/// <param name="At">When the run ended.</param>
/// <param name="Name">The name of the system, see <see cref="SystemNames"/>.</param>
/// <param name="Phase">The <see cref="SystemPhase"/>.</param>
/// <param name="Duration">How long the run took.</param>
/// <param name="Typical">How long runs of the system take usually, the median.</param>
/// <param name="Measurement">What the run allocated and whether the garbage collector ran meanwhile, <c>null</c> if that is not known.</param>
/// <param name="ThreadId">The managed id of the thread that ran the system.</param>
public sealed record SystemSpike(
    long Timestamp,
    DateTimeOffset At,
    string Name,
    SystemPhase Phase,
    TimeSpan Duration,
    TimeSpan Typical,
    RunMeasurement? Measurement,
    int ThreadId)
{
    /// <summary>
    ///     How many times longer than usual the run took.
    /// </summary>
    public double Factor => Typical > TimeSpan.Zero ? Duration.TotalMilliseconds / Typical.TotalMilliseconds : 0;
}

/// <summary>
///     The <see cref="SpikeLog"/> class
///     remembers the latest <see cref="SystemSpike"/>s. Spikes are rare, so a lock is cheap enough.
/// </summary>
public sealed class SpikeLog
{
    private readonly object _lock = new();
    private readonly SystemSpike[] _ring;

    private int _next;
    private int _count;

    /// <summary>
    ///     Creates a new <see cref="SpikeLog"/>.
    /// </summary>
    /// <param name="capacity">How many spikes are remembered.</param>
    public SpikeLog(int capacity)
    {
        _ring = new SystemSpike[Math.Max(1, capacity)];
    }

    /// <summary>
    ///     Remembers a spike, the oldest one is forgotten if the log is full.
    /// </summary>
    /// <param name="spike">The <see cref="SystemSpike"/>.</param>
    public void Add(SystemSpike spike)
    {
        lock (_lock)
        {
            _ring[_next] = spike;
            _next = (_next + 1) % _ring.Length;
            _count = Math.Min(_count + 1, _ring.Length);
        }
    }

    /// <summary>
    ///     The remembered spikes, the latest first.
    /// </summary>
    public IReadOnlyList<SystemSpike> Capture()
    {
        lock (_lock)
        {
            var spikes = new SystemSpike[_count];
            for (var index = 0; index < _count; index++)
            {
                spikes[index] = _ring[(_next - 1 - index + _ring.Length) % _ring.Length];
            }

            return spikes;
        }
    }

    /// <summary>
    ///     Forgets all spikes.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ring, 0, _ring.Length);
            _next = 0;
            _count = 0;
        }
    }
}
