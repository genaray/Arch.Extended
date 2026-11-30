namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="GcSnapshot"/> record
///     tells what the garbage collector did until now. The values count from the start of the process and are for the whole process.
/// </summary>
/// <param name="HeapBytes">The bytes the managed heap occupies, without waiting for a collection to measure it.</param>
/// <param name="Gen0">How many collections of generation 0 ran. A collection of an older generation counts for the younger ones as well.</param>
/// <param name="Gen1">How many collections of generation 1 ran.</param>
/// <param name="Gen2">How many collections of generation 2 ran.</param>
/// <param name="PauseTime">How long the game was stopped by collections, <see cref="TimeSpan.Zero"/> if the runtime does not tell.</param>
public readonly record struct GcSnapshot(long HeapBytes, int Gen0, int Gen1, int Gen2, TimeSpan PauseTime)
{
    /// <summary>
    ///     Reads what the garbage collector did until now.
    /// </summary>
    /// <returns>The new <see cref="GcSnapshot"/>.</returns>
    public static GcSnapshot Capture()
    {
        return new GcSnapshot(GC.GetTotalMemory(false), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), TotalPauseTime());
    }

    /// <summary>
    ///     What happened between an earlier snapshot and this one.
    /// </summary>
    /// <param name="previous">The earlier <see cref="GcSnapshot"/>.</param>
    /// <returns>The <see cref="GcActivity"/>, with every collection counted once, for the oldest generation it cleaned.</returns>
    public GcActivity Since(GcSnapshot previous)
    {
        var gen2 = Math.Max(0, Gen2 - previous.Gen2);
        var gen1 = Math.Max(0, Gen1 - previous.Gen1 - gen2);
        var gen0 = Math.Max(0, Gen0 - previous.Gen0 - gen1 - gen2);

        return new GcActivity(gen0, gen1, gen2, PauseTime > previous.PauseTime ? PauseTime - previous.PauseTime : TimeSpan.Zero);
    }

    /// <summary>
    ///     The time the game was stopped by collections. The runtime only tells it from .NET 7 on, older targets report zero.
    /// </summary>
    private static TimeSpan TotalPauseTime()
    {
#if NET7_0_OR_GREATER
        return GC.GetTotalPauseDuration();
#else
        return TimeSpan.Zero;
#endif
    }
}

/// <summary>
///     The <see cref="GcActivity"/> record
///     tells how often and how long the garbage collector ran during a period.
/// </summary>
/// <param name="Gen0">How many collections cleaned only generation 0.</param>
/// <param name="Gen1">How many collections cleaned generation 1 as well.</param>
/// <param name="Gen2">How many collections cleaned everything.</param>
/// <param name="Pause">How long the game was stopped.</param>
public readonly record struct GcActivity(int Gen0, int Gen1, int Gen2, TimeSpan Pause)
{
    /// <summary>
    ///     All collections together.
    /// </summary>
    public int Collections => Gen0 + Gen1 + Gen2;
}
