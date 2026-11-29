namespace Arch.Extended.Inspector.Tracing;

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
