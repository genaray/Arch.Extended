namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ArchetypeSnapshot"/> record
///     describes how much memory one archetype occupies at the moment the snapshot was taken.
/// </summary>
/// <remarks>
///     All byte values count the payload of the chunks, which is the entity handles and the component arrays.
/// </remarks>
/// <param name="Index">The position of the archetype inside its world.</param>
/// <param name="Components">The component types of the archetype.</param>
/// <param name="EntityCount">The amount of entities stored.</param>
/// <param name="EntityCapacity">The amount of entities that fit into the allocated chunks.</param>
/// <param name="ChunkCount">The amount of allocated chunks.</param>
/// <param name="FullChunkCount">The amount of chunks without a free slot.</param>
/// <param name="EmptyChunkCount">The amount of chunks without any entity.</param>
/// <param name="BytesPerEntity">The bytes one entity occupies, its handle plus all its components.</param>
/// <param name="Version">How often the archetype changed structurally since it exists. Every entity that is created, destroyed or moved in or out counts once.</param>
/// <param name="ChunkSizeBytes">The size Arch gives each chunk of this archetype.</param>
/// <param name="EntitiesPerChunk">The amount of entities Arch fits into each chunk.</param>
/// <param name="ChunkEntityCounts">How many entities each chunk holds, in the order of the chunks. Empty if it was not captured.</param>
public sealed record ArchetypeSnapshot(
    int Index,
    IReadOnlyList<ComponentInfo> Components,
    int EntityCount,
    int EntityCapacity,
    int ChunkCount,
    int FullChunkCount,
    int EmptyChunkCount,
    int BytesPerEntity,
    long Version = 0,
    int ChunkSizeBytes = 0,
    int EntitiesPerChunk = 0,
    IReadOnlyList<int>? ChunkEntityCounts = null)
{
    /// <summary>
    ///     How many entities each chunk holds, in the order of the chunks. A chunk that is not full is a gap in memory, the entities of the others are read in one go.
    /// </summary>
    public IReadOnlyList<int> ChunkEntityCounts { get; init; } = ChunkEntityCounts ?? Array.Empty<int>();

    /// <summary>
    ///     Identifies the archetype by its components, independent of its position in the world. Computed on every call.
    /// </summary>
    public string Key => string.Join(",", Components.Select(component => component.Id).OrderBy(id => id));

    /// <summary>
    ///     The bytes allocated by all chunks.
    /// </summary>
    public long AllocatedBytes => (long)EntityCapacity * BytesPerEntity;

    /// <summary>
    ///     The bytes occupied by entities.
    /// </summary>
    public long UsedBytes => (long)EntityCount * BytesPerEntity;

    /// <summary>
    ///     The allocated bytes that currently hold no entity.
    /// </summary>
    public long WastedBytes => AllocatedBytes - UsedBytes;

    /// <summary>
    ///     How much of the allocated memory is used, from zero to one. An archetype without chunks counts as fully used.
    /// </summary>
    public double FillRatio => EntityCapacity == 0 ? 1d : (double)EntityCount / EntityCapacity;

    /// <summary>
    ///     A readable name made of the component names.
    /// </summary>
    public string Label => string.Join(" + ", Components.Select(component => component.Name));

    /// <summary>
    ///     Checks if the archetype has a component.
    /// </summary>
    /// <param name="type">The component type.</param>
    /// <returns><c>true</c> if the archetype stores it.</returns>
    public bool Has(Type type)
    {
        for (var index = 0; index < Components.Count; index++)
        {
            if (Components[index].Type == type)
            {
                return true;
            }
        }

        return false;
    }
}
