namespace Arch.Extended.Inspector.Cache;

/// <summary>
///     The <see cref="WorkingSetEstimator"/> class
///     estimates how much memory a query touches and where that memory has to come from.
/// </summary>
/// <remarks>
///     Arch stores every component in its own array, so a query only loads the components it accesses and never the others of the entity.
///     The estimate therefore counts only the accessed components.
/// </remarks>
public sealed class WorkingSetEstimator
{
    private readonly CacheTopology _topology;

    /// <summary>
    ///     Creates a new <see cref="WorkingSetEstimator"/>.
    /// </summary>
    /// <param name="topology">The <see cref="CacheTopology"/> to judge against, or <c>null</c> for <see cref="CacheTopology.Default"/>.</param>
    public WorkingSetEstimator(CacheTopology? topology = null)
    {
        _topology = topology ?? CacheTopology.Default;
    }

    /// <summary>
    ///     Estimates the working set of a query.
    /// </summary>
    /// <param name="snapshot">The <see cref="WorldSnapshot"/> to run the query on.</param>
    /// <param name="filter">The <see cref="ComponentFilter"/> that selects the archetypes.</param>
    /// <param name="accessed">The component types the query reads or writes.</param>
    /// <returns>The <see cref="WorkingSetEstimate"/>.</returns>
    public WorkingSetEstimate Estimate(WorldSnapshot snapshot, ComponentFilter filter, IReadOnlyCollection<Type> accessed)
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
        return new WorkingSetEstimate(archetypeCount, entityCount, bytesPerEntity, totalBytes, _topology.Fit(totalBytes));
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
