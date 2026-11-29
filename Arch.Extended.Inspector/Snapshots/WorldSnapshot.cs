namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="WorldSnapshot"/> class
///     is an immutable picture of the memory layout of a world.
///     It does not reference the world anymore, so it can be analyzed and published from any thread.
/// </summary>
public sealed class WorldSnapshot
{
    /// <summary>
    ///     Creates a new <see cref="WorldSnapshot"/>.
    /// </summary>
    /// <param name="worldId">The id of the world.</param>
    /// <param name="capturedAt">The moment the snapshot was taken.</param>
    /// <param name="archetypes">The archetypes of the world.</param>
    /// <param name="components">The component usages of the world.</param>
    /// <param name="baseChunkSizeBytes">The chunk size the world was created with, zero if unknown.</param>
    public WorldSnapshot(
        int worldId,
        DateTimeOffset capturedAt,
        IReadOnlyList<ArchetypeSnapshot> archetypes,
        IReadOnlyList<ComponentUsage> components,
        int baseChunkSizeBytes = 0)
    {
        WorldId = worldId;
        CapturedAt = capturedAt;
        Archetypes = archetypes;
        Components = components;
        BaseChunkSizeBytes = baseChunkSizeBytes;

        foreach (var archetype in archetypes)
        {
            EntityCount += archetype.EntityCount;
            ChunkCount += archetype.ChunkCount;
            AllocatedBytes += archetype.AllocatedBytes;
            UsedBytes += archetype.UsedBytes;
            StructuralChanges += archetype.Version;
        }
    }

    /// <summary>
    ///     The id of the world.
    /// </summary>
    public int WorldId { get; }

    /// <summary>
    ///     The moment the snapshot was taken.
    /// </summary>
    public DateTimeOffset CapturedAt { get; }

    /// <summary>
    ///     The archetypes of the world.
    /// </summary>
    public IReadOnlyList<ArchetypeSnapshot> Archetypes { get; }

    /// <summary>
    ///     The component types used in the world, with the most memory hungry first.
    /// </summary>
    public IReadOnlyList<ComponentUsage> Components { get; }

    /// <summary>
    ///     The chunk size the world was created with, zero if unknown. Archetypes with large components get bigger chunks.
    /// </summary>
    public int BaseChunkSizeBytes { get; }

    /// <summary>
    ///     How many structural changes all archetypes went through so far. It only grows, subtract an earlier value to learn what happened in between.
    /// </summary>
    public long StructuralChanges { get; }

    /// <summary>
    ///     The amount of entities in the world.
    /// </summary>
    public int EntityCount { get; }

    /// <summary>
    ///     The amount of chunks allocated by all archetypes.
    /// </summary>
    public int ChunkCount { get; }

    /// <summary>
    ///     The bytes allocated by all chunks.
    /// </summary>
    public long AllocatedBytes { get; }

    /// <summary>
    ///     The bytes occupied by entities.
    /// </summary>
    public long UsedBytes { get; }

    /// <summary>
    ///     The allocated bytes that currently hold no entity.
    /// </summary>
    public long WastedBytes => AllocatedBytes - UsedBytes;

    /// <summary>
    ///     How much of the allocated memory is used, from zero to one. A world without chunks counts as fully used.
    /// </summary>
    public double FillRatio => AllocatedBytes == 0 ? 1d : (double)UsedBytes / AllocatedBytes;
}
