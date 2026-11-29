using System.Reflection;
using System.Runtime.CompilerServices;
using Arch.Core;

namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="EntityBrowser"/> class
///     lists the entities of a world and looks into one of them.
/// </summary>
/// <remarks>
///     It reads the world, so it must run on the thread that updates it, at a moment where no system runs.
///     An <c>InspectorSession</c> takes care of that for requests coming from other threads.
/// </remarks>
public static class EntityBrowser
{
    private const int InitialPageCapacity = 128;
    private const string ComponentSeparator = " + ";

    private static readonly FieldInfo IdField = typeof(Entity).GetField(nameof(Entity.Id))!;
    private static readonly FieldInfo WorldIdField = typeof(Entity).GetField(nameof(Entity.WorldId))!;
    private static readonly FieldInfo VersionField = typeof(Entity).GetField(nameof(Entity.Version))!;

    /// <summary>
    ///     Lists the entities that match a query. The order is the order in which Arch stores them.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="query">The <see cref="EntityQuery"/>.</param>
    /// <returns>One <see cref="EntityPage"/>.</returns>
    public static EntityPage Page(World world, EntityQuery query)
    {
        var skip = Math.Max(0, query.Skip);
        var toSkip = skip;
        var take = Math.Min(Math.Max(0, query.Take), EntityQuery.MaxTake);
        var filters = query.Filters;
        var required = query.With.Concat(filters.Select(filter => filter.Component)).Distinct().ToArray();

        var items = new List<EntityListItem>(Math.Min(take, InitialPageCapacity));
        var total = 0;
        var scanned = 0;
        var archetypeCount = 0;
        var truncated = false;

        foreach (var archetype in world.Archetypes.AsSpan())
        {
            if (archetype.EntityCount == 0 || !Matches(archetype, required, query))
            {
                continue;
            }

            if (filters.Count == 0)
            {
                archetypeCount++;
                total += archetype.EntityCount;
                AddRange(archetype, ref toSkip, take, items);
                continue;
            }

            var matchers = filters.Select(filter => ValueMatcher.Create(filter, archetype)).ToArray();
            if (scanned >= EntityQuery.MaxScanned)
            {
                truncated = true;
                break;
            }

            var found = Scan(archetype, matchers!, skip, take, items, ref total, ref scanned, ref truncated);
            archetypeCount += found ? 1 : 0;
        }

        return new EntityPage(total, skip, items, archetypeCount, truncated);
    }

    /// <summary>
    ///     Adds the entities of an archetype to a page without looking at their values.
    /// </summary>
    private static void AddRange(Archetype archetype, ref int toSkip, int take, List<EntityListItem> items)
    {
        if (items.Count >= take)
        {
            return;
        }

        var label = LabelOf(archetype);
        for (var chunkIndex = 0; chunkIndex < archetype.ChunkCount && items.Count < take; chunkIndex++)
        {
            ref var chunk = ref archetype.GetChunk(chunkIndex);
            var start = Math.Min(toSkip, chunk.Count);
            toSkip -= start;

            for (var index = start; index < chunk.Count && items.Count < take; index++)
            {
                var entity = chunk.Entities[index];
                items.Add(new EntityListItem(entity.Id, entity.Version, label, chunkIndex, index));
            }
        }
    }

    /// <summary>
    ///     Looks at the values of every entity of an archetype. Returns <c>true</c> if at least one of them matched.
    /// </summary>
    private static bool Scan(Archetype archetype, ValueMatcher?[] matchers, int skip, int take, List<EntityListItem> items, ref int total, ref int scanned, ref bool truncated)
    {
        var label = LabelOf(archetype);
        var any = false;

        for (var chunkIndex = 0; chunkIndex < archetype.ChunkCount; chunkIndex++)
        {
            ref var chunk = ref archetype.GetChunk(chunkIndex);
            var arrays = new Array[matchers.Length];
            for (var m = 0; m < matchers.Length; m++)
            {
                arrays[m] = matchers[m]!.ArrayOf(ref chunk);
            }

            for (var index = 0; index < chunk.Count; index++)
            {
                if (scanned >= EntityQuery.MaxScanned)
                {
                    truncated = true;
                    return any;
                }

                scanned++;
                if (!AllMatch(matchers, arrays, index))
                {
                    continue;
                }

                any = true;
                if (total >= skip && items.Count < take)
                {
                    var entity = chunk.Entities[index];
                    items.Add(new EntityListItem(entity.Id, entity.Version, label, chunkIndex, index));
                }

                total++;
            }
        }

        return any;
    }

