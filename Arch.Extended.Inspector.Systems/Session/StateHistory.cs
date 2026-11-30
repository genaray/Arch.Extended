using Arch.Extended.Inspector.Monitoring;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="StateHistory"/> class
///     remembers how the game changed: the <see cref="HistorySample"/> of every refresh and the latest frames, each limited to a length.
/// </summary>
/// <remarks>
///     Not thread safe, the <see cref="InspectorSession{T}"/> only uses it on the thread that ticks it and publishes copies of the items.
/// </remarks>
internal sealed class StateHistory
{
    private readonly int _sampleLength;
    private readonly int _frameLength;
    private readonly Queue<HistorySample> _samples = new();
    private readonly Queue<FrameSample> _frames = new();
    private readonly RecentMeans _means = new();
    private GcSnapshot _previousGc = GcSnapshot.Capture();

    /// <summary>
    ///     Creates a new <see cref="StateHistory"/>. A length of zero or less still keeps the latest item, so that a misconfiguration does not hide everything.
    /// </summary>
    /// <param name="sampleLength">How many <see cref="HistorySample"/>s are kept.</param>
    /// <param name="frameLength">How many <see cref="FrameSample"/>s are kept.</param>
    public StateHistory(int sampleLength, int frameLength)
    {
        _sampleLength = sampleLength;
        _frameLength = frameLength;
    }

    /// <summary>
    ///     The kept <see cref="HistorySample"/>s, the oldest first.
    /// </summary>
    public HistorySample[] Samples => _samples.ToArray();

    /// <summary>
    ///     The kept <see cref="FrameSample"/>s, the oldest first.
    /// </summary>
    public FrameSample[] Frames => _frames.ToArray();

    /// <summary>
    ///     Adds a finished frame and drops the oldest ones beyond the length.
    /// </summary>
    /// <param name="frame">The <see cref="FrameSample"/>.</param>
    public void AddFrame(FrameSample frame)
    {
        _frames.Enqueue(frame);
        TrimToLength(_frames, _frameLength);
    }

    /// <summary>
    ///     Adds a sample of how the game looks now and drops the oldest ones beyond the length.
    /// </summary>
    /// <param name="at">When the sample is taken.</param>
    /// <param name="world">The <see cref="WorldReport"/> of this refresh.</param>
    /// <param name="trace">The <see cref="TraceReport"/> of this refresh.</param>
    /// <param name="roots">The structure of every root group.</param>
    /// <param name="timings">The <see cref="SystemTiming"/>s of all systems, which add up since the start.</param>
    public void AddSample(DateTimeOffset at, WorldReport world, TraceReport trace, IReadOnlyList<SystemNode> roots, IReadOnlyList<SystemTiming> timings)
    {
        var means = _means.Advance(timings);
        var gc = GcSnapshot.Capture();
        var leaves = roots.SelectMany(root => root.Flatten()).Where(node => node.Kind == SystemKind.System).Select(node => node.Name).Distinct().ToArray();
        var work = roots.SelectMany(root => root.Children).Sum(child => means.UpdateMs.TryGetValue(child.Name, out var mean) ? mean : 0d);

        _samples.Enqueue(new HistorySample(
            at,
            world.Snapshot.EntityCount,
            world.Snapshot.AllocatedBytes,
            world.Churn?.ChangesPerSecond ?? 0,
            work,
            trace.Analysis.Parallelism,
            leaves.ToDictionary(name => name, name => means.UpdateMs.TryGetValue(name, out var mean) ? mean : 0d),
            leaves.ToDictionary(name => name, name => means.AllocatedBytes.TryGetValue(name, out var bytes) ? bytes : 0d),
            gc.HeapBytes,
            gc.Since(_previousGc)));
        _previousGc = gc;

        TrimToLength(_samples, _sampleLength);
    }

    /// <summary>
    ///     Drops the oldest items until at most <paramref name="length"/> are left, but always keeps one so that a misconfigured length of zero still shows the latest.
    /// </summary>
    private static void TrimToLength<TItem>(Queue<TItem> queue, int length)
    {
        while (queue.Count > Math.Max(1, length))
        {
            queue.Dequeue();
        }
    }
}

/// <summary>
///     The <see cref="RecentMeans"/> class
///     works out the average update time and allocation of every system since the previous call.
///     The average since the start would hide spikes and trends, so it keeps what the systems had accumulated at the last call and uses the difference.
/// </summary>
/// <remarks>
///     The update phases of all instances with the same name count as one system.
/// </remarks>
internal sealed class RecentMeans
{
    private readonly Dictionary<string, RunTotals> _previousTotals = new(StringComparer.Ordinal);

    /// <summary>
    ///     Calculates the means over the runs since the last call.
    /// </summary>
    /// <param name="timings">The <see cref="SystemTiming"/>s, which add up since the start. Only the update phases count.</param>
    /// <returns>The <see cref="Means"/>. A system that did not run since the last call has no value.</returns>
    public Means Advance(IReadOnlyList<SystemTiming> timings)
    {
        var updateMs = new Dictionary<string, double>(StringComparer.Ordinal);
        var allocatedBytes = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var system in timings.Where(timing => timing.Phase == SystemPhase.Update).GroupBy(timing => timing.Name))
        {
            var current = new RunTotals(
                system.Sum(timing => timing.Count),
                system.Sum(timing => timing.Total.Ticks),
                system.Sum(timing => timing.Runs.Measured),
                system.Sum(timing => timing.Runs.AllocatedTotal));
            _previousTotals.TryGetValue(system.Key, out var before);
            _previousTotals[system.Key] = current;

            var runs = current.Runs - before.Runs;
            if (runs > 0)
            {
                updateMs[system.Key] = TimeSpan.FromTicks(current.Ticks - before.Ticks).TotalMilliseconds / runs;
            }

            var measured = current.Measured - before.Measured;
            if (measured > 0)
            {
                allocatedBytes[system.Key] = (double)(current.AllocatedBytes - before.AllocatedBytes) / measured;
            }
        }

        return new Means(updateMs, allocatedBytes);
    }

    /// <summary>
    ///     What the update phases of the systems of one name had accumulated at a call.
    /// </summary>
    /// <param name="Runs">How often they ran.</param>
    /// <param name="Ticks">The time of all runs.</param>
    /// <param name="Measured">How many runs were measured for allocations.</param>
    /// <param name="AllocatedBytes">The bytes allocated by the measured runs.</param>
    private readonly record struct RunTotals(long Runs, long Ticks, long Measured, long AllocatedBytes);
}

/// <summary>
///     The <see cref="Means"/> struct
///     holds the recent averages of the systems by name.
/// </summary>
/// <param name="UpdateMs">The average update time in milliseconds.</param>
/// <param name="AllocatedBytes">The average bytes allocated per update.</param>
internal readonly record struct Means(IReadOnlyDictionary<string, double> UpdateMs, IReadOnlyDictionary<string, double> AllocatedBytes);
