using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using Arch.Core;
using MessagePack;
using MessagePack.Formatters;
using Utf8Json;
using Utf8Json.Resolvers;

namespace Arch.Persistence;

/// <summary>
///     The <see cref="IArchSerializer"/> interface
///     represents an interface with shared methods to (de)serialize worlds and entities.
///     <remarks>It might happen that the serialized object is too large to fit into a regular c# byte-array. In this case use the <see cref="IBufferWriter{T}"/>-API.</remarks>
/// </summary>
public interface IArchSerializer
{
    /// <summary>
    ///     Serializes an <see cref="Entity"/> to a <see cref="byte"/>-array.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    byte[] Serialize(World world, Entity entity);

    /// <summary>
    ///     Serializes an <see cref="Entity"/> to a <see cref="Stream"/> e.g. a File or existing array.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    void Serialize(Stream stream, World world, Entity entity);

    /// <summary>
    ///     Serializes an <see cref="Entity"/> to a <see cref="IBufferWriter{T}"/> e.g. a File or existing array.
    /// </summary>
    /// <param name="writer">The <see cref="IBufferWriter{T}"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    void Serialize(IBufferWriter<byte> writer, World world, Entity entity);

    /// <summary>
    ///     Deserializes an <see cref="Entity"/> from its bytes to an real <see cref="Entity"/> in a <see cref="World"/>.
    ///     <remarks>The new <see cref="Entity.Id"/> and <see cref="Entity.WorldId"/> will differ.</remarks>
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    /// <returns></returns>
    Entity Deserialize(World world, byte[] entity);

    /// <summary>
    ///     Deserializes an <see cref="Entity"/> from its bytes to an real <see cref="Entity"/> in a <see cref="World"/>.
    ///     <remarks>The new <see cref="Entity.Id"/> and <see cref="Entity.WorldId"/> will differ.</remarks>
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <returns></returns>
    Entity Deserialize(Stream stream, World world);

    /// <summary>
    ///     Serializes a <see cref="World"/> to a <see cref="byte"/>-array.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    byte[] Serialize(World world);

    /// <summary>
    ///     Serializes a <see cref="World"/> to a <see cref="Stream"/>.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    void Serialize(Stream stream, World world);

    /// <summary>
    ///     Serializes a <see cref="World"/> to a <see cref="IBufferWriter{T}"/>.
    /// </summary>
    /// <param name="writer">The <see cref="IBufferWriter{T}"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    void Serialize(IBufferWriter<byte> writer, World world);

    /// <summary>
    ///     Deserializes a byte-array into a <see cref="World"/>.
    /// </summary>
    /// <param name="world">The <see cref="World"/> as an byte-array.</param>
    /// <returns>The new <see cref="World"/>.</returns>
    World Deserialize(byte[] world);

    /// <summary>
    ///     Deserializes a byte-array into a <see cref="World"/>.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/>.</param>
    /// <returns>The new <see cref="World"/>.</returns>
    World Deserialize(Stream stream);
}

/// <summary>
///     The <see cref="ArchBinarySerializer"/> class
///     represents a binary serializer for arch to (de)serialize single entities and whole worlds by binary.
/// </summary>
/// <remarks>
///     <para>
///         Components that hold no references are saved as the block of memory they are, which makes saving and loading fast: millions of entities take a fraction of a second.
///         Components that hold references, for example a string, are saved one by one with MessagePack. Pass formatters of your own for component types that MessagePack does not know how to save. A formatter is used for every component type it is for, also for one without references that would otherwise be copied as memory.
///     </para>
///     <para>
///         Component types are saved by name, so data can be loaded in another run of the program in which the components were used in another order, or not at all yet.
///         A component that was renamed or moved is found with <see cref="PersistenceOptions.ResolveType"/>. The size of a component is saved too, a component that grew since can not be read and is reported.
///     </para>
///     <para>
///         The serializer holds no state of the data it works on, one instance can be used from several threads at the same time.
///     </para>
///     <para>
///         How it fits together: this class only chooses where the bytes go to or come from (an array, a <see cref="Stream"/> or an <see cref="IBufferWriter{T}"/>) and turns the problems of MessagePack into a <see cref="PersistenceException"/>.
///         What is written and read, and in which order, is in <see cref="BinaryFormat"/>. Component types are found by <see cref="ComponentTypes"/>, their values are copied by a <see cref="ComponentCodec"/>
///         and a loaded world is put together by a <see cref="WorldRestorer"/>.
///     </para>
/// </remarks>
public class ArchBinarySerializer : IArchSerializer
{
    /// <summary>
    ///     The size of the buffer that is written to a stream with.
    /// </summary>
    private const int StreamBufferSize = 80 * 1024;

