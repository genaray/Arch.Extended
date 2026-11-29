using System.Diagnostics;
using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Cache;
using Arch.Extended.Inspector.Entities;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Tracing;
using Arch.System;
using Schedulers;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="InspectorSession{T}"/> class
///     ties everything together for one world and its systems: it profiles and traces the systems, watches the world, runs the advisors and publishes the result as <see cref="InspectorState"/>.
/// </summary>
/// <remarks>
///     <para>
///         Create it after all systems were added to the groups and call <see cref="Tick"/> once per frame, on the thread that updates the world and the systems, at a moment where none of them runs.
///         Reading the structure of the world and the systems is only safe there. Everything else, <see cref="Latest"/> included, can be used from any thread.
///         Requests to list and inspect entities may come from any thread as well, they wait for the next <see cref="Tick"/> and run there.
///     </para>
///     <para>
///         The session sets itself as observer of the groups, an observer that was set before keeps working.
///     </para>
///     <para>
///         The flow of a frame: <see cref="Tick"/> ends the frame in the <see cref="SystemProfiler{T}"/>, runs the entity requests that waited for the game thread and,
///         once the refresh interval has passed, calls <see cref="Refresh"/>. <see cref="Refresh"/> collects what the monitors and the profiler measured,
///         lets the advisors judge it, adds a sample to the history and publishes everything as one immutable <see cref="InspectorState"/> that <see cref="Latest"/> returns.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public sealed class InspectorSession<T> : IInspectorStateSource, IEntitySource, IDisposable
{
    private readonly World _world;
    private readonly IReadOnlyList<Group<T>> _roots;
    private readonly InspectorSessionOptions _options;
    private readonly long _intervalTicks;

    private readonly SystemProfiler<T> _profiler;
    private readonly WorldMonitor _worldMonitor;
    private readonly TraceMonitor _traceMonitor;
    private readonly WorkingSetEstimator _estimator;
    private readonly SystemAdvisor _systemAdvisor;
    private readonly WorldMetrics? _worldMetrics;
    private readonly TraceMetrics? _traceMetrics;
    private readonly GameThreadQueue _queue = new();

    private readonly Queue<HistorySample> _history = new();
    private readonly Queue<FrameSample> _frames = new();
    private readonly Dictionary<string, RunTotals> _previousTotals = new(StringComparer.Ordinal);

    private InspectorState? _latest;
    private long _lastRefresh;
    private long _lastFrameEnd;
    private GcSnapshot _previousGc = GcSnapshot.Capture();

    /// <summary>
    ///     Creates a new <see cref="InspectorSession{T}"/>.
    /// </summary>
    /// <param name="world">The <see cref="World"/> the systems work on.</param>
    /// <param name="roots">The groups that contain all systems, for example one for update and one for draw.</param>
    /// <param name="options">The <see cref="InspectorSessionOptions"/>, or <c>null</c> for the defaults.</param>
    public InspectorSession(World world, IEnumerable<Group<T>> roots, InspectorSessionOptions? options = null)
    {
        _world = world;
        _roots = roots.ToArray();
        _options = options ?? new InspectorSessionOptions();
        _intervalTicks = (long)(_options.RefreshInterval.TotalSeconds * Stopwatch.Frequency);

        Trace = new ExecutionTrace();
        _profiler = new SystemProfiler<T>(Trace, _options.PublishMetrics, () => WorldChanges.Count(world));
        _worldMonitor = new WorldMonitor(world, _options.RefreshInterval, WorldAdvisor.CreateDefault(CreateWorldAdvisorOptions()));
        _traceMonitor = new TraceMonitor(Trace, _options.TraceWindow);
        _estimator = new WorkingSetEstimator(_options.Topology);
        _systemAdvisor = SystemAdvisor.CreateDefault(_options.SystemAdvisor);

        if (_options.PublishMetrics)
        {
            _worldMetrics = new WorldMetrics(_worldMonitor);
            _traceMetrics = new TraceMetrics(_traceMonitor, _options.Scheduler);
        }

        foreach (var root in _roots)
        {
            _profiler.Attach(root);
        }
    }

    /// <summary>
    ///     The <see cref="ExecutionTrace"/> the systems are recorded into. Record your own spans or traced jobs into it to see them next to the systems.
    /// </summary>
    public ExecutionTrace Trace { get; }

    /// <inheritdoc />
    public InspectorState? Latest => Volatile.Read(ref _latest);

    /// <summary>
    ///     Captures a new state if the refresh interval has passed since the last one. Cheap to call every frame.
    /// </summary>
    /// <returns><c>true</c> if a new state was captured.</returns>
    public bool Tick()
    {
        RecordFrame();
        _queue.Drain();

        if (Latest is not null && Stopwatch.GetTimestamp() - _lastRefresh < _intervalTicks)
        {
            return false;
        }

        Refresh();
        return true;
    }

    /// <summary>
    ///     Captures a new state right now.
    /// </summary>
    /// <returns>The new <see cref="InspectorState"/>.</returns>
    public InspectorState Refresh()
    {
        var world = _worldMonitor.Refresh();
        _traceMonitor.Refresh();

        var now = DateTimeOffset.UtcNow;
        var trace = _traceMonitor.LatestReport!;
        var timings = _profiler.Capture();
        var roots = _roots.Select(SystemTree.Describe).ToArray();
        var insights = ComputeInsights(roots, timings, world.Snapshot);
        var findings = Advise(roots, timings);
        AddToHistory(now, world, trace, roots, timings);

        var state = new InspectorState(
            now,
            world,
            new SystemsReport(roots, timings, insights, findings, _profiler.CaptureSpikes()),
            trace,
            _history.ToArray(),
            new FrameReport(_profiler.FrameSystems, _frames.ToArray()));

        Volatile.Write(ref _latest, state);
        _lastRefresh = Stopwatch.GetTimestamp();
        return state;
    }

    /// <inheritdoc />
    public Task<EntityPage> QueryAsync(EntityQuery query)
    {
        return _queue.RunAsync(() => EntityBrowser.Page(_world, query), _options.EntityRequestTimeout);
    }

    /// <inheritdoc />
    public Task<EntityDetails?> InspectAsync(int id, int version)
    {
        return _queue.RunAsync(() => EntityBrowser.Inspect(_world, id, version), _options.EntityRequestTimeout);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ComponentField>?> FieldsAsync(string component)
    {
        return _queue.RunAsync(() => EntityBrowser.FieldsOf(_world, component), _options.EntityRequestTimeout);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _worldMetrics?.Dispose();
        _traceMetrics?.Dispose();
        _profiler.Dispose();
    }

    /// <summary>
    ///     Ends the frame that just finished. The first call only starts the clock, there is no frame before it.
    /// </summary>
    private void RecordFrame()
    {
        var now = Stopwatch.GetTimestamp();
        var sample = _profiler.EndFrame(TimeSpan.FromSeconds((double)(now - _lastFrameEnd) / Stopwatch.Frequency));

        if (_lastFrameEnd != 0)
        {
            _frames.Enqueue(sample);
            TrimToLength(_frames, _options.FrameHistoryLength);
        }

        _lastFrameEnd = now;
    }

    /// <summary>
    ///     Relates the systems of all roots to the data they work on, the slowest per entity first.
    /// </summary>
    private IReadOnlyList<SystemInsight> ComputeInsights(SystemNode[] roots, IReadOnlyList<SystemTiming> timings, WorldSnapshot snapshot)
    {
        return roots
            .SelectMany(root => SystemInsights.Compute(root, timings, snapshot, _estimator))
            .OrderByDescending(insight => insight.NanosecondsPerEntity)
            .ToArray();
    }

    /// <summary>
    ///     Runs the system advisor for every root, the warnings first. Each root only gets the timings of its own systems,
    ///     otherwise rules that look at all timings would report the same thing once for every root.
    /// </summary>
    private IReadOnlyList<Finding> Advise(SystemNode[] roots, IReadOnlyList<SystemTiming> timings)
    {
        return roots
            .SelectMany(root =>
            {
                var names = new HashSet<string>(root.Flatten().Select(node => node.Name), StringComparer.Ordinal);
                return _systemAdvisor.Analyze(root, timings.Where(timing => names.Contains(timing.Name)).ToArray());
            })
            .OrderByDescending(finding => finding.Severity)
            .ToArray();
    }

    /// <summary>
    ///     Appends a sample of how the game looks now to the history and drops the oldest ones beyond <see cref="InspectorSessionOptions.HistoryLength"/>.
    /// </summary>
    private void AddToHistory(DateTimeOffset now, WorldReport world, TraceReport trace, SystemNode[] roots, IReadOnlyList<SystemTiming> timings)
    {
        RecentMeans(timings, out var updateMs, out var allocatedBytes);
        var gc = GcSnapshot.Capture();
        var leaves = roots.SelectMany(root => root.Flatten()).Where(node => node.Kind == SystemKind.System).Select(node => node.Name).Distinct().ToArray();
        var work = roots.SelectMany(root => root.Children).Sum(child => updateMs.TryGetValue(child.Name, out var mean) ? mean : 0d);

        _history.Enqueue(new HistorySample(
            now,
            world.Snapshot.EntityCount,
            world.Snapshot.AllocatedBytes,
            world.Churn?.ChangesPerSecond ?? 0,
            work,
            trace.Analysis.Parallelism,
            leaves.ToDictionary(name => name, name => updateMs.TryGetValue(name, out var mean) ? mean : 0d),
            leaves.ToDictionary(name => name, name => allocatedBytes.TryGetValue(name, out var bytes) ? bytes : 0d),
            gc.HeapBytes,
            gc.Since(_previousGc)));
        _previousGc = gc;

        TrimToLength(_history, _options.HistoryLength);
    }

    /// <summary>
    ///     Works out the average update time in milliseconds and the bytes allocated per update of each system since the last refresh.
    ///     The average since the start would hide spikes and trends. The update phases of all instances with the same name count as one system,
    ///     and a system that did not run since the last refresh has no value.
    /// </summary>
    private void RecentMeans(IReadOnlyList<SystemTiming> timings, out Dictionary<string, double> updateMs, out Dictionary<string, double> allocatedBytes)
    {
        updateMs = new Dictionary<string, double>(StringComparer.Ordinal);
        allocatedBytes = new Dictionary<string, double>(StringComparer.Ordinal);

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

    /// <summary>
    ///     Builds the options of the world advisor, with the cache topology of the session applied so that both judge against the same caches.
    /// </summary>
    private AdvisorOptions CreateWorldAdvisorOptions()
    {
        var options = _options.WorldAdvisor ?? new AdvisorOptions();

        if (_options.Topology is not null)
        {
            options.Topology = _options.Topology;
        }

        return options;
    }

    /// <summary>
    ///     What the update phases of the systems of one name had accumulated at a refresh.
    /// </summary>
    /// <param name="Runs">How often they ran.</param>
    /// <param name="Ticks">The time of all runs.</param>
    /// <param name="Measured">How many runs were measured for allocations.</param>
    /// <param name="AllocatedBytes">The bytes allocated by the measured runs.</param>
    private readonly record struct RunTotals(long Runs, long Ticks, long Measured, long AllocatedBytes);
}

/// <summary>
///     The <see cref="InspectorSessionOptions"/> class
///     configures an <see cref="InspectorSession{T}"/>.
/// </summary>
public sealed class InspectorSessionOptions
{
    /// <summary>
    ///     How often <see cref="InspectorSession{T}.Tick"/> captures a new state. Defaults to half a second.
    /// </summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    ///     How far back the execution trace is looked at. Defaults to two seconds.
    /// </summary>
    public TimeSpan TraceWindow { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How many samples of the history are kept, one per refresh. Defaults to 600, which is five minutes at the default refresh interval.
    /// </summary>
    public int HistoryLength { get; set; } = 600;

    /// <summary>
    ///     How many frames are kept to look at them one by one. The default is 300, five seconds at 60 frames per second.
    /// </summary>
    public int FrameHistoryLength { get; set; } = 300;

    /// <summary>
    ///     How long a request to list or inspect entities waits for the game thread before it gives up. Defaults to two seconds.
    /// </summary>
    public TimeSpan EntityRequestTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     <c>true</c> to publish the metrics of the inspector through <c>System.Diagnostics.Metrics</c>.
    /// </summary>
    public bool PublishMetrics { get; set; } = true;

    /// <summary>
    ///     The <see cref="JobScheduler"/> whose thread count is published, <c>null</c> to leave it out.
    /// </summary>
    public JobScheduler? Scheduler { get; set; }

    /// <summary>
    ///     The caches working sets are judged against, <c>null</c> for <see cref="CacheTopology.Default"/>.
    /// </summary>
    public CacheTopology? Topology { get; set; }

    /// <summary>
    ///     The thresholds of the world advisor, <c>null</c> for the defaults.
    /// </summary>
    public AdvisorOptions? WorldAdvisor { get; set; }

    /// <summary>
    ///     The thresholds of the system advisor, <c>null</c> for the defaults.
    /// </summary>
    public SystemAdvisorOptions? SystemAdvisor { get; set; }
}

/// <summary>
///     The <see cref="InspectorState"/> record
///     is an immutable picture of everything the inspector knows. It does not reference the world or the systems, so any thread can read it.
/// </summary>
/// <param name="CapturedAt">The moment it was captured.</param>
/// <param name="World">The memory layout of the world and what the advisor found.</param>
/// <param name="Systems">The systems.</param>
/// <param name="Trace">The recent past of the execution trace.</param>
/// <param name="History">How the game changed over the last minutes, the oldest sample first.</param>
/// <param name="Frames">The latest frames.</param>
public sealed record InspectorState(
    DateTimeOffset CapturedAt,
    WorldReport World,
    SystemsReport Systems,
    TraceReport Trace,
    IReadOnlyList<HistorySample> History,
    FrameReport Frames);

/// <summary>
///     The <see cref="SystemsReport"/> record
///     bundles everything known about the systems at one moment.
/// </summary>
/// <param name="Roots">The structure of every root group.</param>
/// <param name="Timings">What was measured of the systems.</param>
/// <param name="Insights">The systems related to the data they work on, the slowest per entity first.</param>
/// <param name="Findings">The <see cref="Finding"/>s of the <see cref="SystemAdvisor"/>.</param>
/// <param name="Spikes">The latest runs that took far longer than usual, the latest first.</param>
public sealed record SystemsReport(
    IReadOnlyList<SystemNode> Roots,
    IReadOnlyList<SystemTiming> Timings,
    IReadOnlyList<SystemInsight> Insights,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<SystemSpike> Spikes);

/// <summary>
///     The <see cref="HistorySample"/> record
///     is how the game looked at one moment, for charts that show how it changed.
/// </summary>
/// <param name="At">When the sample was taken.</param>
/// <param name="Entities">The amount of entities.</param>
/// <param name="AllocatedBytes">The bytes allocated by chunks.</param>
/// <param name="ChangesPerSecond">The structural changes per second since the sample before.</param>
/// <param name="SystemMs">The time the systems directly inside the root groups took per update, added up. Recent, not since the start.</param>
/// <param name="Parallelism">How many threads were busy with traced work on average.</param>
/// <param name="SystemMeans">The recent average update time of every system in milliseconds.</param>
/// <param name="SystemAllocations">The recent average bytes every system allocated per update.</param>
/// <param name="HeapBytes">The bytes the managed heap occupied.</param>
/// <param name="Gc">What the garbage collector did since the sample before.</param>
public sealed record HistorySample(
    DateTimeOffset At,
    int Entities,
    long AllocatedBytes,
    double ChangesPerSecond,
    double SystemMs,
    double Parallelism,
    IReadOnlyDictionary<string, double> SystemMeans,
    IReadOnlyDictionary<string, double> SystemAllocations,
    long HeapBytes,
    GcActivity Gc);

/// <summary>
///     The <see cref="IInspectorStateSource"/> interface
///     is implemented by whatever publishes <see cref="InspectorState"/>s, for example for a dashboard to read.
/// </summary>
public interface IInspectorStateSource
{
    /// <summary>
    ///     The latest state, <c>null</c> until the first one was captured. Can be read from any thread.
    /// </summary>
    InspectorState? Latest { get; }
}
