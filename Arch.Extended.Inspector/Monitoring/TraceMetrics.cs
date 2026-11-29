using System.Diagnostics.Metrics;
using Arch.Extended.Inspector.Tracing;
using Schedulers;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="TraceMetrics"/> class
///     publishes how work was spread over threads and processors through <see cref="System.Diagnostics.Metrics"/>.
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
        _meter.CreateObservableGauge(
            name,
            () =>
            {
                var analysis = _monitor.Latest;
                return analysis is null ? Array.Empty<Measurement<double>>() : new[] { new Measurement<double>(read(analysis)) };
            },
            unit,
            description);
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
