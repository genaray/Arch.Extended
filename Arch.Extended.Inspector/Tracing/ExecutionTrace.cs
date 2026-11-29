using System.Diagnostics;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="ExecutionTrace"/> class
///     records which work ran on which thread and processor and for how long, for example systems or jobs of the <c>JobScheduler</c>.
/// </summary>
/// <remarks>
///     Every thread writes into its own ring buffer without locks, so recording costs a few nanoseconds and threads never wait for each other or for a reader.
///     Each thread keeps the latest spans only, older ones are overwritten.
///     How it fits together: <see cref="Begin"/> or <see cref="Record(string, long)"/> write a span into the <see cref="ThreadTraceBuffer"/> of the calling thread,
///     <see cref="Capture()"/> copies the spans of all threads, sorted by start, as <see cref="TraceEvent"/>s. What is done with them lies in other files:
///     <see cref="TraceAnalyzer"/> measures how work spread over threads, <see cref="ChromeTraceExporter"/> writes a file for a trace viewer,
///     and <see cref="JobSchedulerTracing"/> records the jobs of the <c>JobScheduler</c>.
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

        _buffers.Value!.Write(name, GetCurrentCore(), startTimestamp, endTimestamp);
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

    /// <summary>
    ///     Reads the logical processor the current thread runs on.
    /// </summary>
    /// <returns>The id, or <c>-1</c> if the platform does not tell.</returns>
    private static int GetCurrentCore()
    {
#if NET6_0_OR_GREATER
        return Thread.GetCurrentProcessorId();
#else
        return -1;
#endif
    }
}

/// <summary>
///     The <see cref="TraceScope"/> struct
///     records a span into an <see cref="ExecutionTrace"/> when it is disposed.
/// </summary>
public readonly struct TraceScope : IDisposable
{
    private readonly ExecutionTrace _trace;
    private readonly string _name;
    private readonly long _start;

    /// <summary>
    ///     Creates a scope. Use <see cref="ExecutionTrace.Begin"/> instead.
    /// </summary>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">What runs.</param>
    /// <param name="start">The timestamp of the start.</param>
    internal TraceScope(ExecutionTrace trace, string name, long start)
    {
        _trace = trace;
        _name = name;
        _start = start;
    }

    /// <summary>
    ///     Ends the span.
    /// </summary>
    public void Dispose()
    {
        _trace.Record(_name, _start);
    }
}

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

/// <summary>
///     The <see cref="ThreadTraceBuffer"/> class
///     is the ring buffer one thread records its spans into. Only the owning thread writes, any thread can read.
/// </summary>
/// <remarks>
///     Each slot is guarded by a sequence number which is odd while the slot is written. A reader that sees a changing or odd number skips the slot,
///     so the writing thread never waits for a reader and a reader never sees half a span.
/// </remarks>
internal sealed class ThreadTraceBuffer
{
    private readonly Slot[] _slots;
    private readonly int _mask;
    private long _written;

    /// <summary>
    ///     Creates a new <see cref="ThreadTraceBuffer"/> for the current thread.
    /// </summary>
    /// <param name="capacity">The amount of spans to keep, rounded up to a power of two.</param>
    public ThreadTraceBuffer(int capacity)
    {
        var size = 1;
        while (size < capacity)
        {
            size <<= 1;
        }

        _slots = new Slot[size];
        _mask = size - 1;
        ThreadId = Environment.CurrentManagedThreadId;
        ThreadName = Thread.CurrentThread.Name;
    }

    /// <summary>
    ///     The managed id of the owning thread.
    /// </summary>
    public int ThreadId { get; }

    /// <summary>
    ///     The name of the owning thread when the buffer was created.
    /// </summary>
    public string? ThreadName { get; }

    /// <summary>
    ///     Records a span. Must only be called by the owning thread.
    /// </summary>
    /// <param name="name">What ran.</param>
    /// <param name="core">The logical processor, <c>-1</c> if unknown.</param>
    /// <param name="start">The start timestamp.</param>
    /// <param name="end">The end timestamp.</param>
    public void Write(string name, int core, long start, long end)
    {
        var index = _written;
        ref var slot = ref _slots[(int)(index & _mask)];

        // The full fence of Increment keeps the data writes from moving in front of it, the release of Write keeps them from moving behind it.
        Interlocked.Increment(ref slot.Sequence);
        slot.Index = index;
        slot.Name = name;
        slot.Core = core;
        slot.Start = start;
        slot.End = end;
        Volatile.Write(ref slot.Sequence, slot.Sequence + 1);

        Volatile.Write(ref _written, index + 1);
    }

    /// <summary>
    ///     Copies the spans that are still in the buffer and ended after a timestamp.
    /// </summary>
    /// <param name="endedAfter">Spans that ended before this timestamp are skipped.</param>
    /// <param name="results">The list the spans are added to.</param>
    public void CopyTo(long endedAfter, List<TraceEvent> results)
    {
        var written = Volatile.Read(ref _written);
        var first = Math.Max(0, written - _slots.Length);

        for (var index = first; index < written; index++)
        {
            if (TryRead(index, out var name, out var core, out var start, out var end) && end >= endedAfter)
            {
                results.Add(new TraceEvent(name, ThreadId, ThreadName, core, start, end));
            }
        }
    }

    /// <summary>
    ///     Reads a span consistently. Returns <c>false</c> if the slot is being written, was rewritten while reading or no longer holds the span with this index, which the caller skips.
    /// </summary>
    private bool TryRead(long index, out string name, out int core, out long start, out long end)
    {
        ref var slot = ref _slots[(int)(index & _mask)];
        var before = Volatile.Read(ref slot.Sequence);

        var slotIndex = slot.Index;
        name = slot.Name;
        core = slot.Core;
        start = slot.Start;
        end = slot.End;

        Interlocked.MemoryBarrier();
        var after = Volatile.Read(ref slot.Sequence);

        // Odd means it is being written, a different number means it was written while reading, a different index means the writer lapped this span.
        return before == after && (before & 1) == 0 && slotIndex == index;
    }

    /// <summary>
    ///     One span plus the sequence number and index that let readers detect torn reads.
    /// </summary>
    private struct Slot
    {
        public int Sequence;
        public long Index;
        public string Name;
        public int Core;
        public long Start;
        public long End;
    }
}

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
