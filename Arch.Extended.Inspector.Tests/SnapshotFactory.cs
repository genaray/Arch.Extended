namespace Arch.Extended.Inspector.Tests;

/// <summary>
///     Builds snapshots by hand, so rules and estimators can be tested without a world.
/// </summary>
internal static class SnapshotFactory
{
    public const int EntityBytes = 12;

    public static ComponentInfo Component(Type type, int byteSize, bool containsReferences = false, int reorderSavings = 0)
    {
        return new ComponentInfo(type, type.GetHashCode(), byteSize, containsReferences, reorderSavings);
    }

    public static ArchetypeSnapshot Archetype(
        IReadOnlyList<ComponentInfo> components,
        int entityCount,
        int entityCapacity,
        int chunkCount = 1,
        long version = 0,
        int chunkSizeBytes = 0)
    {
        var bytesPerEntity = EntityBytes + components.Sum(component => component.ByteSize);
        return new ArchetypeSnapshot(0, components, entityCount, entityCapacity, chunkCount, 0, 0, bytesPerEntity, version, chunkSizeBytes);
    }

    public static WorldSnapshot Snapshot(params ArchetypeSnapshot[] archetypes)
    {
        return SnapshotAt(DateTimeOffset.UnixEpoch, 0, archetypes);
    }

    public static WorldSnapshot SnapshotAt(DateTimeOffset capturedAt, int baseChunkSizeBytes, params ArchetypeSnapshot[] archetypes)
    {
        var usages = archetypes
            .SelectMany(archetype => archetype.Components.Select(component => (archetype, component)))
            .GroupBy(pair => pair.component.Type)
            .Select(group => new ComponentUsage(
                group.First().component,
                group.Count(),
                group.Sum(pair => (long)pair.archetype.EntityCount),
                group.Sum(pair => (long)pair.archetype.EntityCapacity)))
            .OrderByDescending(usage => usage.AllocatedBytes)
            .ToArray();

        return new WorldSnapshot(1, capturedAt, archetypes, usages, baseChunkSizeBytes);
    }
}
