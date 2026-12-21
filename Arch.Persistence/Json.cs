using Arch.Core;
using Utf8Json;

namespace Arch.Persistence;

/// <summary>
///     The <see cref="JsonFormat"/> class
///     writes and reads worlds and single entities as JSON, the format of <see cref="ArchJsonSerializer"/>.
/// </summary>
/// <remarks>
///     <para>
///         The structure is the one of the binary format, see <see cref="BinaryFormat"/>, only readable: the chunk layout, a table of the component types by name and size,
///         the ids that are free again, and for each archetype its components and chunks. A chunk holds its entities as pairs of id and version and, for each component, an array of its values.
///     </para>
///     <para>
///         A world is written top to bottom as it is laid out in the data, see <see cref="WriteWorld"/>: format and version, chunk layout, component table, free ids, archetypes,
///         for each of them its chunks, for each chunk its entities and component arrays. <see cref="ReadWorld"/> mirrors it and hands everything it reads to a <see cref="WorldRestorer"/>.
///         An entity is the same without the world around it, see <see cref="WriteEntity"/>. The properties always come in the same order, a reader expects them in it.
///     </para>
/// </remarks>
internal static class JsonFormat
{
    /// <summary>
    ///     The name that marks JSON as a world.
    /// </summary>
    private const string WorldFormat = "arch-world";

    /// <summary>
    ///     The name that marks JSON as a single entity.
    /// </summary>
    private const string EntityFormat = "arch-entity";

    /// <summary>
    ///     The version of the format. It is raised when the format changes in a way that older readers can not read.
    /// </summary>
    private const int Version = 1;

