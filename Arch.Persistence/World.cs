using Arch.Core;
using Arch.Core.Extensions.Dangerous;

namespace Arch.Persistence;

/// <summary>
///     The <see cref="WorldExport"/> class
///     collects what the formats need to know before they write a world: its archetypes and the table of the component types they use.
/// </summary>
/// <remarks>
///     Archetypes refer to component types by their position in the table, never by the id Arch gave them, see <see cref="ComponentEntry"/>.
///     Nothing of the entities is copied, the formats write the arrays of the chunks as they are. What is allocated depends on the number of archetypes,
///     not on the number of entities.
/// </remarks>
internal sealed class WorldExport
{
    private readonly Dictionary<int, int> _positions = new();

    /// <summary>
    ///     Creates a new <see cref="WorldExport"/>.
    /// </summary>
    /// <param name="world">The <see cref="World"/> that is written.</param>
    public WorldExport(World world)
    {
        Archetypes = world.Archetypes.AsSpan().ToArray();

        var components = new List<ComponentType>();
        foreach (var archetype in Archetypes)
        {
            foreach (var type in archetype.Signature.Components.ToArray())
            {
                if (_positions.TryAdd(type.Id, components.Count))
                {
                    components.Add(type);
                }
            }
        }

        Components = components.ToArray();
    }

    /// <summary>
    ///     The archetypes of the world.
    /// </summary>
    public Archetype[] Archetypes { get; }

    /// <summary>
    ///     The component types of all archetypes, each once, in the order they are met in. This is the table the data starts with.
    /// </summary>
    public ComponentType[] Components { get; }

    /// <summary>
    ///     The position of a component type in <see cref="Components"/>.
    /// </summary>
    /// <param name="type">The <see cref="ComponentType"/>.</param>
    public int PositionOf(ComponentType type)
    {
        return _positions[type.Id];
    }
}

/// <summary>
///     The <see cref="WorldRestorer"/> class
///     builds a world from what a format read: the archetypes, their chunks, the entities in them, and the ids that are free again.
///     Every format reads into the arrays of the chunks directly, nothing is copied twice.
/// </summary>
/// <remarks>
///     <para>
///         The calls mirror the structure of the data and are made in this order: <see cref="SetFreeIds"/>, then for every archetype <see cref="BeginArchetype"/>,
///         for every chunk <see cref="CreateChunk"/>, fill it, <see cref="AddChunk"/>, and <see cref="EndArchetype"/>. <see cref="Finish"/> hands over the world.
///         If anything goes wrong in between the caller destroys <see cref="World"/>.
///     </para>
///     <para>
///         A world is not made of public parts, so this relies on <c>Arch.Core.Extensions.Dangerous</c> which is meant for exactly that.
///         What it keeps right is what the world itself needs to work: every entity knows its archetype, its place in it and its version,
///         so that <see cref="Arch.Core.World.IsAlive(Entity)"/> is true for it, and the ids of destroyed entities are given out again with the right version.
///     </para>
/// </remarks>
internal sealed class WorldRestorer
{
    private const int MaximumChunkSize = 1 << 26;
    private const int MaximumChunkEntityCount = 1 << 20;
    private const int BytesPerEntityAtLeast = 4;

    private readonly ComponentType[] _components;
    private readonly int _maximumEntityId;
    private readonly List<Archetype> _archetypes = new();
    private List<(int Id, int Version)> _freeIds = new();
    private int _entityCapacity;

    private Archetype _archetype = null!;
    private ComponentType[] _archetypeTypes = Array.Empty<ComponentType>();
    private int[] _lookup = Array.Empty<int>();
    private List<Chunk> _chunks = new();
    private int _chunkCount;
    private int _entityCount;

    /// <summary>
    ///     Creates the world, and a restorer to fill it.
    /// </summary>
    /// <param name="baseChunkSize">How many bytes the chunks of the world have at least.</param>
    /// <param name="baseChunkEntityCount">How many entities each chunk holds at least.</param>
    /// <param name="components">The component types of the data, in the order archetypes refer to them.</param>
    /// <param name="dataLength">How many bytes the data has. Every entity takes some of them, which is what limits the ids damaged data can ask the world to make room for.</param>
    /// <exception cref="PersistenceException">If the chunk layout is one no world could have been saved with.</exception>
    public WorldRestorer(int baseChunkSize, int baseChunkEntityCount, ComponentType[] components, int dataLength)
    {
        if (baseChunkSize is < 1 or > MaximumChunkSize || baseChunkEntityCount is < 1 or > MaximumChunkEntityCount)
        {
            throw new PersistenceException("The data is damaged: the size of its chunks is not one a world can have.");
        }

        _components = components;
        _maximumEntityId = dataLength / BytesPerEntityAtLeast;
        World = World.Create(chunkSizeInBytes: baseChunkSize, minimumAmountOfEntitiesPerChunk: baseChunkEntityCount);
    }

    /// <summary>
    ///     The world that is built. It is only complete after <see cref="Finish"/>.
    /// </summary>
    public World World { get; }

    /// <summary>
    ///     Tells which ids are free again, and with which version the next entity of each is created.
    /// </summary>
    /// <param name="freeIds">The ids of destroyed entities and their versions.</param>
    public void SetFreeIds(List<(int Id, int Version)> freeIds)
    {
        _freeIds = freeIds;
    }

