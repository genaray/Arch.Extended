using System.Diagnostics.Metrics;
using Arch.Extended.Inspector.Tracing;
using Schedulers;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="TraceMonitor"/> class
///     analyzes the recent past of an <see cref="ExecutionTrace"/> and publishes the result for readers on other threads.
/// </summary>
/// <remarks>
///     The trace can be read from any thread, so <see cref="Refresh"/> can run on a timer or on the thread that collects metrics.
///     Call it about as often as the window is long.
///     How it fits together: a refresh copies the spans of the last window from the <see cref="ExecutionTrace"/>, lets the <see cref="TraceAnalyzer"/> sum them up
///     and publishes the <see cref="TraceAnalysis"/> together with the spans as one <see cref="TraceReport"/>. <see cref="TraceMetrics"/> reads the analysis to publish it as metrics.
/// </remarks>
public sealed class TraceMonitor
{
    private readonly ExecutionTrace _trace;
    private readonly long _windowTicks;

    private TraceReport? _latest;

    /// <summary>
    ///     Creates a new <see cref="TraceMonitor"/>.
    /// </summary>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to analyze.</param>
    /// <param name="window">How far back each refresh looks, defaults to one second.</param>
    public TraceMonitor(ExecutionTrace trace, TimeSpan? window = null)
    {
        var length = window ?? TimeSpan.FromSeconds(1);
        if (length <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), length, "The window must be greater than zero.");
        }

        _trace = trace;
        _windowTicks = StopwatchTime.ToStopwatchTicks(length);
    }

    /// <summary>
    ///     The analysis of the last refresh, <c>null</c> until the first one happened.
    /// </summary>
    public TraceAnalysis? Latest => LatestReport?.Analysis;

    /// <summary>
    ///     The analysis and the spans it is made of, from the last refresh. <c>null</c> until the first one happened.
    /// </summary>
    public TraceReport? LatestReport => Volatile.Read(ref _latest);

    /// <summary>
    ///     Analyzes the last window and publishes the result.
    /// </summary>
    /// <returns>The new <see cref="TraceAnalysis"/>.</returns>
    public TraceAnalysis Refresh()
    {
        var end = ExecutionTrace.GetTimestamp();
        var start = end - _windowTicks;
        var events = _trace.Capture(start);
        var analysis = TraceAnalyzer.Analyze(events, start, end);

        Volatile.Write(ref _latest, new TraceReport(analysis, events, start, end));
        return analysis;
    }
}

/// <summary>
///     The <see cref="TraceReport"/> record
///     bundles a <see cref="TraceAnalysis"/> with the spans it was made of, for example to draw them on a timeline.
/// </summary>
/// <param name="Analysis">The <see cref="TraceAnalysis"/>.</param>
/// <param name="Events">The spans that ended in the window, ordered by their start.</param>
/// <param name="WindowStart">The start of the window as timestamp.</param>
/// <param name="WindowEnd">The end of the window as timestamp.</param>
public sealed record TraceReport(TraceAnalysis Analysis, IReadOnlyList<TraceEvent> Events, long WindowStart, long WindowEnd);

/// <summary>
///     The <see cref="TraceMetrics"/> class
///     publishes how work was spread over threads and processors through <c>System.Diagnostics.Metrics</c>.
/// </summary>
/// <remarks>
///     The instruments only read the last analysis of the <see cref="TraceMonitor"/>, so a collection can happen on any thread.
/// </remarks>
public sealed class TraceMetrics : IDisposable
{
    private readonly TraceMonitor _monitor;
    private readonly int _maxSeries;
    private readonly Meter _meter;

    /// <summary>
    ///     Creates the instruments.
    /// </summary>
    /// <param name="monitor">The <see cref="TraceMonitor"/> providing the data.</param>
    /// <param name="scheduler">The <see cref="JobScheduler"/> whose thread count is published, or <c>null</c> to leave it out.</param>
    /// <param name="maxSeries">How many threads and processors are published as their own series, the busiest first.</param>
    public TraceMetrics(TraceMonitor monitor, JobScheduler? scheduler = null, int maxSeries = 32)
    {
        _monitor = monitor;
        _maxSeries = maxSeries;
        _meter = new Meter(InspectorMeter.Name);

        ObserveAnalysis("arch.trace.parallelism", "{thread}", "How many threads were busy with traced work on average.", analysis => analysis.Parallelism);
        ObserveAnalysis("arch.trace.load_imbalance", "1", "The busiest thread divided by the average thread, one is a perfect balance.", analysis => analysis.LoadImbalance);
        ObserveSeries("arch.trace.thread.utilization", "1", "The share of the window each thread was busy.", ThreadUtilizations);
        ObserveSeries("arch.trace.core.utilization", "1", "The share of the window each logical processor was busy with traced work.", CoreUtilizations);

        if (scheduler is not null)
        {
            _meter.CreateObservableGauge("arch.scheduler.threads", () => scheduler.ThreadCount, "{thread}", "The amount of worker threads of the job scheduler.");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _meter.Dispose();
    }

    /// <summary>
    ///     Measures the utilization of the busiest threads, naming unnamed ones by their id.
    /// </summary>
    private IEnumerable<Measurement<double>> ThreadUtilizations(TraceAnalysis analysis)
    {
        return analysis.Threads
            .Take(_maxSeries)
            .Select(thread => new Measurement<double>(
                thread.Utilization,
                new KeyValuePair<string, object?>("thread", string.IsNullOrEmpty(thread.ThreadName) ? $"thread-{thread.ThreadId}" : thread.ThreadName)));
    }

    /// <summary>
    ///     Measures the utilization of the busiest logical processors.
    /// </summary>
    private IEnumerable<Measurement<double>> CoreUtilizations(TraceAnalysis analysis)
    {
        return analysis.Cores
            .Take(_maxSeries)
            .Select(core => new Measurement<double>(core.Utilization, new KeyValuePair<string, object?>("core", core.Core)));
    }

    /// <summary>
    ///     Creates a gauge with one value for the whole analysis, which reports nothing before the first refresh.
    /// </summary>
    private void ObserveAnalysis(string name, string unit, string description, Func<TraceAnalysis, double> read)
    {
        ObserveSeries(name, unit, description, analysis => new[] { new Measurement<double>(read(analysis)) });
    }

    /// <summary>
    ///     Creates a gauge with several values, one per thread or processor, which reports nothing before the first refresh.
    /// </summary>
    private void ObserveSeries(string name, string unit, string description, Func<TraceAnalysis, IEnumerable<Measurement<double>>> read)
    {
        _meter.CreateObservableGauge(
            name,
            () =>
            {
                var analysis = _monitor.Latest;
                return analysis is null ? Array.Empty<Measurement<double>>() : read(analysis);
            },
            unit,
            description);
    }
}
