using Arch.Extended.Inspector.Tracing;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="TraceMonitor"/> class
///     analyzes the recent past of an <see cref="ExecutionTrace"/> and publishes the result for readers on other threads.
/// </summary>
/// <remarks>
///     The trace can be read from any thread, so <see cref="Refresh"/> can run on a timer or on the thread that collects metrics.
///     Call it about as often as the window is long.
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