    private readonly BinaryFormatters _formatters;
    private readonly ComponentTypes _types;

    /// <summary>
    ///     Creates a new <see cref="ArchBinarySerializer"/>.
    /// </summary>
    /// <param name="customFormatters">The formatters of component types that MessagePack does not know how to save.</param>
    public ArchBinarySerializer(params IMessagePackFormatter[] customFormatters)
        : this(new PersistenceOptions(), customFormatters)
    {
    }

    /// <summary>
    ///     Creates a new <see cref="ArchBinarySerializer"/>.
    /// </summary>
    /// <param name="options">The <see cref="PersistenceOptions"/>.</param>
    /// <param name="customFormatters">The formatters of component types that MessagePack does not know how to save.</param>
    public ArchBinarySerializer(PersistenceOptions options, params IMessagePackFormatter[] customFormatters)
    {
        _types = new ComponentTypes(options);
        var messagePack = MessagePackSerializerOptions.Standard.WithResolver(
            MessagePack.Resolvers.CompositeResolver.Create(
                customFormatters.Append(new EntityMessagePackFormatter()).ToList(),
                new List<IFormatterResolver>
                {
                    MessagePack.Resolvers.BuiltinResolver.Instance,
                    MessagePack.Resolvers.ContractlessStandardResolverAllowPrivate.Instance
                }));
        _formatters = new BinaryFormatters(messagePack, customFormatters);
    }

    /// <inheritdoc/>
    public byte[] Serialize(World world, Entity entity)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Serialize(buffer, world, entity);
        return buffer.WrittenSpan.ToArray();
    }

    /// <inheritdoc/>
    public void Serialize(Stream stream, World world, Entity entity)
    {
        WriteToStream(stream, buffer => Serialize(buffer, world, entity));
    }

    /// <inheritdoc/>
    public void Serialize(IBufferWriter<byte> writer, World world, Entity entity)
    {
        BinaryFormat.WriteEntity(new BinaryOutput(writer), world, entity, _formatters);
    }

    /// <inheritdoc/>
    public Entity Deserialize(World world, byte[] entity)
    {
        return Read(entity, input => BinaryFormat.ReadEntity(input, world, _types, _formatters));
    }

    /// <inheritdoc/>
    public Entity Deserialize(Stream stream, World world)
    {
        return Read(StreamBytes.ReadAll(stream), input => BinaryFormat.ReadEntity(input, world, _types, _formatters));
    }

    /// <inheritdoc/>
    public byte[] Serialize(World world)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Serialize(buffer, world);
        return buffer.WrittenSpan.ToArray();
    }

    /// <inheritdoc/>
    public void Serialize(Stream stream, World world)
    {
        WriteToStream(stream, buffer => Serialize(buffer, world));
    }

    /// <inheritdoc/>
    public void Serialize(IBufferWriter<byte> writer, World world)
    {
        BinaryFormat.WriteWorld(new BinaryOutput(writer), world, _formatters);
    }

    /// <inheritdoc/>
    public World Deserialize(byte[] world)
    {
        return Read(world, input => BinaryFormat.ReadWorld(input, _types, _formatters));
    }

    /// <inheritdoc/>
    public World Deserialize(Stream stream)
    {
        return Read(StreamBytes.ReadAll(stream), input => BinaryFormat.ReadWorld(input, _types, _formatters));
    }

    private static void WriteToStream(Stream stream, Action<IBufferWriter<byte>> write)
    {
        using var buffer = new StreamBufferWriter(stream, StreamBufferSize, false);
        write(buffer);
        buffer.Flush();
    }

    /// <summary>
    ///     Reads from bytes and turns what the formatters of MessagePack complain about into a <see cref="PersistenceException"/>.
    /// </summary>
    private static T Read<T>(ReadOnlyMemory<byte> data, Func<BinaryInput, T> read)
    {
        try
        {
            return read(new BinaryInput(data));
        }
        catch (MessagePackSerializationException exception)
        {
            throw new PersistenceException($"The data of a component could not be read: {exception.Message}", exception);
        }
    }
}

/// <summary>
///     The <see cref="ArchJsonSerializer"/> class
///     represents a json serializer for arch to (de)serialize single entities and whole worlds as json. It is meant for data that is read by people, for example for tests, tools and debugging, it is far slower and larger than <see cref="ArchBinarySerializer"/>.
/// </summary>
/// <remarks>
///     <para>
///         Component types are saved by name, see <see cref="ArchBinarySerializer"/>. The serializer holds no state of the data it works on, one instance can be used from several threads at the same time.
///     </para>
///     <para>
///         How it fits together: this class turns the problems of Utf8Json into a <see cref="PersistenceException"/> and reads from arrays and streams. What is written and read, and in which order, is in <see cref="JsonFormat"/>,
///         which shares the finding of component types, the copying of component values and the building of a loaded world with the binary format.
///     </para>
/// </remarks>
public class ArchJsonSerializer : IArchSerializer
{
    private readonly IJsonFormatterResolver _resolver;
    private readonly ComponentTypes _types;