    /// <summary>
    ///     Writes a world as UTF-8 text.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="resolver">The <see cref="IJsonFormatterResolver"/> that finds the formatters of the components.</param>
    public static byte[] WriteWorld(World world, IJsonFormatterResolver resolver)
    {
        var export = new WorldExport(world);
        var writer = new JsonWriter();

        WriteHeader(ref writer, WorldFormat);
        WriteProperty(ref writer, "baseChunkSize");
        writer.WriteInt32(world.BaseChunkSize);
        WriteProperty(ref writer, "baseChunkEntityCount");
        writer.WriteInt32(world.BaseChunkEntityCount);

        WriteProperty(ref writer, "components");
        WriteComponentTable(ref writer, ComponentTypes.Describe(export.Components));

        WriteProperty(ref writer, "recycled");
        writer.WriteBeginArray();
        for (var index = 0; index < export.FreeIds.Count; index++)
        {
            WriteItemSeparator(ref writer, index);
            var (id, version) = export.FreeIds[index];
            WritePair(ref writer, id, version);
        }

        writer.WriteEndArray();

        WriteProperty(ref writer, "archetypes");
        writer.WriteBeginArray();
        for (var index = 0; index < export.Archetypes.Length; index++)
        {
            WriteItemSeparator(ref writer, index);
            WriteArchetype(ref writer, export, export.Archetypes[index], resolver);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        return writer.ToUtf8ByteArray();
    }

    /// <summary>
    ///     Writes an archetype: the positions of its components in the table, then its chunks.
    /// </summary>
    private static void WriteArchetype(ref JsonWriter writer, WorldExport export, Archetype archetype, IJsonFormatterResolver resolver)
    {
        var types = archetype.Signature.Components.ToArray();

        writer.WriteBeginObject();
        WriteProperty(ref writer, "components", true);
        writer.WriteBeginArray();
        for (var index = 0; index < types.Length; index++)
        {
            WriteItemSeparator(ref writer, index);
            writer.WriteInt32(export.PositionOf(types[index]));
        }

        writer.WriteEndArray();

        WriteProperty(ref writer, "chunkCount");
        writer.WriteInt32(archetype.ChunkCount);

        WriteProperty(ref writer, "chunks");
        writer.WriteBeginArray();
        for (var index = 0; index < archetype.ChunkCount; index++)
        {
            WriteItemSeparator(ref writer, index);
            WriteChunk(ref writer, ref archetype.GetChunk(index), types, resolver);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Writes a chunk: its capacity, its entities and one array of values for every component of the archetype.
    /// </summary>
    private static void WriteChunk(ref JsonWriter writer, ref Chunk chunk, ComponentType[] types, IJsonFormatterResolver resolver)
    {
        writer.WriteBeginObject();
        WriteProperty(ref writer, "capacity", true);
        writer.WriteInt32(chunk.Capacity);

        WriteProperty(ref writer, "entities");
        writer.WriteBeginArray();
        for (var index = 0; index < chunk.Count; index++)
        {
            WriteItemSeparator(ref writer, index);
            WritePair(ref writer, chunk.Entities[index].Id, chunk.Entities[index].Version);
        }

        writer.WriteEndArray();

        WriteProperty(ref writer, "data");
        writer.WriteBeginArray();
        for (var index = 0; index < types.Length; index++)
        {
            WriteItemSeparator(ref writer, index);
            ComponentCodec.For(types[index].Type).WriteJson(chunk.GetArray(types[index]), chunk.Count, ref writer, resolver);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Reads a world, the mirror of <see cref="WriteWorld"/>.
    /// </summary>
    /// <param name="reader">The <see cref="JsonReader"/>.</param>
    /// <param name="componentTypes">The <see cref="ComponentTypes"/> that find the components by name.</param>
    /// <param name="resolver">The <see cref="IJsonFormatterResolver"/> that finds the formatters of the components.</param>
    /// <param name="dataLength">How many bytes the JSON has.</param>
    /// <returns>The new <see cref="World"/>.</returns>
    /// <exception cref="PersistenceException">If the data can not be read. No world is left behind then.</exception>
    public static World ReadWorld(ref JsonReader reader, ComponentTypes componentTypes, IJsonFormatterResolver resolver, int dataLength)
    {
        ReadHeader(ref reader, WorldFormat);

        ExpectProperty(ref reader, "baseChunkSize");
        var baseChunkSize = reader.ReadInt32();
        ExpectProperty(ref reader, "baseChunkEntityCount");
        var baseChunkEntityCount = reader.ReadInt32();

        ExpectProperty(ref reader, "components");
        var components = componentTypes.Resolve(ReadComponentTable(ref reader));
        var restorer = new WorldRestorer(baseChunkSize, baseChunkEntityCount, components, dataLength);
        using var scope = RestoringWorld.Enter(restorer.World);

        try
        {
            ExpectProperty(ref reader, "recycled");
            restorer.SetFreeIds(ReadPairs(ref reader));

            ExpectProperty(ref reader, "archetypes");
            var count = 0;
            reader.ReadIsBeginArrayWithVerify();
            while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref count))
            {
                ReadArchetype(ref reader, restorer, resolver);
            }

            reader.ReadIsEndObjectWithVerify();
            return restorer.Finish();
        }
        catch
        {
            World.Destroy(restorer.World);
            throw;
        }
    }

    /// <summary>
    ///     Reads an archetype, the mirror of <see cref="WriteArchetype"/>.
    /// </summary>
    private static void ReadArchetype(ref JsonReader reader, WorldRestorer restorer, IJsonFormatterResolver resolver)
    {
        reader.ReadIsBeginObjectWithVerify();
        ExpectProperty(ref reader, "components", true);
        var positions = new List<int>();
        var count = 0;
        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref count))
        {
            positions.Add(reader.ReadInt32());
        }

        ExpectProperty(ref reader, "chunkCount");
        var types = restorer.BeginArchetype(positions, reader.ReadInt32());

        ExpectProperty(ref reader, "chunks");
        count = 0;
        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref count))
        {
            ReadChunk(ref reader, restorer, types, resolver);
        }

