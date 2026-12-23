using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Arch.Core;
using MessagePack;
using MessagePack.Formatters;

namespace Arch.Persistence;

/// <summary>
///     The <see cref="BinaryFormat"/> class
///     writes and reads worlds and single entities in the binary format of <see cref="ArchBinarySerializer"/>.
/// </summary>
/// <remarks>
///     <para>
///         The format is, with all numbers little endian:
///         the bytes <c>ARCH</c>, the version of the format, the kind of data (a world or an entity), a table of the component types by name and size,
///         and then the data. A world holds its chunk layout, the ids that are free again with their version, and for each archetype its components and chunks.
///         A chunk holds its entities as pairs of id and version, then one block per component. A block is the memory of the components as it is, if they hold no references,
///         otherwise they follow one after the other in the format of MessagePack. The data ends with a marker, so that data that was cut off is noticed.
///     </para>
///     <para>
///         A world is written top to bottom as it is laid out in the data, see <see cref="WriteWorld"/>: header, chunk layout, component table, free ids, archetypes,
///         for each of them its chunks, for each chunk its entities and component blocks, end marker. <see cref="ReadWorld"/> mirrors it and hands everything it reads to a <see cref="WorldRestorer"/>.
///         An entity is the same without the world around it, see <see cref="WriteEntity"/>.
///     </para>
///     <para>
///         Blocks of memory are not portable between processors of different byte order or between runtimes that lay a struct out differently. The size of every component is
///         saved and checked, which catches most of it, but not a struct whose fields were reordered without changing its size.
///     </para>
/// </remarks>
internal static class BinaryFormat
{
    /// <summary>
    ///     What every file starts with.
    /// </summary>
    private static ReadOnlySpan<byte> Magic => "ARCH"u8;

    /// <summary>
    ///     The version of the format. It is raised when the format changes in a way that older readers can not read.
    /// </summary>
    private const ushort Version = 1;

    /// <summary>
    ///     What data holds a whole world.
    /// </summary>
    private const byte WorldKind = 1;

    /// <summary>
    ///     What data holds a single entity.
    /// </summary>
    private const byte EntityKind = 2;

    /// <summary>
    ///     The last bytes of data, <c>END!</c>.
    /// </summary>
    private const uint EndMarker = 0x21444E45;

    private const int EntityBytes = 2 * sizeof(int);

    /// <summary>
    ///     Writes a world. Nothing of its entities is copied, the arrays of its chunks are written as they are.
    /// </summary>
    /// <param name="output">The <see cref="BinaryOutput"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/> for components that hold references or have a formatter of their own.</param>
    public static void WriteWorld(BinaryOutput output, World world, BinaryFormatters formatters)
    {
        var export = new WorldExport(world);

        WriteHeader(output, WorldKind);
        output.WriteInt32(world.BaseChunkSize);
        output.WriteInt32(world.BaseChunkEntityCount);
        WriteComponentTable(output, ComponentTypes.Describe(export.Components));

        output.WriteInt32(export.FreeIds.Count);
        foreach (var (id, version) in export.FreeIds)
        {
            output.WriteInt32(id);
            output.WriteInt32(version);
        }

        output.WriteInt32(export.Archetypes.Length);
        foreach (var archetype in export.Archetypes)
        {
            WriteArchetype(output, export, archetype, formatters);
        }

        WriteEnd(output);
    }

    /// <summary>
    ///     Writes an archetype: the positions of its components in the table, then its chunks.
    /// </summary>
    private static void WriteArchetype(BinaryOutput output, WorldExport export, Archetype archetype, BinaryFormatters formatters)
    {
        var types = archetype.Signature.Components.ToArray();

        output.WriteInt32(types.Length);
        foreach (var type in types)
        {
            output.WriteInt32(export.PositionOf(type));
        }

        output.WriteInt32(archetype.ChunkCount);
        for (var index = 0; index < archetype.ChunkCount; index++)
        {
            ref var chunk = ref archetype.GetChunk(index);
            output.WriteInt32(chunk.Count);
            output.WriteInt32(chunk.Capacity);
            WriteEntities(output, chunk.Entities, chunk.Count);

            foreach (var type in types)
            {
                ComponentCodec.For(type.Type).WriteBinary(chunk.GetArray(type), chunk.Count, output, formatters);
            }
        }
    }

