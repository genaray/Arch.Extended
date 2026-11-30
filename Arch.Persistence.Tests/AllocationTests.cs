using System.Buffers;
using System.Runtime.CompilerServices;
using Arch.Core;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     A component of 1 KB that holds no references.
/// </summary>
public struct SmallPayload
{
    public SmallBlock Data;
}

/// <summary>
///     A component of 16 KB that holds no references.
/// </summary>
public struct LargePayload
{
    public LargeBlock Data;
}

[InlineArray(256)]
public struct SmallBlock
{
    private int _element;
}

[InlineArray(4096)]
public struct LargeBlock
{
    private int _element;
}

/// <summary>
///     Checks what saving and loading cost in memory: what a world holds must not be copied or boxed on the way.
/// </summary>
public class AllocationTests
{
    private const int EntityCount = 100_000;
    private const int EntityAllocationLimit = 4 * 1024;

    private World _world = null!;

    [SetUp]
    public void Setup()
    {
        _world = World.Create();
        var entities = new Entity[EntityCount];
        var signature = new Signature(typeof(Transform), typeof(Velocity));
        _world.Create(entities.AsSpan(), in signature, entities.Length);
    }

    [TearDown]
    public void TearDown()
    {
        World.Destroy(_world);
    }

    [Test]
    public void SavingToAStreamDoesNotAllocateForEntitiesOrComponents()
    {
        var serializer = new ArchBinarySerializer();
        using var stream = new MemoryStream(capacity: 8 * 1024 * 1024);
        serializer.Serialize(stream, _world); // Warm up: types, codecs and the pooled buffer are created once.

        stream.Position = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        serializer.Serialize(stream, _world);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        That(allocated, Is.LessThan(16 * 1024), "the world holds 100000 entities, which are 2 MB of data");
    }

    [Test]
    public void LoadingAllocatesLittleMoreThanTheWorldItself()
    {
        var serializer = new ArchBinarySerializer();
        var bytes = serializer.Serialize(_world);
        serializer.Deserialize(bytes);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var restored = serializer.Deserialize(bytes);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        World.Destroy(restored);

        // The chunks, the entity table and the data itself are the world. Anything beyond them would be copies or boxes.
        That(allocated, Is.LessThan(bytes.Length * 5L));
    }

    [Test]
    public void SavingAnEntityToABufferWriterAllocatesAConstantNotTheSizeOfItsComponents()
    {
        var small = AllocatedBySavingAnEntity<SmallPayload>(new ArchBinarySerializer());
        var large = AllocatedBySavingAnEntity<LargePayload>(new ArchBinarySerializer());

        That(small, Is.LessThan(EntityAllocationLimit), "a component of 1 KB");
        That(large, Is.LessThan(EntityAllocationLimit), "a component of 16 KB");
    }

    [Test]
    public void SavingAnEntityAsJsonAllocatesLittle()
    {
        var serializer = new ArchJsonSerializer();
        var world = World.Create();
        var entity = world.Create(new Transform { X = 1 }, new Velocity { Y = 2 });
        var writer = new ArrayBufferWriter<byte>(1024);
        serializer.Serialize(writer, world, entity);

        writer.ResetWrittenCount();
        var before = GC.GetAllocatedBytesForCurrentThread();
        serializer.Serialize(writer, world, entity);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        That(allocated, Is.LessThan(EntityAllocationLimit), "the text and the table of types");
    }

    [Test]
    public void LoadingAnEntityAllocatesLittle()
    {
        var small = AllocatedByLoadingAnEntity<SmallPayload>(new ArchBinarySerializer());
        var large = AllocatedByLoadingAnEntity<LargePayload>(new ArchBinarySerializer());

        That(small, Is.LessThan(EntityAllocationLimit), "a component of 1 KB");
        That(large, Is.LessThan(EntityAllocationLimit), "a component of 16 KB");
    }

    /// <summary>
    ///     What saving an entity of a component takes, which are the table of its types and nothing that depends on the size of the components.
    /// </summary>
    private static long AllocatedBySavingAnEntity<T>(ArchBinarySerializer serializer)
        where T : struct
    {
        var world = World.Create();
        var entity = world.Create(new Transform { X = 1 }, new MetaData { Name = "name" }, default(T));
        var writer = new ArrayBufferWriter<byte>(64 * 1024);
        serializer.Serialize(writer, world, entity);

        writer.ResetWrittenCount();
        var before = GC.GetAllocatedBytesForCurrentThread();
        serializer.Serialize(writer, world, entity);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        World.Destroy(world);
        return allocated;
    }

    /// <summary>
    ///     What loading an entity of a component takes, into a world that has a chunk for it already, apart from the entity itself.
    /// </summary>
    private static long AllocatedByLoadingAnEntity<T>(ArchBinarySerializer serializer)
        where T : struct
    {
        var source = World.Create();
        var entity = source.Create(new Transform { X = 1 }, new MetaData { Name = "name" }, default(T));
        var bytes = serializer.Serialize(source, entity);

        var target = World.Create();
        serializer.Deserialize(target, bytes);
        serializer.Deserialize(target, bytes);

        var before = GC.GetAllocatedBytesForCurrentThread();
        serializer.Deserialize(target, bytes);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        World.Destroy(source);
        World.Destroy(target);
        return allocated;
    }
}
