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
    private readonly SystemsReporter _systemsReporter;
    private readonly WorldMetrics? _worldMetrics;
    private readonly TraceMetrics? _traceMetrics;
    private readonly GameThreadQueue _queue = new();

    private readonly StateHistory _history;

    private InspectorState? _latest;
    private long _lastRefresh;
    private long _lastFrameEnd;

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
        _systemsReporter = new SystemsReporter(_options.Topology, _options.SystemAdvisor);
        _history = new StateHistory(_options.HistoryLength, _options.FrameHistoryLength);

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
        var trace = _traceMonitor.LatestReport!;

        var now = DateTimeOffset.UtcNow;
        var timings = _profiler.Capture();
        var roots = _roots.Select(SystemTree.Describe).ToArray();
        var systems = _systemsReporter.Report(roots, timings, world.Snapshot, _profiler.CaptureSpikes());
        _history.AddSample(now, world, trace, roots, timings);

        var state = new InspectorState(
            now,
            world,
            systems,
            trace,
            _history.Samples,
            new FrameReport(_profiler.FrameSystems, _history.Frames));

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
            _history.AddFrame(sample);
        }

        _lastFrameEnd = now;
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
