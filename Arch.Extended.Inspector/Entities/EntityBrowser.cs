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
///     How it fits together: <see cref="Page"/> walks the archetypes of the world. An archetype whose components do not fit the query is skipped as a whole.
///     Without filters on values the entities of an archetype are counted and the wanted ones are taken straight from the chunks. With filters a <see cref="ValueMatcher"/>
///     is prepared for the archetype and the values of its entities are read, but no more than <see cref="EntityQuery.MaxScanned"/>. <see cref="Inspect"/> then opens one entity,
///     with its components turned into <see cref="InspectedValue"/>s by the <see cref="ObjectInspector"/>.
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
        var take = Math.Min(Math.Max(0, query.Take), EntityQuery.MaxTake);
        var page = new PageBuilder(Math.Max(0, query.Skip), take);
        var filters = query.Filters;
        var required = query.With.Concat(filters.Select(filter => filter.Component)).Distinct().ToArray();

        foreach (var archetype in world.Archetypes.AsSpan())
        {
            if (archetype.EntityCount == 0 || !Matches(archetype, required, query))
            {
                continue;
            }

            if (filters.Count == 0)
            {
                page.ArchetypeCount++;
                page.Total += archetype.EntityCount;
                AddRange(archetype, page);
                continue;
            }

            var matchers = filters.Select(filter => ValueMatcher.Create(filter, archetype)).ToArray();
            if (page.Scanned >= EntityQuery.MaxScanned)
            {
                page.Truncated = true;
                break;
            }

            page.ArchetypeCount += Scan(archetype, matchers!, page) ? 1 : 0;
        }

        return page.ToPage();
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
    ///     Adds the entities of an archetype to a page without looking at their values.
    /// </summary>
    private static void AddRange(Archetype archetype, PageBuilder page)
    {
        if (page.IsFull)
        {
            return;
        }

        var label = LabelOf(archetype);
        for (var chunkIndex = 0; chunkIndex < archetype.ChunkCount && !page.IsFull; chunkIndex++)
        {
            ref var chunk = ref archetype.GetChunk(chunkIndex);
            var start = Math.Min(page.ToSkip, chunk.Count);
            page.ToSkip -= start;

            for (var index = start; index < chunk.Count && !page.IsFull; index++)
            {
                page.Add(chunk.Entities[index], label, chunkIndex, index);
            }
        }
    }

    /// <summary>
    ///     Looks at the values of every entity of an archetype, until <see cref="EntityQuery.MaxScanned"/> entities were looked at. Returns <c>true</c> if at least one of them matched.
    /// </summary>
    private static bool Scan(Archetype archetype, ValueMatcher?[] matchers, PageBuilder page)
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
                if (page.Scanned >= EntityQuery.MaxScanned)
                {
                    page.Truncated = true;
                    return any;
                }

                page.Scanned++;
                if (!AllMatch(matchers, arrays, index))
                {
                    continue;
                }

                any = true;
                if (page.Total >= page.Skip && !page.IsFull)
                {
                    page.Add(chunk.Entities[index], label, chunkIndex, index);
                }

                page.Total++;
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
    ///     Writes the components of an archetype in one line, for example <c>Position + Velocity</c>.
    /// </summary>
    private static string LabelOf(Archetype archetype)
    {
        return string.Join(ComponentSeparator, archetype.Signature.Components.ToArray().Select(component => component.Type.Name));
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
        if (!world.Archetypes.TryGetById(data.ArchetypeId, out var archetype) || data.Slot.ChunkIndex >= archetype.ChunkCount)
        {
            return false;
        }

        ref var chunk = ref archetype.GetChunk(data.Slot.ChunkIndex);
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
    ///     Collects the entities of a page while the archetypes are walked, and the numbers the <see cref="EntityPage"/> reports.
    /// </summary>
    private sealed class PageBuilder
    {
        private readonly int _take;
        private readonly List<EntityListItem> _items;

        /// <summary>
        ///     Creates an empty page.
        /// </summary>
        /// <param name="skip">How many matching entities to skip.</param>
        /// <param name="take">How many matching entities to keep at most.</param>
        public PageBuilder(int skip, int take)
        {
            Skip = skip;
            ToSkip = skip;
            _take = take;
            _items = new List<EntityListItem>(Math.Min(take, InitialPageCapacity));
        }

        /// <summary>
        ///     How many matching entities the page skips.
        /// </summary>
        public int Skip { get; }

        /// <summary>
        ///     How many entities are still to be skipped when walking without values, counted down while the archetypes are walked.
        /// </summary>
        public int ToSkip { get; set; }

        /// <summary>
        ///     How many entities matched so far.
        /// </summary>
        public int Total { get; set; }

        /// <summary>
        ///     How many entities had their values read so far.
        /// </summary>
        public int Scanned { get; set; }

        /// <summary>
        ///     In how many archetypes the matching entities live.
        /// </summary>
        public int ArchetypeCount { get; set; }

        /// <summary>
        ///     Whether the scan stopped at <see cref="EntityQuery.MaxScanned"/> entities.
        /// </summary>
        public bool Truncated { get; set; }

        /// <summary>
        ///     Whether the page holds as many entities as were asked for.
        /// </summary>
        public bool IsFull => _items.Count >= _take;

        /// <summary>
        ///     Adds an entity to the page.
        /// </summary>
        public void Add(Entity entity, string archetype, int chunk, int slot)
        {
            _items.Add(new EntityListItem(entity.Id, entity.Version, archetype, chunk, slot));
        }

        /// <summary>
        ///     Creates the <see cref="EntityPage"/> of everything collected.
        /// </summary>
        public EntityPage ToPage()
        {
            return new EntityPage(Total, Skip, _items, ArchetypeCount, Truncated);
        }
    }
}
