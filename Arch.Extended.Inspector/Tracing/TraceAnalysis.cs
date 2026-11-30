namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="TraceAnalyzer"/> class
///     turns the spans of an <see cref="ExecutionTrace"/> into a <see cref="TraceAnalysis"/>.
/// </summary>
/// <remarks>
///     How it fits together: the spans are cut to a window, then summed up per thread and per logical processor. Spans that overlap on one thread, such as a group and its systems, count once.
///     From the busy time of the threads follow the parallelism and the load imbalance.
/// </remarks>
public static class TraceAnalyzer
{
    /// <summary>
    ///     Analyzes spans over the time from the first start to the last end.
    /// </summary>
    /// <param name="events">The spans.</param>
    /// <returns>The <see cref="TraceAnalysis"/>.</returns>
    public static TraceAnalysis Analyze(IReadOnlyList<TraceEvent> events)
    {
        if (events.Count == 0)
        {
            return Analyze(events, 0, 0);
        }

        return Analyze(events, events.Min(e => e.StartTimestamp), events.Max(e => e.EndTimestamp));
    }

    /// <summary>
    ///     Analyzes spans over a fixed window. Spans are cut at its borders.
    /// </summary>
    /// <param name="events">The spans.</param>
    /// <param name="windowStart">The start of the window as timestamp.</param>
    /// <param name="windowEnd">The end of the window as timestamp.</param>
    /// <returns>The <see cref="TraceAnalysis"/>.</returns>
    public static TraceAnalysis Analyze(IReadOnlyList<TraceEvent> events, long windowStart, long windowEnd)
    {
        var windowTicks = Math.Max(0, windowEnd - windowStart);
        var clipped = ClipToWindow(events, windowStart, windowEnd);

        var threads = AnalyzeThreads(clipped, windowTicks);
        var cores = AnalyzeCores(clipped, windowTicks);
        var totalWork = TimeSpan.FromTicks(threads.Sum(thread => thread.Busy.Ticks));
        var window = StopwatchTime.ToTimeSpan(windowTicks);

        return new TraceAnalysis(
            window,
            totalWork,
            window.Ticks == 0 ? 0 : (double)totalWork.Ticks / window.Ticks,
            LoadImbalance(threads),
            threads,
            cores);
    }

    /// <summary>
    ///     Drops the spans outside of the window and cuts the others at its borders.
    /// </summary>
    private static TraceEvent[] ClipToWindow(IReadOnlyList<TraceEvent> events, long windowStart, long windowEnd)
    {
        return events
            .Where(e => e.EndTimestamp > windowStart && e.StartTimestamp < windowEnd)
            .Select(e => new TraceEvent(
                e.Name,
                e.ThreadId,
                e.ThreadName,
                e.Core,
                Math.Max(e.StartTimestamp, windowStart),
                Math.Min(e.EndTimestamp, windowEnd)))
            .ToArray();
    }

    /// <summary>
    ///     Summarizes the spans per thread, the busiest first. Spans that overlap on a thread, for example a group and its systems, count once.
    /// </summary>
    private static ThreadActivity[] AnalyzeThreads(TraceEvent[] events, long windowTicks)
    {
        return events
            .GroupBy(e => e.ThreadId)
            .Select(group =>
            {
                var ordered = group.OrderBy(e => e.StartTimestamp).ToArray();
                var cores = ordered.Select(e => e.Core).Where(core => core >= 0).ToArray();
                var busy = UnionTicks(ordered);

                return new ThreadActivity(
                    group.Key,
                    ordered[0].ThreadName,
                    StopwatchTime.ToTimeSpan(busy),
                    Ratio(busy, windowTicks),
                    ordered.Length,
                    cores.Distinct().Count(),
                    CountChanges(cores));
            })
            .OrderByDescending(thread => thread.Busy)
            .ThenBy(thread => thread.ThreadId)
            .ToArray();
    }

    /// <summary>
    ///     Summarizes the spans per logical processor, the busiest first, leaving out spans whose processor is unknown.
    /// </summary>
    private static CoreActivity[] AnalyzeCores(TraceEvent[] events, long windowTicks)
    {
        return events
            .Where(e => e.Core >= 0)
            .GroupBy(e => e.Core)
            .Select(group =>
            {
                var busy = UnionTicks(group.OrderBy(e => e.StartTimestamp).ToArray());
                return new CoreActivity(group.Key, StopwatchTime.ToTimeSpan(busy), Ratio(busy, windowTicks), group.Count());
            })
            .OrderByDescending(core => core.Busy)
            .ThenBy(core => core.Core)
            .ToArray();
    }