    /// <summary>
    ///     Creates a new <see cref="ArchJsonSerializer"/>.
    /// </summary>
    /// <param name="customFormatters">The formatters of component types that Utf8Json does not know how to save.</param>
    public ArchJsonSerializer(params IJsonFormatter[] customFormatters)
        : this(new PersistenceOptions(), customFormatters, Array.Empty<IJsonFormatterResolver>())
    {
    }

    /// <summary>
    ///     Creates a new <see cref="ArchJsonSerializer"/>.
    /// </summary>
    /// <param name="options">The <see cref="PersistenceOptions"/>.</param>
    /// <param name="customFormatters">The formatters of component types that Utf8Json does not know how to save.</param>
    public ArchJsonSerializer(PersistenceOptions options, params IJsonFormatter[] customFormatters)
        : this(options, customFormatters, Array.Empty<IJsonFormatterResolver>())
    {
    }

    /// <summary>
    ///     Creates a new <see cref="ArchJsonSerializer"/>.
    /// </summary>
    /// <param name="customFormatters">The formatters of component types that Utf8Json does not know how to save.</param>
    /// <param name="customResolvers">Resolvers that are asked before the standard ones.</param>
    public ArchJsonSerializer(IJsonFormatter[] customFormatters, IJsonFormatterResolver[] customResolvers)
        : this(new PersistenceOptions(), customFormatters, customResolvers)
    {
    }

    /// <summary>
    ///     Creates a new <see cref="ArchJsonSerializer"/>.
    /// </summary>
    /// <param name="options">The <see cref="PersistenceOptions"/>.</param>
    /// <param name="customFormatters">The formatters of component types that Utf8Json does not know how to save.</param>
    /// <param name="customResolvers">Resolvers that are asked before the standard ones.</param>
    public ArchJsonSerializer(PersistenceOptions options, IJsonFormatter[] customFormatters, IJsonFormatterResolver[] customResolvers)
    {
        _types = new ComponentTypes(options);
        _resolver = CompositeResolver.Create(
            customFormatters
                .Append(new EntityJsonFormatter())
                .Append(new Utf8Json.Formatters.NullableFormatter<Entity>())
                .ToArray(),
            customResolvers.Concat(new[]
            {
                EnumResolver.UnderlyingValue,
                StandardResolver.AllowPrivateExcludeNullSnakeCase,
                BuiltinResolver.Instance,
                DynamicGenericResolver.Instance
            }).ToArray());
    }

    /// <summary>
    ///     Writes a world as json text.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    public string ToJson(World world)
    {
        return Encoding.UTF8.GetString(Serialize(world));
    }

    /// <summary>
    ///     Writes an entity as json text.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>.</param>
    public string ToJson(World world, Entity entity)
    {
        return Encoding.UTF8.GetString(Serialize(world, entity));
    }

    /// <summary>
    ///     Reads a world from json text.
    /// </summary>
    /// <param name="jsonWorld">The json text.</param>
    public World FromJson(string jsonWorld)
    {
        return Deserialize(Encoding.UTF8.GetBytes(jsonWorld));
    }

    /// <summary>
    ///     Reads an entity from json text and creates it in a world.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="jsonEntity">The json text.</param>
    public Entity FromJson(World world, string jsonEntity)
    {
        return Deserialize(world, Encoding.UTF8.GetBytes(jsonEntity));
    }

    /// <inheritdoc/>
    public byte[] Serialize(World world, Entity entity)
    {
        return JsonFormat.WriteEntity(world, entity, _resolver);
    }

    /// <inheritdoc/>
    public void Serialize(Stream stream, World world, Entity entity)
    {
        stream.Write(Serialize(world, entity));
    }

    /// <inheritdoc/>
    public void Serialize(IBufferWriter<byte> writer, World world, Entity entity)
    {
        writer.Write(Serialize(world, entity));
    }

    /// <inheritdoc/>
    public Entity Deserialize(World world, byte[] entity)
    {
        return Read(entity, (ref JsonReader reader, int _) => JsonFormat.ReadEntity(ref reader, world, _types, _resolver));
    }

    /// <inheritdoc/>
    public Entity Deserialize(Stream stream, World world)
    {
        return Read(StreamBytes.ReadAll(stream), (ref JsonReader reader, int _) => JsonFormat.ReadEntity(ref reader, world, _types, _resolver));
    }

