namespace Arch.Extended.Inspector.Cache;

/// <summary>
///     The <see cref="QueryMemoryEstimator"/> class
///     estimates how much memory a query touches and where that memory has to come from.
/// </summary>
/// <remarks>
///     Arch stores every component in its own array, so a query only loads the components it accesses and never the others of the entity.
///     The estimate therefore counts only the accessed components.
///     How it fits together: <see cref="Estimate"/> sums up the bytes of the accessed components of every archetype a <see cref="ComponentFilter"/> selects,
///     the <see cref="CacheTopology"/> then tells which <see cref="CacheLevel"/> that total fits into, and everything is returned as a <see cref="QueryMemoryEstimate"/>.
/// </remarks>
public sealed class QueryMemoryEstimator
{
    private readonly CacheTopology _topology;

    /// <summary>
    ///     Creates a new <see cref="QueryMemoryEstimator"/>.
    /// </summary>
    /// <param name="topology">The <see cref="CacheTopology"/> to judge against, or <c>null</c> for <see cref="CacheTopology.Default"/>.</param>
    public QueryMemoryEstimator(CacheTopology? topology = null)
    {
        _topology = topology ?? CacheTopology.Default;
    }

    /// <summary>
    ///     Estimates the working set of a query.
    /// </summary>
    /// <param name="snapshot">The <see cref="WorldSnapshot"/> to run the query on.</param>
    /// <param name="filter">The <see cref="ComponentFilter"/> that selects the archetypes.</param>
    /// <param name="accessed">The component types the query reads or writes.</param>
    /// <returns>The <see cref="QueryMemoryEstimate"/>.</returns>
    public QueryMemoryEstimate Estimate(WorldSnapshot snapshot, ComponentFilter filter, IReadOnlyCollection<Type> accessed)
    {
        var archetypeCount = 0;
        var entityCount = 0L;
        var totalBytes = 0L;

        foreach (var archetype in snapshot.Archetypes)
        {
            if (archetype.EntityCount == 0 || !filter.Matches(archetype))
            {
                continue;
            }

            archetypeCount++;
            entityCount += archetype.EntityCount;
            totalBytes += archetype.EntityCount * (long)AccessedBytes(archetype, accessed);
        }

        var bytesPerEntity = entityCount == 0 ? 0 : (int)(totalBytes / entityCount);
        return new QueryMemoryEstimate(archetypeCount, entityCount, bytesPerEntity, totalBytes, _topology.Fit(totalBytes));
    }

    /// <summary>
    ///     The bytes one entity of an archetype contributes: only the components the query accesses, as every component lives in an array of its own.
    /// </summary>
    private static int AccessedBytes(ArchetypeSnapshot archetype, IReadOnlyCollection<Type> accessed)
    {
        var bytes = 0;

        foreach (var component in archetype.Components)
        {
            if (accessed.Contains(component.Type))
            {
                bytes += component.ByteSize;
            }
        }

        return bytes;
    }
}

/// <summary>
///     The <see cref="QueryMemoryEstimate"/> record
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
public sealed record QueryMemoryEstimate(
    int MatchedArchetypeCount,
    long MatchedEntityCount,
    int BytesPerEntity,
    long TotalBytes,
    CacheLevel Level);

/// <summary>
///     The <see cref="CacheTopology"/> class
///     describes the data cache sizes of a CPU core, the yardstick to judge working sets against.
/// </summary>
/// <remarks>
///     The sizes are not detected, because that is platform specific. Pass the values of the target machine to get meaningful estimates.
/// </remarks>
public sealed class CacheTopology
{
    /// <summary>
    ///     Creates a new <see cref="CacheTopology"/>.
    /// </summary>
    /// <param name="l1DataBytes">The size of the level one data cache.</param>
    /// <param name="l2Bytes">The size of the level two cache.</param>
    /// <param name="l3Bytes">The size of the level three cache.</param>
    /// <exception cref="ArgumentOutOfRangeException">If a size is not positive or a cache is smaller than the previous level.</exception>
    public CacheTopology(long l1DataBytes, long l2Bytes, long l3Bytes)
    {
        if (l1DataBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(l1DataBytes), l1DataBytes, "The L1 size must be greater than zero.");
        }

        if (l2Bytes < l1DataBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(l2Bytes), l2Bytes, "The L2 size must not be smaller than L1.");
        }

        if (l3Bytes < l2Bytes)
        {
            throw new ArgumentOutOfRangeException(nameof(l3Bytes), l3Bytes, "The L3 size must not be smaller than L2.");
        }

        L1DataBytes = l1DataBytes;
        L2Bytes = l2Bytes;
        L3Bytes = l3Bytes;
    }

    /// <summary>
    ///     A typical desktop core: 32 KiB L1, 1 MiB L2 and 32 MiB L3.
    /// </summary>
    public static CacheTopology Default { get; } = new(32 * 1024, 1024 * 1024, 32 * 1024 * 1024);

    /// <summary>
    ///     The size of the level one data cache in bytes.
    /// </summary>
    public long L1DataBytes { get; }

    /// <summary>
    ///     The size of the level two cache in bytes.
    /// </summary>
    public long L2Bytes { get; }

    /// <summary>
    ///     The size of the level three cache in bytes.
    /// </summary>
    public long L3Bytes { get; }

    /// <summary>
    ///     Finds the smallest cache level a working set fits into.
    /// </summary>
    /// <param name="workingSetBytes">The size of the working set in bytes.</param>
    /// <returns>The <see cref="CacheLevel"/>.</returns>
    public CacheLevel Fit(long workingSetBytes)
    {
        if (workingSetBytes <= L1DataBytes)
        {
            return CacheLevel.L1;
        }

        if (workingSetBytes <= L2Bytes)
        {
            return CacheLevel.L2;
        }

        return workingSetBytes <= L3Bytes ? CacheLevel.L3 : CacheLevel.Memory;
    }
}

/// <summary>
///     The <see cref="CacheLevel"/> enum
///     names the smallest level of the memory hierarchy a working set fits into.
/// </summary>
public enum CacheLevel
{
    /// <summary>
    ///     Fits into the level one data cache.
    /// </summary>
    L1 = 1,

    /// <summary>
    ///     Fits into the level two cache.
    /// </summary>
    L2 = 2,

    /// <summary>
    ///     Fits into the level three cache.
    /// </summary>
    L3 = 3,

    /// <summary>
    ///     Does not fit into any cache and is streamed from main memory.
    /// </summary>
    Memory = 4
}