        reader.ReadIsEndObjectWithVerify();
        restorer.EndArchetype();
    }

    /// <summary>
    ///     Reads a chunk, the mirror of <see cref="WriteChunk"/>.
    /// </summary>
    private static void ReadChunk(ref JsonReader reader, WorldRestorer restorer, ComponentType[] types, IJsonFormatterResolver resolver)
    {
        reader.ReadIsBeginObjectWithVerify();
        ExpectProperty(ref reader, "capacity", true);
        var capacity = reader.ReadInt32();
        ExpectProperty(ref reader, "entities");
        var entities = ReadPairs(ref reader);

        var chunk = restorer.CreateChunk(entities.Count, capacity);
        for (var index = 0; index < entities.Count; index++)
        {
            restorer.SetEntity(chunk, index, entities[index].Id, entities[index].Version);
        }

        ExpectProperty(ref reader, "data");
        reader.ReadIsBeginArrayWithVerify();
        for (var index = 0; index < types.Length; index++)
        {
            ReadItemSeparator(ref reader, index);
            ComponentCodec.For(types[index].Type).ReadJson(ref reader, chunk.GetArray(types[index]), entities.Count, resolver);
        }

        reader.ReadIsEndArrayWithVerify();
        reader.ReadIsEndObjectWithVerify();
        restorer.AddChunk(chunk, entities.Count);
    }

    /// <summary>
    ///     Writes a single entity as UTF-8 text: the table of its component types and one value for each.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    /// <param name="resolver">The <see cref="IJsonFormatterResolver"/> that finds the formatters of the components.</param>
    /// <exception cref="ArgumentException">If the entity does not exist in the world.</exception>
    public static byte[] WriteEntity(World world, Entity entity, IJsonFormatterResolver resolver)
    {
        var types = ComponentTypes.Of(world, entity);
        var writer = new JsonWriter();

        WriteHeader(ref writer, EntityFormat);
        WriteProperty(ref writer, "components");
        WriteComponentTable(ref writer, ComponentTypes.Describe(types));

        WriteProperty(ref writer, "data");
        writer.WriteBeginArray();
        for (var index = 0; index < types.Length; index++)
        {
            WriteItemSeparator(ref writer, index);
            ComponentCodec.For(types[index].Type).WriteJson(world, entity, ref writer, resolver);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        return writer.ToUtf8ByteArray();
    }

    /// <summary>
    ///     Reads a single entity and creates it in a world. It gets a new id. If the data is damaged the entity is destroyed again.
    /// </summary>
    /// <param name="reader">The <see cref="JsonReader"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="componentTypes">The <see cref="ComponentTypes"/> that find the components by name.</param>
    /// <param name="resolver">The <see cref="IJsonFormatterResolver"/> that finds the formatters of the components.</param>
    /// <exception cref="PersistenceException">If the data can not be read.</exception>
    public static Entity ReadEntity(ref JsonReader reader, World world, ComponentTypes componentTypes, IJsonFormatterResolver resolver)
    {
        using var scope = RestoringWorld.Enter(world);
        ReadHeader(ref reader, EntityFormat);

        ExpectProperty(ref reader, "components");
        var types = componentTypes.Resolve(ReadComponentTable(ref reader));
        var entity = world.Create(types);

        try
        {
            ExpectProperty(ref reader, "data");
            reader.ReadIsBeginArrayWithVerify();
            for (var index = 0; index < types.Length; index++)
            {
                ReadItemSeparator(ref reader, index);
                ComponentCodec.For(types[index].Type).ReadJson(ref reader, world, entity, resolver);
            }

            reader.ReadIsEndArrayWithVerify();
            reader.ReadIsEndObjectWithVerify();
            return entity;
        }
        catch
        {
            world.Destroy(entity);
            throw;
        }
    }

    /// <summary>
    ///     Starts the object of the data and writes its format and version, see <see cref="ReadHeader"/>.
    /// </summary>
    private static void WriteHeader(ref JsonWriter writer, string format)
    {
        writer.WriteBeginObject();
        WriteProperty(ref writer, "format", true);
        writer.WriteString(format);
        WriteProperty(ref writer, "version");
        writer.WriteInt32(Version);
    }

    /// <summary>
    ///     Starts reading the object of the data and checks its format and version.
    /// </summary>
    /// <exception cref="PersistenceException">If the data is of another format or version.</exception>
    private static void ReadHeader(ref JsonReader reader, string expectedFormat)
    {
        reader.ReadIsBeginObjectWithVerify();
        ExpectProperty(ref reader, "format", true);
        var format = reader.ReadString();
        ExpectProperty(ref reader, "version");
        var version = reader.ReadInt32();

        if (format != expectedFormat)
        {
            throw new PersistenceException(format == WorldFormat || format == EntityFormat
                ? $"The data holds {(format == WorldFormat ? "a world" : "a single entity")}, not {(expectedFormat == WorldFormat ? "a world" : "a single entity")}."
                : "This is not JSON of Arch.Persistence. Was it saved with an older version of Arch.Persistence? The format changed and old files can not be read.");
        }

        if (version > Version)
        {
            throw new PersistenceException($"The data was written in version {version} of the format, this program reads up to {Version}. Update Arch.Persistence to read it.");
        }
    }

    /// <summary>
    ///     Writes the table of component types that the data refers to.
    /// </summary>
    private static void WriteComponentTable(ref JsonWriter writer, ComponentEntry[] entries)
    {
        writer.WriteBeginArray();
        for (var index = 0; index < entries.Length; index++)
        {
            WriteItemSeparator(ref writer, index);
            writer.WriteBeginObject();
            WriteProperty(ref writer, "type", true);
            writer.WriteString(entries[index].TypeName);
            WriteProperty(ref writer, "assembly");
            writer.WriteString(entries[index].AssemblyName);
            WriteProperty(ref writer, "size");
            writer.WriteInt32(entries[index].ByteSize);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    ///     Reads the table of component types that the data refers to.
    /// </summary>
    private static ComponentEntry[] ReadComponentTable(ref JsonReader reader)
    {
        var entries = new List<ComponentEntry>();
        var count = 0;

        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref count))
        {
            reader.ReadIsBeginObjectWithVerify();
            ExpectProperty(ref reader, "type", true);
            var type = reader.ReadString();
            ExpectProperty(ref reader, "assembly");
            var assembly = reader.ReadString();
            ExpectProperty(ref reader, "size");
            var size = reader.ReadInt32();
            reader.ReadIsEndObjectWithVerify();

            entries.Add(new ComponentEntry(type, assembly, size));
        }

        return entries.ToArray();
    }

    /// <summary>
    ///     Writes an id and a version as an array of two numbers.
    /// </summary>
    private static void WritePair(ref JsonWriter writer, int id, int version)
    {
        writer.WriteBeginArray();
        writer.WriteInt32(id);
        writer.WriteValueSeparator();
        writer.WriteInt32(version);
        writer.WriteEndArray();
    }

    /// <summary>
    ///     Reads an array of pairs of an id and a version, see <see cref="WritePair"/>.
    /// </summary>
    private static List<(int Id, int Version)> ReadPairs(ref JsonReader reader)
    {
        var pairs = new List<(int Id, int Version)>();
        var count = 0;

        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref count))
        {
            reader.ReadIsBeginArrayWithVerify();
            var id = reader.ReadInt32();
            reader.ReadIsValueSeparatorWithVerify();
            var version = reader.ReadInt32();
            reader.ReadIsEndArrayWithVerify();

            pairs.Add((id, version));
        }

        return pairs;
    }

    /// <summary>
    ///     Writes the name of a property, and the separator that goes before it unless it is the first of its object.
    /// </summary>
    private static void WriteProperty(ref JsonWriter writer, string name, bool first = false)
    {
        if (!first)
        {
            writer.WriteValueSeparator();
        }

        writer.WritePropertyName(name);
    }

    /// <summary>
    ///     Reads the name of the next property of an object and checks that it is the one expected. The writers of the format always write the same order.
    /// </summary>
    private static void ExpectProperty(ref JsonReader reader, string name, bool first = false)
    {
        if (!first)
        {
            reader.ReadIsValueSeparatorWithVerify();
        }

        var found = reader.ReadPropertyName();
        if (found != name)
        {
            throw new PersistenceException($"The data is damaged or from another format: expected '{name}', found '{found}'.");
        }
    }

    /// <summary>
    ///     Writes the separator that goes before an item of an array unless it is the first.
    /// </summary>
    private static void WriteItemSeparator(ref JsonWriter writer, int index)
    {
        if (index > 0)
        {
            writer.WriteValueSeparator();
        }
    }

    /// <summary>
    ///     Reads the separator that goes before an item of an array unless it is the first.
    /// </summary>
    private static void ReadItemSeparator(ref JsonReader reader, int index)
    {
        if (index > 0)
        {
            reader.ReadIsValueSeparatorWithVerify();
        }
    }
}