    /// <inheritdoc/>
    public byte[] Serialize(World world)
    {
        return JsonFormat.WriteWorld(world, _resolver);
    }

    /// <inheritdoc/>
    public void Serialize(Stream stream, World world)
    {
        stream.Write(Serialize(world));
    }

    /// <inheritdoc/>
    public void Serialize(IBufferWriter<byte> writer, World world)
    {
        writer.Write(Serialize(world));
    }

    /// <inheritdoc/>
    public World Deserialize(byte[] world)
    {
        return Read(world, (ref JsonReader reader, int length) => JsonFormat.ReadWorld(ref reader, _types, _resolver, length));
    }

    /// <inheritdoc/>
    public World Deserialize(Stream stream)
    {
        return Read(StreamBytes.ReadAll(stream), (ref JsonReader reader, int length) => JsonFormat.ReadWorld(ref reader, _types, _resolver, length));
    }

    private delegate T ReadJson<out T>(ref JsonReader reader, int length);

    /// <summary>
    ///     Reads from json and turns what Utf8Json complains about into a <see cref="PersistenceException"/>. Utf8Json can run out of its data while it builds its message for
    ///     a text that does not end, which is an <see cref="IndexOutOfRangeException"/> and also means the data is damaged.
    /// </summary>
    private static T Read<T>(ReadOnlyMemory<byte> data, ReadJson<T> read)
    {
        try
        {
            var segment = AsSegment(data);
            var reader = new JsonReader(segment.Array!, segment.Offset);
            return read(ref reader, data.Length);
        }
        catch (Exception exception) when (exception is JsonParsingException or IndexOutOfRangeException)
        {
            throw new PersistenceException($"The data is not valid json: {exception.Message}", exception);
        }
    }

    /// <summary>
    ///     Utf8Json reads from arrays only. Memory that is an array, which is nearly always the case, is read where it is.
    /// </summary>
    private static ArraySegment<byte> AsSegment(ReadOnlyMemory<byte> data)
    {
        if (MemoryMarshal.TryGetArray(data, out var segment) && segment.Array is not null)
        {
            return segment;
        }

        return new ArraySegment<byte>(data.ToArray());
    }
}

/// <summary>
///     The <see cref="PersistenceOptions"/> class
///     holds what can be set for a serializer, apart from the formatters of custom component types.
/// </summary>
public sealed class PersistenceOptions
{
    /// <summary>
    ///     Finds the <see cref="Type"/> of a component that was saved under a name, which is asked first. Return <c>null</c> to let the serializer look for the type itself.
    ///     Use it to load data that was saved before a component was renamed or moved to another namespace or assembly.
    /// </summary>
    /// <remarks>
    ///     The first argument is the full name of the type as it was saved, for example <c>Game.Position</c>, the second the name of its assembly, for example <c>Game</c>.
    /// </remarks>
    public Func<string, string, Type?>? ResolveType { get; set; }

    /// <summary>
    ///     If <c>true</c>, only the types <see cref="ResolveType"/> returns are loaded, every other name in the data is reported as unknown.
    ///     Turn it on for data that does not come from you, for example from other players: the names in data decide which types are created and handed to the formatters,
    ///     and this makes the list of them yours.
    /// </summary>
    public bool OnlyResolvedTypes { get; set; }
}

/// <summary>
///     The <see cref="PersistenceException"/> class
///     is thrown if data can not be turned into a world or an entity, for example because it was damaged, was written by a newer version, or holds a component type the program does not know.
///     The message says what is wrong and, if possible, what to do about it.
/// </summary>
public sealed class PersistenceException : Exception
{
    /// <summary>
    ///     Creates a new <see cref="PersistenceException"/>.
    /// </summary>
    /// <param name="message">What is wrong.</param>
    public PersistenceException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a new <see cref="PersistenceException"/>.
    /// </summary>
    /// <param name="message">What is wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public PersistenceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
///     The <see cref="StreamBytes"/> class
///     reads whole streams. The data of a world is read as a whole to be placed into chunks, so there is no use in reading it bit by bit.
/// </summary>
internal static class StreamBytes
{
    /// <summary>
    ///     Reads what is left of a stream.
    /// </summary>
    public static ReadOnlyMemory<byte> ReadAll(Stream stream)
    {
        if (stream is MemoryStream memory && memory.TryGetBuffer(out var buffer))
        {
            var rest = new ReadOnlyMemory<byte>(buffer.Array, buffer.Offset + (int)memory.Position, (int)(memory.Length - memory.Position));
            memory.Position = memory.Length;
            return rest;
        }

        var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new ReadOnlyMemory<byte>(copy.GetBuffer(), 0, (int)copy.Length);
    }
}
