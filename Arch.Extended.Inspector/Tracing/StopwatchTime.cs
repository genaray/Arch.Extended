using System.Diagnostics;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     Converts <see cref="Stopwatch"/> ticks into time.
/// </summary>
internal static class StopwatchTime
{
    private const double MicrosecondsPerSecond = 1_000_000d;

    private static readonly double TicksToTimeSpan = (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;

    /// <summary>
    ///     Converts a difference of <see cref="Stopwatch.GetTimestamp"/> values.
    /// </summary>
    /// <param name="stopwatchTicks">The difference.</param>
    /// <returns>The <see cref="TimeSpan"/>.</returns>
    public static TimeSpan ToTimeSpan(long stopwatchTicks)
    {
        return TimeSpan.FromTicks((long)(stopwatchTicks * TicksToTimeSpan));
    }

    /// <summary>
    ///     Converts a difference of <see cref="Stopwatch.GetTimestamp"/> values into microseconds.
    /// </summary>
    /// <param name="stopwatchTicks">The difference.</param>
    /// <returns>The microseconds.</returns>
    public static double ToMicroseconds(long stopwatchTicks)
    {
        return stopwatchTicks * MicrosecondsPerSecond / Stopwatch.Frequency;
    }

    /// <summary>
    ///     Converts a <see cref="TimeSpan"/> into <see cref="Stopwatch"/> ticks.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The ticks.</returns>
    public static long ToStopwatchTicks(TimeSpan time)
    {
        return (long)(time.Ticks / TicksToTimeSpan);
    }
}