    /// <summary>
    ///     Reads a world, the mirror of <see cref="WriteWorld"/>.
    /// </summary>
    /// <param name="input">The <see cref="BinaryInput"/>.</param>
    /// <param name="componentTypes">The <see cref="ComponentTypes"/> that find the components by name.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/> for components that hold references or have a formatter of their own.</param>
    /// <returns>The new <see cref="World"/>.</returns>
    /// <exception cref="PersistenceException">If the data can not be read. No world is left behind then.</exception>
    public static World ReadWorld(BinaryInput input, ComponentTypes componentTypes, BinaryFormatters formatters)
    {
        ReadHeader(input, WorldKind);
        var baseChunkSize = input.ReadInt32();
        var baseChunkEntityCount = input.ReadInt32();
        var components = componentTypes.Resolve(ReadComponentTable(input));
        var restorer = new WorldRestorer(baseChunkSize, baseChunkEntityCount, components, input.Length);
        using var scope = RestoringWorld.Enter(restorer.World);

        try
        {
            var freeIds = new List<(int Id, int Version)>();
            var freeIdCount = input.ReadCount("free ids");
            for (var index = 0; index < freeIdCount; index++)
            {
                freeIds.Add((input.ReadInt32(), input.ReadInt32()));
            }

            restorer.SetFreeIds(freeIds);

            var archetypeCount = input.ReadCount("archetypes");
            for (var index = 0; index < archetypeCount; index++)
            {
                ReadArchetype(input, restorer, formatters);
            }

            ReadEnd(input);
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
    private static void ReadArchetype(BinaryInput input, WorldRestorer restorer, BinaryFormatters formatters)
    {
        var positions = new int[input.ReadCount("components of an archetype")];
        for (var index = 0; index < positions.Length; index++)
        {
            positions[index] = input.ReadInt32();
        }

        var chunkCount = input.ReadCount("chunks");
        var types = restorer.BeginArchetype(positions, chunkCount);

        for (var index = 0; index < chunkCount; index++)
        {
            var count = input.ReadInt32();
            var capacity = input.ReadInt32();
            var chunk = restorer.CreateChunk(count, capacity);
            ReadEntities(input, restorer, chunk, count);

            foreach (var type in types)
            {
                ComponentCodec.For(type.Type).ReadBinary(input, chunk.GetArray(type), count, formatters);
            }

            restorer.AddChunk(chunk, count);
        }

        restorer.EndArchetype();
    }

    /// <summary>
    ///     Writes a single entity: the table of its component types and one value for each.
    /// </summary>
    /// <param name="output">The <see cref="BinaryOutput"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/> for components that hold references or have a formatter of their own.</param>
    /// <exception cref="ArgumentException">If the entity does not exist in the world.</exception>
    public static void WriteEntity(BinaryOutput output, World world, Entity entity, BinaryFormatters formatters)
    {
        var types = ComponentTypes.Of(world, entity);

        WriteHeader(output, EntityKind);
        WriteComponentTable(output, ComponentTypes.Describe(types));

        foreach (var type in types)
        {
            ComponentCodec.For(type.Type).WriteBinary(world, entity, output, formatters);
        }

        WriteEnd(output);
    }

    /// <summary>
    ///     Reads a single entity and creates it in a world. It gets a new id. If the data is damaged the entity is destroyed again.
    /// </summary>
    /// <param name="input">The <see cref="BinaryInput"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="componentTypes">The <see cref="ComponentTypes"/> that find the components by name.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/> for components that hold references or have a formatter of their own.</param>
    /// <exception cref="PersistenceException">If the data can not be read.</exception>
    public static Entity ReadEntity(BinaryInput input, World world, ComponentTypes componentTypes, BinaryFormatters formatters)
    {
        using var scope = RestoringWorld.Enter(world);
        ReadHeader(input, EntityKind);

        var types = componentTypes.Resolve(ReadComponentTable(input));
        var entity = world.Create(types);

        try
        {
            foreach (var type in types)
            {
                ComponentCodec.For(type.Type).ReadBinary(input, world, entity, formatters);
            }

            ReadEnd(input);
            return entity;
        }
        catch
        {
            world.Destroy(entity);
            throw;
        }
    }

    /// <summary>
    ///     Writes what every data starts with: the magic bytes, the version of the format and what kind of data follows.
    /// </summary>
    /// <param name="output">The <see cref="BinaryOutput"/>.</param>
    /// <param name="kind">The kind of data, <see cref="WorldKind"/> or <see cref="EntityKind"/>.</param>
    private static void WriteHeader(BinaryOutput output, byte kind)
    {
        output.WriteBytes(Magic);
        output.WriteUInt16(Version);
        output.WriteByte(kind);
    }

    /// <summary>
    ///     Reads and checks the start of data.
    /// </summary>
    /// <exception cref="PersistenceException">If it is no data of the format, was written by a newer version, or is of another kind than expected.</exception>
    private static void ReadHeader(BinaryInput input, byte expectedKind)
    {
        if (!BitConverter.IsLittleEndian)
        {
            throw new PersistenceException("The binary format is little endian and can not be read on this processor.");
        }

        if (input.Remaining.Length < Magic.Length || !input.ReadBytes(Magic.Length).SequenceEqual(Magic))
        {
            throw new PersistenceException("This is not data of Arch.Persistence: it does not start with the expected bytes. Was it saved with an older version of Arch.Persistence? The format changed and old files can not be read.");
        }

        var version = input.ReadUInt16();
        if (version > Version)
        {
            throw new PersistenceException($"The data was written in version {version} of the format, this program reads up to {Version}. Update Arch.Persistence to read it.");
        }

        var kind = input.ReadByte();
        if (kind != expectedKind)
        {
            throw new PersistenceException(expectedKind == WorldKind ? "The data holds a single entity, not a world." : "The data holds a world, not a single entity.");
        }
    }

    /// <summary>
    ///     Writes the table of component types that the data refers to.
    /// </summary>
    private static void WriteComponentTable(BinaryOutput output, ComponentEntry[] entries)
    {
        output.WriteInt32(entries.Length);
        foreach (var entry in entries)
        {
            output.WriteString(entry.TypeName);
            output.WriteString(entry.AssemblyName);
            output.WriteInt32(entry.ByteSize);
        }
    }

    /// <summary>
    ///     Reads the table of component types that the data refers to.
    /// </summary>
    private static ComponentEntry[] ReadComponentTable(BinaryInput input)
    {
        var entries = new ComponentEntry[input.ReadCount("component types")];
        for (var index = 0; index < entries.Length; index++)
        {
            entries[index] = new ComponentEntry(input.ReadString(), input.ReadString(), input.ReadInt32());
        }

        return entries;
    }

    /// <summary>
    ///     Writes the id and the version of the first entities. Their world is not saved, the world they are loaded into is another one.
    /// </summary>
    private static void WriteEntities(BinaryOutput output, Entity[] entities, int count)
    {
        var span = output.Writer.GetSpan(count * EntityBytes);
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(index * EntityBytes), entities[index].Id);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(index * EntityBytes + sizeof(int)), entities[index].Version);
        }

