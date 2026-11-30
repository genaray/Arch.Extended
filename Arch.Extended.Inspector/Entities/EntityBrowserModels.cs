namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="EntityQuery"/> record
///     describes which entities to list, the way an Arch query does: components are named by their full type name.
/// </summary>
/// <param name="With">Entities must have all of these components.</param>
/// <param name="Any">Entities must have at least one of these components, if any are given.</param>
/// <param name="Without">Entities must have none of these components.</param>
/// <param name="Skip">How many matching entities to skip.</param>
/// <param name="Take">How many matching entities to return at most.</param>
/// <param name="Where">Conditions on the values of components. An entity must meet all of them, and the components they name count as required.</param>
public sealed record EntityQuery(
    IReadOnlyList<string> With,
    IReadOnlyList<string> Any,
    IReadOnlyList<string> Without,
    int Skip = 0,
    int Take = EntityQuery.DefaultTake,
    IReadOnlyList<ValueFilter>? Where = null)
{
    /// <summary>
    ///     The most entities a query with <see cref="Where"/> looks at. Checking a value means reading it for every entity, so a huge world is only checked up to this point.
    /// </summary>
    public const int MaxScanned = 250_000;

    /// <summary>
    ///     The conditions on values, empty if there are none.
    /// </summary>
    public IReadOnlyList<ValueFilter> Filters => Where ?? Array.Empty<ValueFilter>();

    /// <summary>
    ///     How many entities a page holds if nothing else is asked for.
    /// </summary>
    public const int DefaultTake = 100;

    /// <summary>
    ///     The most entities a page can hold, so one request can not stall the game.
    /// </summary>
    public const int MaxTake = 500;

    /// <summary>
    ///     A query that matches every entity.
    /// </summary>
    public static EntityQuery All { get; } = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
}

/// <summary>
///     The <see cref="EntityListItem"/> record
///     is one entity in a list.
/// </summary>
/// <param name="Id">The id of the entity. Ids are reused after an entity was destroyed.</param>
/// <param name="Version">The version of the entity, which is increased when its id is reused. Id and version identify an entity.</param>
/// <param name="Archetype">The components of the entity, for example <c>Position + Velocity</c>.</param>
/// <param name="Chunk">The number of the chunk of its archetype the entity is stored in.</param>
/// <param name="Slot">The position of the entity inside of that chunk.</param>
public sealed record EntityListItem(int Id, int Version, string Archetype, int Chunk = 0, int Slot = 0);

/// <summary>
///     The <see cref="EntityPage"/> record
///     is a part of the entities that match a query.
/// </summary>
/// <param name="Total">How many entities match.</param>
/// <param name="Skip">How many were skipped.</param>
/// <param name="Items">The entities of this page.</param>
/// <param name="ArchetypeCount">In how many archetypes the matching entities live.</param>
/// <param name="Truncated"><c>true</c> if a query with values stopped looking at <see cref="EntityQuery.MaxScanned"/> entities, so <paramref name="Total"/> is a lower bound.</param>
public sealed record EntityPage(int Total, int Skip, IReadOnlyList<EntityListItem> Items, int ArchetypeCount, bool Truncated = false);

/// <summary>
///     The <see cref="ComponentDetails"/> record
///     is one component of an inspected entity.
/// </summary>
/// <param name="Name">The short name of the component type.</param>
/// <param name="FullName">The full name of the component type.</param>
/// <param name="ByteSize">The size of the component in bytes.</param>
/// <param name="Value">The value of the component.</param>
public sealed record ComponentDetails(string Name, string FullName, int ByteSize, InspectedValue Value);

/// <summary>
///     The <see cref="EntityDetails"/> record
///     is everything about one entity.
/// </summary>
/// <param name="Id">The id of the entity.</param>
/// <param name="Version">The version of the entity.</param>
/// <param name="WorldId">The id of the world the entity lives in.</param>
/// <param name="Archetype">The components of the entity, for example <c>Position + Velocity</c>.</param>
/// <param name="Components">The components with their values.</param>
/// <param name="Storage">Where Arch keeps the entity.</param>
public sealed record EntityDetails(int Id, int Version, int WorldId, string Archetype, IReadOnlyList<ComponentDetails> Components, StorageDetails Storage);

/// <summary>
///     The <see cref="StorageDetails"/> record
///     tells where Arch keeps an entity: in which archetype, in which chunk of it and at which position, and how full that chunk is.
///     Entities that are stored next to each other are read together, so this is what decides how fast a query runs over them.
/// </summary>
/// <param name="ArchetypeEntities">How many entities the archetype holds.</param>
/// <param name="ChunkCount">How many chunks the archetype has.</param>
/// <param name="Chunk">The number of the chunk of the entity.</param>
/// <param name="Slot">The position of the entity inside of its chunk.</param>
/// <param name="ChunkEntities">How many entities that chunk holds.</param>
/// <param name="ChunkCapacity">How many entities fit into that chunk.</param>
/// <param name="ChunkSizeBytes">The size of a chunk of the archetype in bytes.</param>
/// <param name="BytesPerEntity">The bytes one entity of the archetype occupies, its handle plus all its components.</param>
public sealed record StorageDetails(
    int ArchetypeEntities,
    int ChunkCount,
    int Chunk,
    int Slot,
    int ChunkEntities,
    int ChunkCapacity,
    int ChunkSizeBytes,
    int BytesPerEntity);

/// <summary>
///     The <see cref="IEntitySource"/> interface
///     is implemented by whatever can list and inspect entities for a viewer that runs on another thread, such as a web dashboard.
/// </summary>
public interface IEntitySource
{
    /// <summary>
    ///     Lists the entities that match a query.
    /// </summary>
    /// <param name="query">The <see cref="EntityQuery"/>.</param>
    /// <returns>One <see cref="EntityPage"/>.</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<EntityPage> QueryAsync(EntityQuery query);

    /// <summary>
    ///     Looks into an entity.
    /// </summary>
    /// <param name="id">The id of the entity.</param>
    /// <param name="version">The version of the entity.</param>
    /// <returns>The <see cref="EntityDetails"/>, or <c>null</c> if the entity does not exist (anymore).</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<EntityDetails?> InspectAsync(int id, int version);

    /// <summary>
    ///     Lists the fields of a component that can be filtered by.
    /// </summary>
    /// <param name="component">The full type name of the component.</param>
    /// <returns>The <see cref="ComponentField"/>s, or <c>null</c> if no entity of the world has that component.</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<IReadOnlyList<ComponentField>?> FieldsAsync(string component);
}