    /// <summary>
    ///     Adds up the time covered by spans sorted by start, spans that overlap, for example a group and its systems, count once.
    /// </summary>
    private static long UnionTicks(TraceEvent[] sortedByStart)
    {
        var total = 0L;
        var coveredUntil = long.MinValue;

        foreach (var span in sortedByStart)
        {
            var start = Math.Max(span.StartTimestamp, coveredUntil);
            if (span.EndTimestamp > start)
            {
                total += span.EndTimestamp - start;
            }

            coveredUntil = Math.Max(coveredUntil, span.EndTimestamp);
        }

        return total;
    }

    /// <summary>
    ///     Counts how often consecutive processors differ, which is how often the thread was moved by the scheduler of the operating system.
    /// </summary>
    private static int CountChanges(int[] cores)
    {
        var changes = 0;
        for (var index = 1; index < cores.Length; index++)
        {
            changes += cores[index] != cores[index - 1] ? 1 : 0;
        }

        return changes;
    }

    /// <summary>
    ///     The busiest thread divided by the average one, zero if no thread did any work.
    /// </summary>
    private static double LoadImbalance(ThreadActivity[] threads)
    {
        if (threads.Length == 0)
        {
            return 0;
        }

        var average = threads.Average(thread => (double)thread.Busy.Ticks);
        return average == 0 ? 0 : threads.Max(thread => thread.Busy.Ticks) / average;
    }

    /// <summary>
    ///     The share of the window that was busy, capped at one because of rounding at the borders.
    /// </summary>
    private static double Ratio(long busyTicks, long windowTicks)
    {
        return windowTicks == 0 ? 0 : Math.Min(1d, (double)busyTicks / windowTicks);
    }
}

/// <summary>
///     The <see cref="ThreadActivity"/> record
///     tells how busy one thread was.
/// </summary>
/// <param name="ThreadId">The managed id of the thread.</param>
/// <param name="ThreadName">The name of the thread, <c>null</c> if it has none.</param>
/// <param name="Busy">How long the thread was running traced work. Nested spans count once.</param>
/// <param name="Utilization">The share of the window the thread was busy, from zero to one.</param>
/// <param name="EventCount">The amount of spans.</param>
/// <param name="DistinctCores">On how many different logical processors the thread was seen.</param>
/// <param name="CoreMigrations">How often consecutive spans of the thread were on different processors.</param>
public sealed record ThreadActivity(
    int ThreadId,
    string? ThreadName,
    TimeSpan Busy,
    double Utilization,
    int EventCount,
    int DistinctCores,
    int CoreMigrations);

/// <summary>
///     The <see cref="CoreActivity"/> record
///     tells how busy one logical processor was with traced work.
/// </summary>
/// <param name="Core">The id of the logical processor.</param>
/// <param name="Busy">How long it was running traced work. Nested spans count once.</param>
/// <param name="Utilization">The share of the window it was busy, from zero to one.</param>
/// <param name="EventCount">The amount of spans that ended on it.</param>
public sealed record CoreActivity(int Core, TimeSpan Busy, double Utilization, int EventCount);

/// <summary>
///     The <see cref="TraceAnalysis"/> record
///     sums up how well traced work was spread over threads and processors.
/// </summary>
/// <param name="Window">The time that was looked at.</param>
/// <param name="TotalWork">The busy time of all threads added up.</param>
/// <param name="Parallelism">How many threads were busy on average, so <see cref="TotalWork"/> divided by <see cref="Window"/>.</param>
/// <param name="LoadImbalance">The busiest thread divided by the average thread. One is a perfect balance, higher means some threads wait for others.</param>
/// <param name="Threads">The activity per thread, the busiest first.</param>
/// <param name="Cores">The activity per logical processor, the busiest first. Empty if the platform does not tell the processor.</param>
public sealed record TraceAnalysis(
    TimeSpan Window,
    TimeSpan TotalWork,
    double Parallelism,
    double LoadImbalance,
    IReadOnlyList<ThreadActivity> Threads,
    IReadOnlyList<CoreActivity> Cores);
