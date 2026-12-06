namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="MovementMode"/> enum
///     lists the ways the <see cref="MovementSystem"/> can move the particles. They all do the same, which makes them comparable:
///     the further down the list, the more of what the hardware offers is used.
/// </summary>
public enum MovementMode
{
    /// <summary>
    ///     An Arch query that calls a delegate for each entity, the most convenient way to write a query by hand.
    /// </summary>
    DelegateQuery,

    /// <summary>
    ///     A query the source generator wrote for a method marked with <c>[Query]</c>: the method is called from a loop over the chunks, and the compiler inlines it.
    /// </summary>
    GeneratedQuery,

    /// <summary>
    ///     The same generated query, with <c>[Query(Parallel = true)]</c>, spread over all cores.
    /// </summary>
    GeneratedParallelQuery,

    /// <summary>
    ///     A chunk query written by hand that hands whole chunks to the job, which adds up eight or more floats with a single instruction.
    /// </summary>
    SimdChunkQuery
}