        output.Writer.Advance(count * EntityBytes);
    }

    /// <summary>
    ///     Reads the id and the version of the entities of a chunk, the mirror of <see cref="WriteEntities"/>.
    /// </summary>
    private static void ReadEntities(BinaryInput input, WorldRestorer restorer, Chunk chunk, int count)
    {
        var bytes = input.ReadBytes(checked(count * EntityBytes));
        for (var index = 0; index < count; index++)
        {
            restorer.SetEntity(
                chunk,
                index,
                BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(index * EntityBytes)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(index * EntityBytes + sizeof(int))));
        }
    }

    /// <summary>
    ///     Writes the marker that ends data, so that data that was cut off is noticed when it is read.
    /// </summary>
    private static void WriteEnd(BinaryOutput output)
    {
        output.WriteInt32((int)EndMarker);
    }

    /// <summary>
    ///     Reads the marker that ends data.
    /// </summary>
    /// <exception cref="PersistenceException">If the marker is not where it should be.</exception>
    private static void ReadEnd(BinaryInput input)
    {
        if (input.ReadInt32() != (int)EndMarker)
        {
            throw new PersistenceException("The data is damaged: it does not end where it should.");
        }
    }
}

/// <summary>
///     The <see cref="BinaryOutput"/> class
///     writes the basic values of the binary format, little endian, to an <see cref="IBufferWriter{T}"/>.
/// </summary>
internal sealed class BinaryOutput
{
    /// <summary>
    ///     How many bytes are asked for at once when a large block is copied, so a buffer does not have to grow to the size of the whole block.
    /// </summary>
    private const int BlockSize = 1 << 20;

