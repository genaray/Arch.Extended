using System.Threading;

namespace Arch.Extended.Inspector.Tracing;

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
