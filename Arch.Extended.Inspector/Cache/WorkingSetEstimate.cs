namespace Arch.Extended.Inspector.Cache;

/// <summary>
///     The <see cref="WorkingSetEstimate"/> record
///     is the estimated amount of memory a query reads and writes when it runs over a world once.
/// </summary>
/// <remarks>
///     This is a model and not a measurement. It ignores prefetching, other threads and whatever else shares the cache.
/// </remarks>
/// <param name="MatchedArchetypeCount">The amount of archetypes the query matches.</param>
/// <param name="MatchedEntityCount">The amount of entities in those archetypes.</param>
/// <param name="BytesPerEntity">The bytes of the accessed components of one entity, averaged over all matched entities.</param>
/// <param name="TotalBytes">The bytes touched in total.</param>
/// <param name="Level">The smallest <see cref="CacheLevel"/> the total fits into, so where the data stays between two runs.</param>
public sealed record WorkingSetEstimate(
    int MatchedArchetypeCount,
    long MatchedEntityCount,
    int BytesPerEntity,
    long TotalBytes,
    CacheLevel Level);