    /// <summary>
    ///     Creates a new <see cref="BinaryOutput"/>.
    /// </summary>
    /// <param name="writer">The <see cref="IBufferWriter{T}"/> everything is written to.</param>
    public BinaryOutput(IBufferWriter<byte> writer)
    {
        Writer = writer;
    }

    /// <summary>
    ///     The <see cref="IBufferWriter{T}"/> everything is written to, for formatters that write to it themselves.
    /// </summary>
    public IBufferWriter<byte> Writer { get; }

    /// <summary>
    ///     Writes one byte.
    /// </summary>
    public void WriteByte(byte value)
    {
        Writer.GetSpan(1)[0] = value;
        Writer.Advance(1);
    }

    /// <summary>
    ///     Writes a 16 bit number.
    /// </summary>
    public void WriteUInt16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Writer.GetSpan(sizeof(ushort)), value);
        Writer.Advance(sizeof(ushort));
    }

    /// <summary>
    ///     Writes a 32 bit number.
    /// </summary>
    public void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Writer.GetSpan(sizeof(int)), value);
        Writer.Advance(sizeof(int));
    }

    /// <summary>
    ///     Writes a text as its length in bytes followed by its UTF-8 bytes.
    /// </summary>
    public void WriteString(string value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        WriteInt32(length);

        var span = Writer.GetSpan(length);
        Encoding.UTF8.GetBytes(value, span);
        Writer.Advance(length);
    }

    /// <summary>
    ///     Copies bytes as they are.
    /// </summary>
    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            var target = Writer.GetSpan(Math.Min(bytes.Length, BlockSize));
            var length = Math.Min(target.Length, bytes.Length);

            bytes.Slice(0, length).CopyTo(target);
            Writer.Advance(length);
            bytes = bytes.Slice(length);
        }
    }
}

/// <summary>
///     The <see cref="BinaryInput"/> class
///     reads the basic values of the binary format, little endian, from bytes. Reading beyond the end is reported as a <see cref="PersistenceException"/>,
///     since it means the data is damaged or cut off.
/// </summary>
internal sealed class BinaryInput
{
    private readonly ReadOnlyMemory<byte> _data;

    /// <summary>
    ///     Creates a new <see cref="BinaryInput"/>.
    /// </summary>
    /// <param name="data">The bytes to read.</param>
    public BinaryInput(ReadOnlyMemory<byte> data)
    {
        _data = data;
    }

