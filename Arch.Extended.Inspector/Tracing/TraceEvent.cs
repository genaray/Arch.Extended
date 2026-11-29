using System.Diagnostics;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="TraceEvent"/> struct
///     is one span of work that ran on one thread, for example one system or one job.
/// </summary>
public readonly struct TraceEvent
{
    /// <summary>
    ///     Creates a new <see cref="TraceEvent"/>.
    /// </summary>
    /// <param name="name">What ran.</param>
    /// <param name="threadId">The managed id of the thread it ran on.</param>
    /// <param name="threadName">The name of that thread, <c>null</c> if it has none.</param>
    /// <param name="core">The logical processor the thread was on when the span ended, <c>-1</c> if unknown.</param>
    /// <param name="startTimestamp">The <see cref="Stopwatch.GetTimestamp"/> value at the start.</param>
    /// <param name="endTimestamp">The <see cref="Stopwatch.GetTimestamp"/> value at the end.</param>
    public TraceEvent(string name, int threadId, string? threadName, int core, long startTimestamp, long endTimestamp)
    {
        Name = name;
        ThreadId = threadId;
        ThreadName = threadName;
        Core = core;
        StartTimestamp = startTimestamp;
        EndTimestamp = endTimestamp;
    }

    /// <summary>
    ///     What ran.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     The managed id of the thread it ran on.
    /// </summary>
    public int ThreadId { get; }

    /// <summary>
    ///     The name of that thread, <c>null</c> if it has none.
    /// </summary>
    public string? ThreadName { get; }

    /// <summary>
    ///     The logical processor the thread was on when the span ended, <c>-1</c> if unknown.
    ///     A thread can move between processors while it runs, so this is a sample and not a guarantee for the whole span.
    /// </summary>
    public int Core { get; }

    /// <summary>
    ///     The <see cref="Stopwatch.GetTimestamp"/> value at the start.
    /// </summary>
    public long StartTimestamp { get; }

    /// <summary>
    ///     The <see cref="Stopwatch.GetTimestamp"/> value at the end.
    /// </summary>
    public long EndTimestamp { get; }

    /// <summary>
    ///     How long the span took.
    /// </summary>
    public TimeSpan Duration => StopwatchTime.ToTimeSpan(EndTimestamp - StartTimestamp);
}