    /// <summary>
    ///     Checks one entity against all matchers.
    /// </summary>
    private static bool AllMatch(ValueMatcher?[] matchers, Array[] arrays, int index)
    {
        for (var m = 0; m < matchers.Length; m++)
        {
            if (!matchers[m]!.Matches(arrays[m], index))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Looks into an entity.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="id">The id of the entity.</param>
    /// <param name="version">The version of the entity. An entity that was destroyed and whose id was reused has a different one.</param>
    /// <returns>The <see cref="EntityDetails"/>, or <c>null</c> if the entity does not exist (anymore).</returns>
    public static EntityDetails? Inspect(World world, int id, int version)
    {
        var entity = CreateEntity(world.Id, id, version);
        if (!Exists(world, entity))
        {
            return null;
        }

        var archetype = world.GetArchetype(entity);
        var sizes = archetype.Signature.Components.ToArray().ToDictionary(component => component.Type, component => component.ByteSize);
        var components = world.GetAllComponents(entity)
            .Where(component => component is not null)
            .Select(component => ToDetails(component!, sizes))
            .ToArray();

        return new EntityDetails(id, version, world.Id, LabelOf(archetype), components, StorageOf(world, entity, archetype));
    }

    /// <summary>
    ///     Asks where the entity is stored and whether that place really holds it, instead of <see cref="World.IsAlive(Entity)"/>.
    ///     Arch keeps a version per entity next to the chunk. A world that was restored from a file has the one in the chunk right, but a version of zero in the other,
    ///     so <c>IsAlive</c> says no to every entity of it, while the entities are there, listed and working.
    /// </summary>
    private static bool Exists(World world, Entity entity)
    {
        if (entity.Id < 0 || entity.Id >= world.Capacity)
        {
            return false;
        }

        var data = world.GetEntityData(entity);
        if (data.Archetype is null || data.Slot.ChunkIndex >= data.Archetype.ChunkCount)
        {
            return false;
        }

        ref var chunk = ref data.Archetype.GetChunk(data.Slot.ChunkIndex);
        if (data.Slot.Index < 0 || data.Slot.Index >= chunk.Count)
        {
            return false;
        }

        var stored = chunk.Entities[data.Slot.Index];
        return stored.Id == entity.Id && stored.Version == entity.Version;
    }

    /// <summary>
    ///     Describes one component of an entity.
    /// </summary>
    /// <param name="component">The boxed component.</param>
    /// <param name="sizes">The byte size of the component types of the archetype.</param>
    private static ComponentDetails ToDetails(object component, Dictionary<Type, int> sizes)
    {
        var type = component.GetType();
        return new ComponentDetails(
            type.Name,
            type.FullName ?? type.Name,
            sizes.TryGetValue(type, out var size) ? size : 0,
            ObjectInspector.Inspect(type.Name, component));
    }

    /// <summary>
    ///     Lists the fields of a component that a <see cref="ValueFilter"/> can look at.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="component">The full type name of the component.</param>
    /// <returns>The <see cref="ComponentField"/>s, or <c>null</c> if no archetype of the world has that component.</returns>
    public static IReadOnlyList<ComponentField>? FieldsOf(World world, string component)
    {
        foreach (var archetype in world.Archetypes.AsSpan())
        {
            if (ComponentFields.FindComponent(archetype, component) is { } found)
            {
                return ComponentFields.Of(found.Type);
            }
        }

        return null;
    }

    /// <summary>
    ///     Describes where an entity is stored. Expects that the entity exists.
    /// </summary>
    private static StorageDetails StorageOf(World world, Entity entity, Archetype archetype)
    {
        var slot = world.GetEntityData(entity).Slot;
        ref var chunk = ref archetype.GetChunk(slot.ChunkIndex);
        var bytesPerEntity = Unsafe.SizeOf<Entity>() + archetype.Signature.Components.ToArray().Sum(component => component.ByteSize);

        return new StorageDetails(
            archetype.EntityCount,
            archetype.ChunkCount,
            slot.ChunkIndex,
            slot.Index,
            chunk.Count,
            chunk.Capacity,
            archetype.ChunkSize,
            bytesPerEntity);
    }

    /// <summary>
    ///     Checks whether an archetype has the components a query asks for, which depends on its signature only and not on any entity.
    /// </summary>
    private static bool Matches(Archetype archetype, string[] required, EntityQuery query)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in archetype.Signature.Components)
        {
            names.Add(ComponentFields.FullNameOf(component.Type));
        }

        return required.All(names.Contains)
               && (query.Any.Count == 0 || query.Any.Any(names.Contains))
               && !query.Without.Any(names.Contains);
    }

    /// <summary>
    ///     Writes the components of an archetype in one line, for example <c>Position + Velocity</c>.
    /// </summary>
    private static string LabelOf(Archetype archetype)
    {
        return string.Join(ComponentSeparator, archetype.Signature.Components.ToArray().Select(component => component.Type.Name));
    }

    /// <summary>
    ///     An <see cref="Entity"/> can not be created from outside of Arch, but it is only three numbers. Setting them on a boxed copy works for read-only fields as well.
    /// </summary>
    private static Entity CreateEntity(int worldId, int id, int version)
    {
        object boxed = default(Entity);
        IdField.SetValue(boxed, id);
        WorldIdField.SetValue(boxed, worldId);
        VersionField.SetValue(boxed, version);
        return (Entity)boxed;
    }
}
