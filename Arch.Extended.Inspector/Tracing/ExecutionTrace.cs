using System.Diagnostics;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="ExecutionTrace"/> class
///     records which work ran on which thread and processor and for how long, for example systems or jobs of the <c>JobScheduler</c>.
/// </summary>
/// <remarks>
///     Every thread writes into its own ring buffer without locks, so recording costs a few nanoseconds and threads never wait for each other or for a reader.
///     Each thread keeps the latest spans only, older ones are overwritten.
/// </remarks>
public sealed class ExecutionTrace
{
    /// <summary>
    ///     The default amount of spans each thread keeps.
    /// </summary>
    public const int DefaultCapacityPerThread = 4096;

    private readonly int _capacityPerThread;
    private readonly ThreadLocal<ThreadTraceBuffer> _buffers;

    private long _clearedAt;

    /// <summary>
    ///     Creates a new <see cref="ExecutionTrace"/>.
    /// </summary>
    /// <param name="capacityPerThread">The amount of spans each thread keeps, rounded up to a power of two.</param>
    public ExecutionTrace(int capacityPerThread = DefaultCapacityPerThread)
    {
        if (capacityPerThread <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacityPerThread), capacityPerThread, "The capacity must be greater than zero.");
        }

        _capacityPerThread = capacityPerThread;
        _buffers = new ThreadLocal<ThreadTraceBuffer>(() => new ThreadTraceBuffer(_capacityPerThread), trackAllValues: true);
    }

    /// <summary>
    ///     If spans are recorded. Turn it off to make <see cref="Record(string, long, long)"/> do nothing.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     The current time in the unit of <see cref="TraceEvent.StartTimestamp"/>.
    /// </summary>
    /// <returns>The timestamp.</returns>
    public static long GetTimestamp()
    {
        return Stopwatch.GetTimestamp();
    }

    /// <summary>
    ///     Starts a span which ends when the returned scope is disposed.
    /// </summary>
    /// <param name="name">What runs.</param>
    /// <returns>The <see cref="TraceScope"/>, use it in a <c>using</c>.</returns>
    public TraceScope Begin(string name)
    {
        return new TraceScope(this, name, GetTimestamp());
    }

    /// <summary>
    ///     Records a span that ran on the current thread and ended just now.
    /// </summary>
    /// <param name="name">What ran.</param>
    /// <param name="startTimestamp">The <see cref="GetTimestamp"/> value at its start.</param>
    public void Record(string name, long startTimestamp)
    {
        Record(name, startTimestamp, GetTimestamp());
    }

    /// <summary>
    ///     Records a span that ran on the current thread, ended just now and took <paramref name="elapsed"/>.
    ///     Useful if only the duration is known, for example in a callback.
    /// </summary>
    /// <param name="name">What ran.</param>
    /// <param name="elapsed">How long it took.</param>
    public void RecordElapsed(string name, TimeSpan elapsed)
    {
        var end = GetTimestamp();
        Record(name, end - StopwatchTime.ToStopwatchTicks(elapsed), end);
    }

    /// <summary>
    ///     Records a span that ran on the current thread.
    /// </summary>
    /// <param name="name">What ran.</param>
    /// <param name="startTimestamp">The <see cref="GetTimestamp"/> value at its start.</param>
    /// <param name="endTimestamp">The <see cref="GetTimestamp"/> value at its end.</param>
    public void Record(string name, long startTimestamp, long endTimestamp)
    {
        if (!Enabled)
        {
            return;
        }

        _buffers.Value!.Write(name, CurrentCore.Get(), startTimestamp, endTimestamp);
    }

    /// <summary>
    ///     Forgets everything recorded so far.
    /// </summary>
    public void Clear()
    {
        Volatile.Write(ref _clearedAt, GetTimestamp());
    }

    /// <summary>
    ///     Copies the recorded spans of all threads.
    /// </summary>
    /// <returns>The spans, ordered by their start.</returns>
    public IReadOnlyList<TraceEvent> Capture()
    {
        return Capture(Volatile.Read(ref _clearedAt));
    }

    /// <summary>
    ///     Copies the spans of all threads that ended after a timestamp.
    /// </summary>
    /// <param name="endedAfter">The <see cref="GetTimestamp"/> value, earlier spans are left out.</param>
    /// <returns>The spans, ordered by their start.</returns>
    public IReadOnlyList<TraceEvent> Capture(long endedAfter)
    {
        var results = new List<TraceEvent>();
        var threshold = Math.Max(endedAfter, Volatile.Read(ref _clearedAt));

        foreach (var buffer in _buffers.Values)
        {
            buffer.CopyTo(threshold, results);
        }

        results.Sort((left, right) => left.StartTimestamp.CompareTo(right.StartTimestamp));
        return results;
    }
}
