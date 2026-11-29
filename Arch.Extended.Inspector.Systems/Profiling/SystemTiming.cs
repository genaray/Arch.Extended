using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemTiming"/> record
///     tells how long one phase of one system took so far.
/// </summary>
/// <param name="Name">The name of the system, see <see cref="SystemNames"/>.</param>
/// <param name="SystemType">The type of the system.</param>
/// <param name="Phase">The <see cref="SystemPhase"/>.</param>
/// <param name="Count">How often the phase ran.</param>
/// <param name="Total">The time of all runs added up.</param>
/// <param name="Mean">The average duration.</param>
/// <param name="Min">The shortest duration.</param>
/// <param name="Max">The longest duration.</param>
/// <param name="Last">The duration of the latest run.</param>
/// <param name="P50">The estimated median.</param>
/// <param name="P95">The estimated 95th percentile.</param>
/// <param name="P99">The estimated 99th percentile.</param>
/// <param name="Runs">What the runs did besides taking time, see <see cref="RunStatistics"/>.</param>
public sealed record SystemTiming(
    string Name,
    Type SystemType,
    SystemPhase Phase,
    long Count,
    TimeSpan Total,
    TimeSpan Mean,
    TimeSpan Min,
    TimeSpan Max,
    TimeSpan Last,
    TimeSpan P50,
    TimeSpan P95,
    TimeSpan P99,
    RunStatistics? Runs = null)
{
    /// <summary>
    ///     What the runs did besides taking time. Empty if nothing was measured.
    /// </summary>
    public RunStatistics Runs { get; init; } = Runs ?? RunStatistics.None;
}

/// <summary>
///     The <see cref="RunStatistics"/> record
///     tells what the runs of a system phase did to the memory and to the world, apart from taking time.
/// </summary>
/// <param name="Measured">How many runs were measured. Runs that began before the profiler was attached are not.</param>
/// <param name="AllocatedTotal">The bytes allocated by all measured runs, on the thread that ran the system.</param>
/// <param name="AllocatedLast">The bytes allocated by the latest measured run.</param>
/// <param name="AllocatedMax">The most bytes a single run allocated.</param>
/// <param name="RunsWithCollection">In how many measured runs the garbage collector ran meanwhile.</param>
/// <param name="ChangesTotal">How many entities the system created, destroyed or moved to another archetype, while it ran and when its commands were applied.</param>
public sealed record RunStatistics(
    long Measured,
    long AllocatedTotal,
    long AllocatedLast,
    long AllocatedMax,
    long RunsWithCollection,
    long ChangesTotal)
{
    /// <summary>
    ///     Statistics of a system that was not measured.
    /// </summary>
    public static RunStatistics None { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>
    ///     The bytes a run allocated on average.
    /// </summary>
    public double AllocatedMean => Measured == 0 ? 0 : (double)AllocatedTotal / Measured;

    /// <summary>
    ///     How many entities a run created, destroyed or moved on average.
    /// </summary>
    public double ChangesMean => Measured == 0 ? 0 : (double)ChangesTotal / Measured;
}

/// <summary>
///     The <see cref="RunMeasurement"/> struct
///     tells what one run of a system phase did besides taking time: how much memory it allocated and whether the garbage collector ran meanwhile.
/// </summary>
/// <param name="AllocatedBytes">The bytes the thread that ran the system allocated during the run. Allocations on other threads, for example by jobs the system started, are not included.</param>
/// <param name="Gen0">How many generation 0 collections happened in the process during the run.</param>
/// <param name="Gen1">How many generation 1 collections happened in the process during the run.</param>
/// <param name="Gen2">How many generation 2 collections happened in the process during the run.</param>
/// <param name="StructuralChanges">How many entities were created, destroyed or moved to another archetype in the world during the run, by any thread.</param>
public readonly record struct RunMeasurement(long AllocatedBytes, int Gen0, int Gen1, int Gen2, long StructuralChanges = 0)
{
    /// <summary>
    ///     <c>true</c> if the garbage collector ran during the run. It does not have to be the run's own garbage, but it is what makes a run slow.
    /// </summary>
    public bool HadCollection => Gen0 + Gen1 + Gen2 > 0;
}
