using System.Buffers;
using Arch.Core;
using Arch.Core.Extensions.Dangerous;
using MessagePack;
using MessagePack.Formatters;
using Utf8Json;

namespace Arch.Persistence;

/// <summary>
///     Provides the id of the <see cref="World"/> being deserialized in the current thread, for <see cref="Entity"/>
///     formatting.
/// </summary>
internal static class RestoringWorld
{
    [ThreadStatic]
    private static int? _id;

    /// <summary>
    ///     The id of the world currently being restored on the executing thread.
    /// </summary>
    public static int Id => _id ?? throw new InvalidOperationException(
        $"No world is being restored on this thread. {nameof(RestoringWorld)}.{nameof(Enter)} must be called first.");

    /// <summary>
    ///     Sets the world being restored on the executing thread.
    /// </summary>
    /// <param name="world">The world being restored.</param>
    /// <returns>A <see cref="Scope"/> instance that should be disposed when world deserialization is done.</returns>
    public static Scope Enter(World world)
    {
        var scope = new Scope(_id);
        _id = world.Id;
        return scope;
    }

    /// <summary>
    ///     Copies an entity with the <see cref="Entity.WorldId"/> set to the id of the world being deserialized on the
    ///     executing thread.
    /// </summary>
    /// <param name="entity">An entity.</param>
    /// <returns>A copy of the entity with an updated world id, or the original entity if <see cref="Entity.Null"/> or
    /// default.</returns>
    public static Entity SetWorldId(Entity entity)
    {
        return SetWorldId(entity, Id);
    }

    /// <summary>
    ///     Copies an entity with the <see cref="Entity.WorldId"/> set to the provided world id.
    /// </summary>
    /// <param name="entity">An entity.</param>
    /// <param name="worldId">The world id to set on the returned entity.</param>
    /// <returns>A copy of the entity with an updated world id, or the original entity if <see cref="Entity.Null"/> or
    /// default.</returns>
    public static Entity SetWorldId(Entity entity, int worldId)
    {
        if (entity == Entity.Null || entity == default)
        {
            return entity;
        }

        return DangerousEntityExtensions.CreateEntityStruct(entity.Id, worldId, entity.Version);
    }

    /// <summary>
    ///     Stores the id of the <see cref="World"/> previously set on the executing thread. This allows a thread to
    ///     perform other serialization work, like calling <see cref="IArchSerializer.Deserialize(World, byte[])"/>
    ///     on a different world, while using the correct id in each context.
    /// </summary>
    public readonly struct Scope : IDisposable
    {
        private readonly int? _previousId;

        public Scope(int? previousId)
        {
            _previousId = previousId;
        }

        public void Dispose()
        {
            _id = _previousId;
        }
    }
}

/// <summary>
///     Serializes JSON <see cref="Entity"/> values without world id (for efficiency) and deserializes with the
///     correct world id.
/// </summary>
internal sealed class EntityJsonFormatter : IJsonFormatter<Entity>
{
    /// <inheritdoc />
    public void Serialize(ref JsonWriter writer, Entity value, IJsonFormatterResolver formatterResolver)
    {
        writer.WriteBeginObject();
        writer.WritePropertyName("id");
        writer.WriteInt32(value.Id);
        writer.WriteValueSeparator();
        writer.WritePropertyName("version");
        writer.WriteInt32(value.Version);
        writer.WriteEndObject();
    }

    /// <inheritdoc />
    public Entity Deserialize(ref JsonReader reader, IJsonFormatterResolver formatterResolver)
    {
        var id = 0;
        var worldId = 0;
        var version = 0;
        var count = 0;

        reader.ReadIsBeginObjectWithVerify();
        while (!reader.ReadIsEndObjectWithSkipValueSeparator(ref count))
        {
            var name = reader.ReadPropertyNameSegmentRaw().AsSpan();
            if (name.SequenceEqual("id"u8))
            {
                id = reader.ReadInt32();
            }
            else if (name.SequenceEqual("world_id"u8))
            {
                worldId = reader.ReadInt32();
            }
            else if (name.SequenceEqual("version"u8))
            {
                version = reader.ReadInt32();
            }
            else
            {
                reader.ReadNextBlock();
            }
        }

        return RestoringWorld.SetWorldId(DangerousEntityExtensions.CreateEntityStruct(id, worldId, version));
    }
}

/// <summary>
///     Serializes binary <see cref="Entity"/> values without world id (for efficiency) and deserializes with the
///     correct world id.
/// </summary>
internal sealed class EntityMessagePackFormatter : IMessagePackFormatter<Entity>
{
    /// <inheritdoc />
    public void Serialize(ref MessagePackWriter writer, Entity value, MessagePackSerializerOptions options)
    {
        writer.WriteMapHeader(2);
        writer.WriteString("Id"u8);
        writer.Write(value.Id);
        writer.WriteString("Version"u8);
        writer.Write(value.Version);
    }

    /// <inheritdoc />
    public Entity Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        var id = 0;
        var worldId = 0;
        var version = 0;

        Span<byte> buffer = stackalloc byte[16];
        var count = reader.ReadMapHeader();
        for (var index = 0; index < count; index++)
        {
            var key = buffer.Slice(0, ReadKey(ref reader, buffer));
            if (key.SequenceEqual("Id"u8))
            {
                id = reader.ReadInt32();
            }
            else if (key.SequenceEqual("WorldId"u8))
            {
                worldId = reader.ReadInt32();
            }
            else if (key.SequenceEqual("Version"u8))
            {
                version = reader.ReadInt32();
            }
            else
            {
                reader.Skip();
            }
        }

        return RestoringWorld.SetWorldId(DangerousEntityExtensions.CreateEntityStruct(id, worldId, version));
    }

    /// <summary>
    ///     Reads the next map key from a reader and writes it to a buffer.
    /// </summary>
    /// <param name="reader">Provides bytes from a serialized source.</param>
    /// <param name="buffer">Buffer to read bytes into.</param>
    /// <returns>The number of bytes written to <paramref name="buffer"/>, or zero if the key doesn't fit in the buffer
    /// and should be skipped.</returns>
    private static int ReadKey(ref MessagePackReader reader, scoped Span<byte> buffer)
    {
        if (reader.TryReadStringSpan(out var key))
        {
            return key.TryCopyTo(buffer) ? key.Length : 0;
        }

        var sequence = reader.ReadStringSequence();
        if (sequence is not { } bytes || bytes.Length > buffer.Length)
        {
            return 0;
        }

        bytes.CopyTo(buffer);
        return (int)bytes.Length;
    }
}
