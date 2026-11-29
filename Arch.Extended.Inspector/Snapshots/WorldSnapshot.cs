using Arch.Core;
using Arch.Extended.Inspector.Layout;

namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="WorldSnapshot"/> class
///     is an immutable picture of the memory layout of a world.
///     It does not reference the world anymore, so it can be analyzed and published from any thread.
/// </summary>
/// <remarks>
///     How it fits together: the <see cref="WorldSnapshotter"/> fills it with one <see cref="ArchetypeSnapshot"/> per archetype
///     (its chunks, entities and the <see cref="ComponentInfo"/> of its components) and one <see cref="ComponentUsage"/> per component type.
///     Everything else, like the advisor, the churn between two snapshots or the working set estimate, only reads such a snapshot.
/// </remarks>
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

/// <summary>
///     The <see cref="ComponentInfo"/> record
///     describes a component type that lives in a world, independent of any entity.
/// </summary>
/// <param name="Type">The component type.</param>
/// <param name="Id">The id Arch assigned to the component type.</param>
/// <param name="ByteSize">The size of one component in bytes.</param>
/// <param name="ContainsReferences">If the component holds managed references, which the garbage collector has to scan.</param>
/// <param name="ReorderSavings">The bytes per component that reordering its fields would save, zero if none or if it can not be analyzed.</param>
/// <param name="Layout">How the runtime lays the component out in memory, <c>null</c> if that can not be found out.</param>
public sealed record ComponentInfo(Type Type, int Id, int ByteSize, bool ContainsReferences, int ReorderSavings, StructLayout? Layout = null)
{
    /// <summary>
    ///     The short name of the component type.
    /// </summary>
    public string Name => Type.Name;

    /// <summary>
    ///     Creates the <see cref="ComponentInfo"/> of a <see cref="ComponentType"/>.
    /// </summary>
    /// <param name="componentType">The <see cref="ComponentType"/>.</param>
    /// <returns>The new <see cref="ComponentInfo"/>.</returns>
    public static ComponentInfo Create(ComponentType componentType)
    {
        var type = componentType.Type;
        var layout = StructLayoutAnalyzer.Analyze(type);

        return new ComponentInfo(
            type,
            componentType.Id,
            componentType.ByteSize,
            StructLayoutAnalyzer.ContainsReferences(type),
            layout?.ReorderSavings ?? 0,
            StructLayoutMapper.Map(type));
    }
}

/// <summary>
///     The <see cref="ComponentUsage"/> record
///     sums up how a component type is used across all archetypes of a world.
/// </summary>
/// <param name="Component">The component type.</param>
/// <param name="ArchetypeCount">The amount of archetypes that store it.</param>
/// <param name="EntityCount">The amount of entities that have it.</param>
/// <param name="AllocatedEntityCount">The amount of component slots allocated for it, used or not.</param>
public sealed record ComponentUsage(ComponentInfo Component, int ArchetypeCount, long EntityCount, long AllocatedEntityCount)
{
    /// <summary>
    ///     The bytes occupied by existing components of this type.
    /// </summary>
    public long UsedBytes => EntityCount * Component.ByteSize;

    /// <summary>
    ///     The bytes allocated for components of this type.
    /// </summary>
    public long AllocatedBytes => AllocatedEntityCount * Component.ByteSize;
}
