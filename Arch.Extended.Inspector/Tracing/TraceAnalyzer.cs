namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="TraceAnalyzer"/> class
///     turns the spans of an <see cref="ExecutionTrace"/> into a <see cref="TraceAnalysis"/>.
/// </summary>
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
        var clipped = events
            .Where(e => e.EndTimestamp > windowStart && e.StartTimestamp < windowEnd)
            .Select(e => new TraceEvent(
                e.Name,
                e.ThreadId,
                e.ThreadName,
                e.Core,
                Math.Max(e.StartTimestamp, windowStart),
                Math.Min(e.EndTimestamp, windowEnd)))
            .ToArray();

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