    /// <summary>
    ///     Starts an archetype.
    /// </summary>
    /// <param name="componentPositions">The components of the archetype, as positions in the table of component types.</param>
    /// <param name="chunkCount">How many chunks the archetype has.</param>
    /// <returns>The component types of the archetype, in the order of <paramref name="componentPositions"/>.</returns>
    /// <exception cref="PersistenceException">If a position does not exist, or there is no chunk.</exception>
    public ComponentType[] BeginArchetype(IReadOnlyList<int> componentPositions, int chunkCount)
    {
        if (chunkCount < 1)
        {
            throw new PersistenceException("The data is damaged: an archetype without a chunk.");
        }

        if (componentPositions.Any(position => position < 0 || position >= _components.Length))
        {
            throw new PersistenceException("The data is damaged: an archetype refers to a component that does not exist.");
        }

        _archetypeTypes = componentPositions.Select(position => _components[position]).ToArray();
        _archetype = DangerousArchetypeExtensions.CreateArchetype(World.BaseChunkSize, World.BaseChunkEntityCount, _archetypeTypes);
        _lookup = _archetype.GetLookupArray();
        _chunks = new List<Chunk>(chunkCount);
        _chunkCount = chunkCount;
        _entityCount = 0;

        _archetype.Chunks.Clear(true);
        _archetype.SetCount(chunkCount - 1);
        return _archetypeTypes;
    }

    /// <summary>
    ///     Creates the next chunk of the archetype, to be filled by whoever reads it: its entities and its arrays of components.
    ///     The entities are read with the id and the version, <see cref="AddChunk"/> gives them the world.
    /// </summary>
    /// <param name="count">How many entities the chunk holds.</param>
    /// <param name="capacity">How many fit into it.</param>
    /// <exception cref="PersistenceException">If the chunk is not as large as the world would make it, which means the layout of the components changed.</exception>
    public Chunk CreateChunk(int count, int capacity)
    {
        if (count < 0 || count > capacity)
        {
            throw new PersistenceException("The data is damaged: a chunk holds more entities than fit into it.");
        }

        if (_chunks.Count == _chunkCount)
        {
            throw new PersistenceException("The data is damaged: an archetype has more chunks than it says.");
        }

        if (capacity != _archetype.EntitiesPerChunk)
        {
            throw new PersistenceException($"The chunks of this archetype held {capacity} entities when the data was saved and hold {_archetype.EntitiesPerChunk} now. The size of its components or of chunks changed, the data can not be placed into chunks anymore.");
        }

        return DangerousChunkExtensions.CreateChunk(capacity, _lookup, _archetypeTypes);
    }

    /// <summary>
    ///     Adds a chunk that was filled: the world is told where each of its entities is, then the chunk is kept until <see cref="EndArchetype"/>.
    /// </summary>
    /// <param name="chunk">The chunk made by <see cref="CreateChunk"/>.</param>
    /// <param name="count">How many entities it holds.</param>
    /// <exception cref="PersistenceException">If an entity has an id no world would have given out.</exception>
    public void AddChunk(Chunk chunk, int count)
    {
        var chunkIndex = _chunks.Count;
        chunk.SetSize(count);

        for (var index = 0; index < count; index++)
        {
            ref var entity = ref chunk.Entity(index);
            entity = DangerousEntityExtensions.CreateEntityStruct(entity.Id, World.Id, entity.Version);
            Register(entity, chunkIndex, index);
        }

        _chunks.Add(chunk);
        _entityCount += count;
    }

    /// <summary>
    ///     Gives the chunks to the archetype. Call it once, after the last chunk.
    /// </summary>
    /// <exception cref="PersistenceException">If chunks are missing.</exception>
    public void EndArchetype()
    {
        if (_chunks.Count != _chunkCount)
        {
            throw new PersistenceException("The data is damaged: an archetype has fewer chunks than it says.");
        }

        _archetype.SetChunks(_chunks);
        _archetype.SetEntities(_entityCount);
        _archetypes.Add(_archetype);
    }

    /// <summary>
    ///     Gives the archetypes to the world and lets it give out the free ids. Call it once, when everything was read.
    /// </summary>
    /// <returns>The finished <see cref="World"/>.</returns>
    public World Finish()
    {
        World.SetRecycledEntityIds(_freeIds);
        World.SetArchetypes(_archetypes);
        return World;
    }

    /// <summary>
    ///     Makes the world know an entity: where it is, and which version it has.
    /// </summary>
    private void Register(in Entity entity, int chunkIndex, int index)
    {
        if (entity.Id < 0 || entity.Id > _maximumEntityId)
        {
            throw new PersistenceException($"The data is damaged: an entity has the id {entity.Id}.");
        }

        if (entity.Id >= _entityCapacity)
        {
            _entityCapacity = Math.Max(entity.Id + 1, _entityCapacity * 2);
            World.EnsureCapacity(_entityCapacity);
        }

        World.GetEntityDataArray()[entity.Id] = new EntityData(_archetype, new Slot(index, chunkIndex), entity.Version);
    }
}
