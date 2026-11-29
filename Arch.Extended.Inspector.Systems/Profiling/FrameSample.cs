using System.Collections.Concurrent;
using System.Diagnostics;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="FrameSample"/> record
///     tells how one frame of the game went: how long it took, and what each system contributed.
/// </summary>
/// <param name="EndTimestamp">When the frame ended, in <see cref="Stopwatch"/> ticks, the clock of the execution trace.</param>
/// <param name="At">When the frame ended.</param>
/// <param name="Interval">The time from the end of the frame before to the end of this one. It includes everything the game does, drawing and waiting for the display as well.</param>
/// <param name="SystemTimes">How long each system ran in the frame, all phases added up. The position of a value is the position of the system in <see cref="FrameReport.Systems"/>, a system that was added later has no value in older frames.</param>
public sealed record FrameSample(long EndTimestamp, DateTimeOffset At, TimeSpan Interval, TimeSpan[] SystemTimes)
{
    /// <summary>
    ///     How long the systems worked in the frame.
    /// </summary>
    public TimeSpan Work => TimeSpan.FromTicks(SystemTimes.Sum(time => time.Ticks));
}

/// <summary>
///     The <see cref="FrameReport"/> record
///     bundles the latest frames with the names of the systems their times belong to.
/// </summary>
/// <param name="Systems">The names of the systems.</param>
/// <param name="Frames">The latest frames, the oldest first.</param>
public sealed record FrameReport(IReadOnlyList<string> Systems, IReadOnlyList<FrameSample> Frames)
{
    /// <summary>
    ///     A report without any frame.
    /// </summary>
    public static FrameReport Empty { get; } = new(Array.Empty<string>(), Array.Empty<FrameSample>());
}

/// <summary>
///     The <see cref="FrameRecorder"/> class
///     adds up how long each system ran until the frame ends. Systems report from any thread, the frame is ended on the game thread, when no system runs.
/// </summary>
internal sealed class FrameRecorder
{
    /// <summary>
    ///     How many systems are told apart. Systems beyond that are not part of the frames, which only costs the detail.
    /// </summary>
    public const int MaxSystems = 128;

    private readonly long[] _ticks = new long[MaxSystems];
    private readonly string[] _names = new string[MaxSystems];
    private readonly ConcurrentDictionary<string, int> _slots = new(StringComparer.Ordinal);
    private readonly object _registration = new();

    private int _count;

    /// <summary>
    ///     The names of the systems so far, in the order they were registered in.
    /// </summary>
    public IReadOnlyList<string> Systems
    {
        get
        {
            lock (_registration)
            {
                return _names.Take(_count).ToArray();
            }
        }
    }

    /// <summary>
    ///     Gives a system its place in the frames.
    /// </summary>
    /// <param name="name">The name of the system.</param>
    /// <returns>The place, <c>-1</c> if there is no room for more systems.</returns>
    public int Register(string name)
    {
        if (_slots.TryGetValue(name, out var known))
        {
            return known;
        }

        lock (_registration)
        {
            if (_slots.TryGetValue(name, out known))
            {
                return known;
            }

            if (_count == MaxSystems)
            {
                return -1;
            }

            _names[_count] = name;
            _slots[name] = _count;
            return _count++;
        }
    }

    /// <summary>
    ///     Adds time to a system in the current frame.
    /// </summary>
    /// <param name="slot">The place the system got from <see cref="Register"/>, negative places are ignored.</param>
    /// <param name="elapsed">How long a phase of the system took.</param>
    public void Add(int slot, TimeSpan elapsed)
    {
        if (slot >= 0)
        {
            Interlocked.Add(ref _ticks[slot], elapsed.Ticks);
        }
    }

    /// <summary>
    ///     Ends the current frame and starts the next one.
    /// </summary>
    /// <param name="interval">How long the frame took.</param>
    /// <returns>The <see cref="FrameSample"/>.</returns>
    public FrameSample EndFrame(TimeSpan interval)
    {
        int count;
        lock (_registration)
        {
            count = _count;
        }

        var times = new TimeSpan[count];
        for (var slot = 0; slot < count; slot++)
        {
            times[slot] = TimeSpan.FromTicks(Interlocked.Exchange(ref _ticks[slot], 0));
        }

        return new FrameSample(Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow, interval, times);
    }
}
