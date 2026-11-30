using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Statistics;
using Arch.Extended.Inspector.Tracing;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemProfiler{T}"/> class
///     is an <see cref="ISystemObserver{T}"/> which learns how long each system takes, on which thread and processor it ran,
///     and publishes it as profile, trace and metric.
/// </summary>
/// <remarks>
///     <para>
///         Set it as <see cref="Group{T}.Observer"/> or use <see cref="Attach"/>. A <see cref="Group{T}"/> only measures if it has an observer.
///         A <see cref="ParallelGroup{T}"/> reports from several threads, the profiler is thread-safe.
///     </para>
///     <para>
///         The profiler publishes the histogram <c>arch.system.duration</c> in seconds, with the tags <c>arch.system.name</c> and <c>arch.system.phase</c>.
///         Nothing is recorded into it as long as no metrics collector listens.
///     </para>
///     <para>
///         How it fits together: a group calls <see cref="OnSystemExecuting"/> before and <see cref="OnSystemExecuted"/> after every phase of every system.
///         The first note what the thread allocated (<c>RunMeasurements</c>), the second ends that measurement and hands the run on to the
///         statistics of the system (<c>SystemStats</c>), the frame sum (<c>FrameRecorder</c>), the execution trace, the metric and the spike log (<see cref="SpikeLog"/>).
///         Commands a system of a parallel group recorded are applied later, right before a system that runs alone and when the phase ends, <see cref="OnCommandsPlayingBack"/> and <see cref="OnCommandsPlayedBack"/> add the structural changes they cause to the same statistics.
///         <see cref="Capture"/>, <see cref="CaptureSpikes"/> and <see cref="EndFrame"/> copy the results out for an <see cref="InspectorSession{T}"/>.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public sealed class SystemProfiler<T> : ISystemObserver<T>, IDisposable
{
    private const int SpikeCapacity = 256;
    private const double DefaultSpikeFactor = 3;
    private const double DefaultSpikeMinimumMilliseconds = 0.5;
    private const int DefaultSpikeMinSamples = 30;

    private readonly ExecutionTrace? _trace;
    private readonly Func<long>? _changeCounter;
    private readonly FrameRecorder _frames = new();
    private readonly Meter? _meter;
    private readonly Histogram<double>? _duration;

    private readonly SpikeLog _spikes = new(SpikeCapacity);

    private ConcurrentDictionary<SystemKey, SystemStats> _stats = CreateStats();

    /// <summary>
    ///     Creates a new <see cref="SystemProfiler{T}"/>.
    /// </summary>
    /// <param name="trace">The <see cref="ExecutionTrace"/> every run is recorded into, or <c>null</c> to not trace.</param>
    /// <param name="publishMetrics"><c>true</c> to publish the duration histogram.</param>
    /// <param name="changeCounter">Counts the structural changes of the world, for example <c>() =&gt; WorldChanges.Count(world)</c>, to tell how many entities each system created, destroyed or moved. <c>null</c> to not count them.</param>
    public SystemProfiler(ExecutionTrace? trace = null, bool publishMetrics = true, Func<long>? changeCounter = null)
    {
        _trace = trace;
        _changeCounter = changeCounter;

        if (publishMetrics)
        {
            _meter = new Meter(InspectorMeter.Name);
            _duration = _meter.CreateHistogram<double>("arch.system.duration", "s", "How long a phase of a system took.");
        }
    }

    /// <summary>
    ///     How many times longer than its median a run has to take to count as a <see cref="SystemSpike"/>. The default is 3.
    /// </summary>
    public double SpikeFactor { get; set; } = DefaultSpikeFactor;

    /// <summary>
    ///     How much longer than its median a run has to take to count as a <see cref="SystemSpike"/>, so that runs of a few microseconds never do. The default is half a millisecond.
    /// </summary>
    public TimeSpan SpikeMinimum { get; set; } = TimeSpan.FromMilliseconds(DefaultSpikeMinimumMilliseconds);

    /// <summary>
    ///     How many runs of a system must have been seen before it can have spikes. The default is 30.
    /// </summary>
    public int SpikeMinSamples { get; set; } = DefaultSpikeMinSamples;

    /// <summary>
    ///     Makes the profiler the observer of a group and of all groups inside it.
    ///     An observer which is set already keeps working, both are called. Call it once and after all systems were added.
    /// </summary>
    /// <param name="group">The <see cref="Group{T}"/>.</param>
    public void Attach(Group<T> group)
    {
        group.Observer = group.Observer is null ? this : new ObserverChain<T>(group.Observer, this);

        foreach (var system in group)
        {
            if (system is Group<T> nested)
            {
                Attach(nested);
            }
        }
    }

    /// <inheritdoc />
    public void OnSystemExecuting(ISystem<T> system, SystemPhase phase)
    {
        RunMeasurements.Begin(system, phase, ReadChanges());
    }

    /// <inheritdoc />
    public void OnSystemExecuted(ISystem<T> system, SystemPhase phase, TimeSpan elapsed)
    {
        // First of all, so that what the profiler allocates itself is not blamed on the system.
        var measurement = RunMeasurements.TryEnd(system, phase, ReadChanges(), out var run) ? run : (RunMeasurement?)null;

        var stats = GetStats(system, phase);
        stats.Add(elapsed, measurement);
        _frames.Add(stats.FrameSlot, elapsed);

        _trace?.RecordElapsed(stats.TraceName, elapsed);
        PublishDuration(stats, elapsed);
        RememberIfSpike(stats, phase, elapsed, measurement);
    }

    /// <inheritdoc />
    public void OnCommandsPlayingBack(ISystem<T> system, SystemPhase phase)
    {
        CommandPlayback.Begin(ReadChanges());
    }

    /// <inheritdoc />
    public void OnCommandsPlayedBack(ISystem<T> system, SystemPhase phase)
    {
        var changes = CommandPlayback.End(ReadChanges());
        if (changes > 0)
        {
            GetStats(system, phase).AddChanges(changes);
        }
    }

    /// <summary>
    ///     Copies what was measured so far.
    /// </summary>
    /// <returns>One <see cref="SystemTiming"/> per system and phase, the one that took longest in total first.</returns>
    public IReadOnlyList<SystemTiming> Capture()
    {
        return _stats.Values
            .Select(stats => stats.ToTiming())
            .OrderByDescending(timing => timing.Total)
            .ThenBy(timing => timing.Name, StringComparer.Ordinal)
            .ThenBy(timing => timing.Phase)
            .ToArray();
    }

    /// <summary>
    ///     The names of the systems whose times are in the frames.
    /// </summary>
    public IReadOnlyList<string> FrameSystems => _frames.Systems;

    /// <summary>
    ///     Ends the current frame: what the systems did since the previous one becomes a <see cref="FrameSample"/>. Call it once per frame, on the thread that updates
    ///     the systems, at a moment where none of them runs.
    /// </summary>
    /// <param name="interval">How long the frame took.</param>
    /// <returns>The <see cref="FrameSample"/>.</returns>
    public FrameSample EndFrame(TimeSpan interval)
    {
        return _frames.EndFrame(interval);
    }

    /// <summary>
    ///     The runs that took far longer than usual, see <see cref="SpikeFactor"/>.
    /// </summary>
    /// <returns>The latest 256 at most, the latest first.</returns>
    public IReadOnlyList<SystemSpike> CaptureSpikes()
    {
        return _spikes.Capture();
    }

    /// <summary>
    ///     Forgets everything measured so far.
    /// </summary>
    public void Reset()
    {
        _stats = CreateStats();
        _spikes.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _meter?.Dispose();
    }

    /// <summary>
    ///     Reads the structural changes of the world, zero if the profiler was created without a counter.
    /// </summary>
    private long ReadChanges()
    {
        return _changeCounter?.Invoke() ?? 0;
    }

    /// <summary>
    ///     Records a duration into the histogram, but only if a metrics collector listens, so the tags are not even looked at otherwise.
    /// </summary>
    private void PublishDuration(SystemStats stats, TimeSpan elapsed)
    {
        if (_duration is { Enabled: true })
        {
            _duration.Record(elapsed.TotalSeconds, stats.NameTag, stats.PhaseTag);
        }
    }

    /// <summary>
    ///     Adds the run to the spike log if it took far longer than the runs before.
    ///     The judgement happens after the run was added to the statistics, so a spike is compared with the median of all runs including itself.
    /// </summary>
    private void RememberIfSpike(SystemStats stats, SystemPhase phase, TimeSpan elapsed, RunMeasurement? measurement)
    {
        if (stats.IsSpike(elapsed, SpikeFactor, SpikeMinimum, SpikeMinSamples, out var typical))
        {
            _spikes.Add(new SystemSpike(Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow, stats.Name, phase, elapsed, typical, measurement, Environment.CurrentManagedThreadId));
        }
    }

    /// <summary>
    ///     Creates the table of statistics, which compares systems by reference.
    /// </summary>
    private static ConcurrentDictionary<SystemKey, SystemStats> CreateStats()
    {
        return new ConcurrentDictionary<SystemKey, SystemStats>(SystemKey.Comparer.Instance);
    }

    /// <summary>
    ///     Finds the statistics of a phase of a system and creates them on the first run. Groups get no frame slot, because they would count their systems twice.
    /// </summary>
    private SystemStats GetStats(ISystem<T> system, SystemPhase phase)
    {
        var stats = _stats;
        var key = new SystemKey(system, phase);

        if (stats.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var name = SystemNames.Of(system);
        return stats.GetOrAdd(key, new SystemStats(name, system.GetType(), phase, system is Group<T> ? -1 : _frames.Register(name)));
    }
}

/// <summary>
///     The <see cref="ObserverChain{T}"/> class
///     forwards every report to two <see cref="ISystemObserver{T}"/>s, because a <see cref="Group{T}"/> only has room for one.
/// </summary>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public sealed class ObserverChain<T> : ISystemObserver<T>
{
    private readonly ISystemObserver<T> _first;
    private readonly ISystemObserver<T> _second;

    /// <summary>
    ///     Creates a new <see cref="ObserverChain{T}"/>.
    /// </summary>
    /// <param name="first">The observer that is called first.</param>
    /// <param name="second">The observer that is called second.</param>
    public ObserverChain(ISystemObserver<T> first, ISystemObserver<T> second)
    {
        _first = first;
        _second = second;
    }

    /// <inheritdoc />
    public void OnCommandsPlayingBack(ISystem<T> system, SystemPhase phase)
    {
        _first.OnCommandsPlayingBack(system, phase);
        _second.OnCommandsPlayingBack(system, phase);
    }

    /// <inheritdoc />
    public void OnCommandsPlayedBack(ISystem<T> system, SystemPhase phase)
    {
        _first.OnCommandsPlayedBack(system, phase);
        _second.OnCommandsPlayedBack(system, phase);
    }

    /// <inheritdoc />
    public void OnSystemExecuting(ISystem<T> system, SystemPhase phase)
    {
        _first.OnSystemExecuting(system, phase);
        _second.OnSystemExecuting(system, phase);
    }

    /// <inheritdoc />
    public void OnSystemExecuted(ISystem<T> system, SystemPhase phase, TimeSpan elapsed)
    {
        _first.OnSystemExecuted(system, phase, elapsed);
        _second.OnSystemExecuted(system, phase, elapsed);
    }
}

/// <summary>
///     The <see cref="SystemNames"/> class
///     decides how systems are named in profiles, traces and metrics.
/// </summary>
public static class SystemNames
{
    /// <summary>
    ///     Gets the name of a system. A <see cref="Group{T}"/> is named after its <see cref="Group{T}.Name"/>, every other system after its type.
    ///     Several instances of one type share a name.
    /// </summary>
    /// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
    /// <param name="system">The <see cref="ISystem{T}"/>.</param>
    /// <returns>The name.</returns>
    public static string Of<T>(ISystem<T> system)
    {
        return system is Group<T> group ? group.Name : system.GetType().Name;
    }
}

/// <summary>
///     The <see cref="SystemStats"/> class
///     accumulates the durations of one phase of one system.
/// </summary>
internal sealed class SystemStats
{
    private const double MedianPercentile = 0.50;
    private const double P95Percentile = 0.95;
    private const double P99Percentile = 0.99;

    private readonly DurationHistogram _histogram = new();
    private readonly object _lock = new();

    private TimeSpan _last;
    private long _measured;
    private long _allocatedTotal;
    private long _allocatedLast;
    private long _allocatedMax;
    private long _runsWithCollection;
    private long _changesTotal;

    /// <summary>
    ///     Creates empty statistics.
    /// </summary>
    /// <param name="name">The name of the system, see <see cref="SystemNames"/>.</param>
    /// <param name="systemType">The type of the system.</param>
    /// <param name="phase">The phase these statistics are about.</param>
    /// <param name="frameSlot">Where the system is in the frames, negative if it is not part of them.</param>
    public SystemStats(string name, Type systemType, SystemPhase phase, int frameSlot)
    {
        FrameSlot = frameSlot;
        Name = name;
        SystemType = systemType;
        Phase = phase;
        TraceName = $"{name}.{phase}";
        NameTag = new KeyValuePair<string, object?>("arch.system.name", name);
        PhaseTag = new KeyValuePair<string, object?>("arch.system.phase", phase.ToString());
    }

    /// <summary>
    ///     The name of the system.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     Where the system is in the frames, negative if it is not part of them. Groups are not: they would count their systems twice.
    /// </summary>
    public int FrameSlot { get; }

    /// <summary>
    ///     The type of the system.
    /// </summary>
    public Type SystemType { get; }

    /// <summary>
    ///     The phase these statistics are about.
    /// </summary>
    public SystemPhase Phase { get; }

    /// <summary>
    ///     The name of the spans in the execution trace, built once because it is needed on every run.
    /// </summary>
    public string TraceName { get; }

    /// <summary>
    ///     The metric tag for the name, kept so that recording a duration does not allocate.
    /// </summary>
    public KeyValuePair<string, object?> NameTag { get; }

    /// <summary>
    ///     The metric tag for the phase, kept so that recording a duration does not allocate.
    /// </summary>
    public KeyValuePair<string, object?> PhaseTag { get; }

    /// <summary>
    ///     Adds one run.
    /// </summary>
    /// <param name="elapsed">How long the run took.</param>
    /// <param name="measurement">What the run allocated and changed, <c>null</c> if it was not measured.</param>
    public void Add(TimeSpan elapsed, RunMeasurement? measurement)
    {
        lock (_lock)
        {
            _histogram.Add(elapsed);
            _last = elapsed;

            if (measurement is { } run)
            {
                _measured++;
                _allocatedTotal += run.AllocatedBytes;
                _allocatedLast = run.AllocatedBytes;
                _allocatedMax = Math.Max(_allocatedMax, run.AllocatedBytes);
                _runsWithCollection += run.HadCollection ? 1 : 0;
                _changesTotal += run.StructuralChanges;
            }
        }
    }

    /// <summary>
    ///     Adds the changes of the world that the system made when its recorded commands were applied, which is after its run.
    /// </summary>
    /// <param name="changes">How many entities were created, destroyed or moved.</param>
    public void AddChanges(long changes)
    {
        lock (_lock)
        {
            _changesTotal += changes;
        }
    }

    /// <summary>
    ///     Tells if a run that was just added is far slower than the usual ones.
    /// </summary>
    /// <param name="elapsed">How long the run took.</param>
    /// <param name="factor">How many times the median it has to take.</param>
    /// <param name="minimum">How much longer than the median it has to take, so runs of a few microseconds are never spikes.</param>
    /// <param name="minSamples">How many runs must have been seen, before that the median means nothing.</param>
    /// <param name="typical">The median.</param>
    public bool IsSpike(TimeSpan elapsed, double factor, TimeSpan minimum, int minSamples, out TimeSpan typical)
    {
        typical = TimeSpan.Zero;
        if (elapsed < minimum)
        {
            return false;
        }

        lock (_lock)
        {
            if (_histogram.Count < minSamples)
            {
                return false;
            }

            typical = _histogram.Percentile(MedianPercentile);
        }

        return elapsed.Ticks > typical.Ticks * factor && elapsed - typical >= minimum;
    }

    /// <summary>
    ///     Copies everything accumulated so far, consistently.
    /// </summary>
    public SystemTiming ToTiming()
    {
        lock (_lock)
        {
            return new SystemTiming(
                Name,
                SystemType,
                Phase,
                _histogram.Count,
                _histogram.Total,
                _histogram.Mean,
                _histogram.Min,
                _histogram.Max,
                _last,
                _histogram.Percentile(MedianPercentile),
                _histogram.Percentile(P95Percentile),
                _histogram.Percentile(P99Percentile),
                new RunStatistics(_measured, _allocatedTotal, _allocatedLast, _allocatedMax, _runsWithCollection, _changesTotal));
        }
    }
}

/// <summary>
///     Identifies one phase of one system instance.
/// </summary>
internal readonly struct SystemKey
{
    private const int HashMultiplier = 31;

    /// <summary>
    ///     Creates a key.
    /// </summary>
    /// <param name="system">The system instance.</param>
    /// <param name="phase">The phase of the system.</param>
    public SystemKey(object system, SystemPhase phase)
    {
        System = system;
        Phase = phase;
    }

    /// <summary>
    ///     The system instance, compared by reference.
    /// </summary>
    public object System { get; }

    /// <summary>
    ///     The phase of the system.
    /// </summary>
    public SystemPhase Phase { get; }

    /// <summary>
    ///     Compares systems by reference, so a system that overrides <c>Equals</c> can not mix up two instances.
    /// </summary>
    public sealed class Comparer : IEqualityComparer<SystemKey>
    {
        /// <summary>
        ///     The shared instance, the comparer has no state.
        /// </summary>
        public static Comparer Instance { get; } = new();

        /// <inheritdoc />
        public bool Equals(SystemKey left, SystemKey right)
        {
            return ReferenceEquals(left.System, right.System) && left.Phase == right.Phase;
        }

        /// <inheritdoc />
        public int GetHashCode(SystemKey key)
        {
            return RuntimeHelpers.GetHashCode(key.System) * HashMultiplier + (int)key.Phase;
        }
    }
}

/// <summary>
///     The <see cref="RunMeasurements"/> class
///     takes a <see cref="RunMeasurement"/> around a run. A run is begun and ended on the same thread, runs of groups inside groups nest.
/// </summary>
internal static class RunMeasurements
{
    private const int MaxDepth = 32;

    [ThreadStatic]
    private static Frame[]? _frames;

    [ThreadStatic]
    private static int _depth;

    /// <summary>
    ///     Notes the state of the thread and the process at the start of a run. Allocation free after the first call of a thread.
    ///     Nesting deeper than <see cref="MaxDepth"/> is not measured.
    /// </summary>
    /// <param name="system">The system that starts.</param>
    /// <param name="phase">The phase that starts.</param>
    /// <param name="structuralChanges">The structural changes of the world so far.</param>
    public static void Begin(object system, SystemPhase phase, long structuralChanges)
    {
        var frames = _frames ??= new Frame[MaxDepth];
        if (_depth >= MaxDepth)
        {
            return;
        }

        frames[_depth++] = new Frame(system, phase, GC.GetAllocatedBytesForCurrentThread(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), structuralChanges);
    }

    /// <summary>
    ///     Ends the run that was begun for the system. A run that was begun but never ended, because the system threw, is dropped.
    /// </summary>
    /// <param name="system">The system that ended.</param>
    /// <param name="phase">The phase that ended.</param>
    /// <param name="structuralChanges">The structural changes of the world so far.</param>
    /// <param name="measurement">What the run did.</param>
    /// <returns><c>false</c> if no run was begun, for example because the observer was attached while the system ran.</returns>
    public static bool TryEnd(object system, SystemPhase phase, long structuralChanges, out RunMeasurement measurement)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var frames = _frames;

        for (var index = _depth - 1; frames is not null && index >= 0; index--)
        {
            var frame = frames[index];
            if (!ReferenceEquals(frame.System, system) || frame.Phase != phase)
            {
                continue;
            }

            _depth = index;
            frames[index] = default;
            measurement = Measure(frame, allocated, structuralChanges);
            return true;
        }

        measurement = default;
        return false;
    }

    /// <summary>
    ///     Compares the state at the start of a run with the state now.
    /// </summary>
    private static RunMeasurement Measure(Frame frame, long allocated, long structuralChanges)
    {
        // Collections are counted per generation and a gen 1 collection also counts as a gen 0 one, so only the highest is kept.
        var gen2 = GC.CollectionCount(2) - frame.Gen2;
        var gen1 = GC.CollectionCount(1) - frame.Gen1 - gen2;
        var gen0 = GC.CollectionCount(0) - frame.Gen0 - gen1 - gen2;

        return new RunMeasurement(
            Math.Max(0, allocated - frame.Allocated),
            Math.Max(0, gen0),
            Math.Max(0, gen1),
            Math.Max(0, gen2),
            Math.Max(0, structuralChanges - frame.StructuralChanges));
    }

    /// <summary>
    ///     The state of the thread and the process when a run began.
    /// </summary>
    private readonly record struct Frame(object? System, SystemPhase Phase, long Allocated, int Gen0, int Gen1, int Gen2, long StructuralChanges);
}

/// <summary>
///     The <see cref="CommandPlayback"/> class
///     measures how many changes of the world applying the commands of one system caused. Commands are applied one system after another on one thread, so one value per thread is enough.
/// </summary>
internal static class CommandPlayback
{
    [ThreadStatic]
    private static long _changesBefore;

    /// <summary>
    ///     Notes the structural changes of the world before the commands are applied.
    /// </summary>
    /// <param name="structuralChanges">The structural changes of the world so far.</param>
    public static void Begin(long structuralChanges)
    {
        _changesBefore = structuralChanges;
    }

    /// <summary>
    ///     Counts what applying the commands changed.
    /// </summary>
    /// <param name="structuralChanges">The structural changes of the world so far.</param>
    /// <returns>How many entities were created, destroyed or moved since <see cref="Begin"/>.</returns>
    public static long End(long structuralChanges)
    {
        return Math.Max(0, structuralChanges - _changesBefore);
    }
}
