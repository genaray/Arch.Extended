using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Arch.Core;

namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="WorldSnapshotter"/> class
///     takes <see cref="WorldSnapshot"/>s of worlds.
/// </summary>
/// <remarks>
///     Taking a snapshot reads the world, so it must not run while the world is changed structurally on another thread.
///     Call it from the thread that updates the world, for example between two frames.
///     The cost grows with the amount of chunks, not with the amount of entities.
///     How it fits together: <see cref="Capture(World)"/> describes every archetype from its chunk headers, then adds the archetypes up to one <see cref="ComponentUsage"/> per component type.
///     The reflection based <see cref="ComponentInfo"/> of a component type is created once and shared by all worlds.
/// </remarks>
public static class WorldSnapshotter
{
    private static readonly int EntityBytes = Unsafe.SizeOf<Entity>();

    // Component ids are global in Arch and a type never changes its layout, so the infos can be shared by all worlds.
    private static readonly ConcurrentDictionary<int, ComponentInfo> ComponentInfos = new();

    /// <summary>
    ///     Takes a snapshot of a world.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <returns>The new <see cref="WorldSnapshot"/>.</returns>
    public static WorldSnapshot Capture(World world)
    {
        var archetypes = world.Archetypes.AsSpan();
        var snapshots = new ArchetypeSnapshot[archetypes.Length];
        var usages = new Dictionary<int, UsageAccumulator>();

        for (var index = 0; index < archetypes.Length; index++)
        {
            snapshots[index] = Capture(index, archetypes[index]);
            Accumulate(usages, snapshots[index]);
        }

        return new WorldSnapshot(world.Id, DateTimeOffset.UtcNow, snapshots, ToUsages(usages), world.BaseChunkSize);
    }

    /// <summary>
    ///     Captures one archetype, reading only the chunk headers and never the entities.
    /// </summary>
    private static ArchetypeSnapshot Capture(int index, Archetype archetype)
    {
        var components = ResolveComponents(archetype);
        var bytesPerEntity = EntityBytes;
        foreach (var component in components)
        {
            bytesPerEntity += component.ByteSize;
        }

        var capacity = 0;
        var fullChunks = 0;
        var emptyChunks = 0;
        var chunkEntityCounts = new int[archetype.ChunkCount];
        for (var chunkIndex = 0; chunkIndex < archetype.ChunkCount; chunkIndex++)
        {
            ref var chunk = ref archetype.GetChunk(chunkIndex);
            capacity += chunk.Capacity;
            chunkEntityCounts[chunkIndex] = chunk.Count;

            // Chunk.IsEmpty is true for any chunk that is not full in Arch 2.1.0, so the state is derived from the counts.
            fullChunks += chunk.Count == chunk.Capacity ? 1 : 0;
            emptyChunks += chunk.Count == 0 ? 1 : 0;
        }

        return new ArchetypeSnapshot(
            index,
            components,
            archetype.EntityCount,
            capacity,
            archetype.ChunkCount,
            fullChunks,
            emptyChunks,
            bytesPerEntity,
            archetype.Version,
            archetype.ChunkSize,
            archetype.EntitiesPerChunk,
            chunkEntityCounts);
    }

    /// <summary>
    ///     Looks up the <see cref="ComponentInfo"/> of every component type of an archetype.
    /// </summary>
    private static ComponentInfo[] ResolveComponents(Archetype archetype)
    {
        var types = archetype.Signature.Components;
        var infos = new ComponentInfo[types.Length];

        for (var index = 0; index < types.Length; index++)
        {
            infos[index] = GetComponentInfo(types[index]);
        }

        return infos;
    }

    /// <summary>
    ///     Gets the shared info of a component type. Reading first avoids running the expensive reflection of <see cref="ComponentInfo.Create"/> when the type is known.
    /// </summary>
    private static ComponentInfo GetComponentInfo(ComponentType componentType)
    {
        if (ComponentInfos.TryGetValue(componentType.Id, out var info))
        {
            return info;
        }

        return ComponentInfos.GetOrAdd(componentType.Id, ComponentInfo.Create(componentType));
    }

    /// <summary>
    ///     Adds the archetype to the usage of each of its components.
    /// </summary>
    private static void Accumulate(Dictionary<int, UsageAccumulator> usages, ArchetypeSnapshot archetype)
    {
        foreach (var component in archetype.Components)
        {
            if (!usages.TryGetValue(component.Id, out var usage))
            {
                usage = new UsageAccumulator(component);
                usages.Add(component.Id, usage);
            }

            usage.ArchetypeCount++;
            usage.EntityCount += archetype.EntityCount;
            usage.AllocatedEntityCount += archetype.EntityCapacity;
        }
    }

    /// <summary>
    ///     Turns the accumulators into usages, the most memory hungry component first.
    /// </summary>
    private static ComponentUsage[] ToUsages(Dictionary<int, UsageAccumulator> usages)
    {
        return usages.Values
            .Select(usage => new ComponentUsage(usage.Component, usage.ArchetypeCount, usage.EntityCount, usage.AllocatedEntityCount))
            .OrderByDescending(usage => usage.AllocatedBytes)
            .ThenBy(usage => usage.Component.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    ///     The running totals of one component type while a snapshot is taken. A class, so the totals can be changed inside the dictionary.
    /// </summary>
    private sealed class UsageAccumulator
    {
        public UsageAccumulator(ComponentInfo component)
        {
            Component = component;
        }

        public ComponentInfo Component { get; }

        public int ArchetypeCount { get; set; }

        public long EntityCount { get; set; }

        public long AllocatedEntityCount { get; set; }
    }
}