    /// <summary>
    ///     How many bytes were read so far.
    /// </summary>
    private int Position { get; set; }

    /// <summary>
    ///     How many bytes there are in total.
    /// </summary>
    public int Length => _data.Length;

    /// <summary>
    ///     The bytes that were not read yet.
    /// </summary>
    public ReadOnlyMemory<byte> Remaining => _data.Slice(Position);

    /// <summary>
    ///     Reads one byte.
    /// </summary>
    public byte ReadByte()
    {
        return Take(1)[0];
    }

    /// <summary>
    ///     Reads a 16 bit number.
    /// </summary>
    public ushort ReadUInt16()
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(Take(sizeof(ushort)));
    }

    /// <summary>
    ///     Reads a 32 bit number.
    /// </summary>
    public int ReadInt32()
    {
        return BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));
    }

    /// <summary>
    ///     Reads a number that says how many of something follow. It can not be negative, and every one of them takes at least one byte,
    ///     so a number that is larger than what is left is a sign of damaged data, not something to allocate memory for.
    /// </summary>
    public int ReadCount(string what)
    {
        var count = ReadInt32();
        if (count < 0 || count > _data.Length - Position)
        {
            throw new PersistenceException($"The data is damaged: it says there are {count} {what}.");
        }

        return count;
    }

    /// <summary>
    ///     Reads a text that was written with <see cref="BinaryOutput.WriteString"/>.
    /// </summary>
    public string ReadString()
    {
        var length = ReadCount("bytes of text");
        return Encoding.UTF8.GetString(Take(length));
    }

    /// <summary>
    ///     Takes the next bytes without copying them.
    /// </summary>
    public ReadOnlySpan<byte> ReadBytes(int length)
    {
        return Take(length);
    }

    /// <summary>
    ///     Skips bytes that somebody else read, for example a formatter that works on <see cref="Remaining"/>.
    /// </summary>
    public void Advance(int length)
    {
        Take(length);
    }

    private ReadOnlySpan<byte> Take(int length)
    {
        if (length < 0 || length > _data.Length - Position)
        {
            throw new PersistenceException("The data ends too early, it is cut off or damaged.");
        }

        var span = _data.Span.Slice(Position, length);
        Position += length;
        return span;
    }
}

/// <summary>
///     The <see cref="BinaryFormatters"/> class
///     holds how components are written in the binary format: the options of MessagePack, and which component types have a formatter of their own.
/// </summary>
/// <remarks>
///     A component without references is plain memory, and plain memory is copied as it is, which is what makes saving fast. Unless a formatter was given for its type:
///     whoever passes a formatter wants it to be used, to save a smaller or a more stable representation of the component for example.
/// </remarks>
internal sealed class BinaryFormatters
{
    private readonly HashSet<Type> _customTypes;

    /// <summary>
    ///     Creates a new <see cref="BinaryFormatters"/>.
    /// </summary>
    /// <param name="options">The <see cref="MessagePackSerializerOptions"/>, the formatters of the user are part of its resolver.</param>
    /// <param name="customFormatters">The formatters the user gave, to find out for which component types there is one.</param>
    public BinaryFormatters(MessagePackSerializerOptions options, IEnumerable<IMessagePackFormatter> customFormatters)
    {
        Options = options;
        _customTypes = customFormatters
            .SelectMany(formatter => formatter.GetType().GetInterfaces())
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IMessagePackFormatter<>))
            .Select(type => type.GetGenericArguments()[0])
            .ToHashSet();
    }

    /// <summary>
    ///     The <see cref="MessagePackSerializerOptions"/> that write and read components with a formatter.
    /// </summary>
    public MessagePackSerializerOptions Options { get; }

    /// <summary>
    ///     If the user gave a formatter for a component type.
    /// </summary>
    /// <param name="type">The component <see cref="Type"/>.</param>
    public bool HasFormatterFor(Type type)
    {
        return _customTypes.Contains(type);
    }
}
