using System.Buffers;
using Arch.Core;
using Arch.Core.Extensions;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

public record struct Velocity
{
    public float X;
    public float Y;
}

public record struct Target
{
    public Entity Entity;
}

public record struct Marker;

public record struct Renamed
{
    public int Value;
}

/// <summary>
///     Checks that a world that was loaded behaves like the world that was saved, for both formats.
/// </summary>
public abstract class RestoredWorldTests
{
    private readonly IArchSerializer _serializer;

    protected RestoredWorldTests(IArchSerializer serializer)
    {
        _serializer = serializer;
    }

    private World Restore(World world)
    {
        return _serializer.Deserialize(_serializer.Serialize(world));
    }

    private static List<Entity> All<T>(World world)
    {
        var entities = new List<Entity>();
        world.Query(new QueryDescription().WithAll<T>(), (Entity entity) => entities.Add(entity));
        return entities;
    }

    [Test]
    public void RestoredEntitiesAreAlive()
    {
        var world = World.Create();
        for (var index = 0; index < 5; index++)
        {
            world.Create(new Transform { X = index });
        }

        var restored = Restore(world);

        var entities = All<Transform>(restored);
        That(entities, Has.Count.EqualTo(5));
        That(entities.All(restored.IsAlive), Is.True);
        That(entities.All(entity => restored.GetEntityData(entity).Version == entity.Version), Is.True);
    }

    [Test]
    public void ComponentValuesSurvive()
    {
        var world = World.Create();
        for (var index = 0; index < 1000; index++)
        {
            world.Create(new Transform { X = index, Y = index * 2 }, new Velocity { Y = 1 });
        }

        var restored = Restore(world);

        var sum = 0f;
        restored.Query(new QueryDescription().WithAll<Transform, Velocity>(), (ref Transform transform, ref Velocity velocity) => sum += transform.X + transform.Y + velocity.Y);
        That(sum, Is.EqualTo(Enumerable.Range(0, 1000).Sum(index => index * 3 + 1)));
    }

    [Test]
    public void DestroyedEntitiesStayDeadAndTheirIdsComeBackWithANewVersion()
    {
        var world = World.Create();
        var entities = Enumerable.Range(0, 6).Select(index => world.Create(new Transform { X = index })).ToArray();
        world.Destroy(entities[1]);
        world.Destroy(entities[4]);

        var restored = Restore(world);

        That(restored.IsAlive(entities[1]), Is.False);
        That(restored.IsAlive(entities[4]), Is.False);
        That(restored.Size, Is.EqualTo(4));

        var first = restored.Create(new Transform());
        var second = restored.Create(new Transform());
        var third = restored.Create(new Transform());

        That(new[] { first.Id, second.Id }, Is.EquivalentTo(new[] { 1, 4 }));
        That(first.Version, Is.EqualTo(2));
        That(second.Version, Is.EqualTo(2));
        That(third.Id, Is.EqualTo(6));
        That(restored.IsAlive(entities[1]), Is.False);
    }

    [Test]
    public void ChunksThatAreNotFullAndHolesInThemAreKept()
    {
        var world = World.Create();
        var entities = Enumerable.Range(0, 2000).Select(index => world.Create(new Transform { X = index })).ToList();
        foreach (var entity in entities.Where((_, index) => index % 7 == 0))
        {
            world.Destroy(entity);
        }

        var restored = Restore(world);

        float Sum(World target)
        {
            var sum = 0f;
            target.Query(new QueryDescription().WithAll<Transform>(), (ref Transform transform) => sum += transform.X);
            return sum;
        }

        That(restored.Size, Is.EqualTo(world.Size));
        That(Sum(restored), Is.EqualTo(Sum(world)));
    }

    [Test]
    public void ArchetypesAndTagsAreKept()
    {
        var world = World.Create();
        world.Create(new Transform());
        world.Create(new Transform(), new Velocity());
        world.Create(new Marker(), new Velocity());

        var restored = Restore(world);

        That(restored.Archetypes.Count, Is.EqualTo(world.Archetypes.Count));
        That(All<Marker>(restored), Has.Count.EqualTo(1));
        That(All<Velocity>(restored), Has.Count.EqualTo(2));
    }

    [Test]
    public void AnEmptyWorldCanBeRestored()
    {
        That(Restore(World.Create()).Size, Is.EqualTo(0));
    }

    [Test]
    public void ComponentsThatHoldReferencesAreKept()
    {
        var world = World.Create();
        world.Create(new MetaData { Name = "hello" }, new Transform { X = 5 });
        world.Create(new MetaData { Name = null! }, new Transform { X = 6 });

        var restored = Restore(world);

        var names = new List<string?>();
        restored.Query(new QueryDescription().WithAll<MetaData>(), (ref MetaData data) => names.Add(data.Name));
        That(names, Is.EquivalentTo(new string?[] { "hello", null }));
    }

    [Test]
    public void EntitiesPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        world.Create(new Target { Entity = target });

        var restored = Restore(world);

        var pointing = All<Target>(restored).Single();
        var pointedAt = restored.Get<Target>(pointing).Entity;
        That(restored.IsAlive(pointedAt), Is.True);
        That(restored.Get<Transform>(pointedAt).X, Is.EqualTo(1));
    }

    [Test]
    public void RestoredEntitiesCanBeChangedAndDestroyed()
    {
        var world = World.Create();
        world.Create(new Transform { X = 1 });
        var restored = Restore(world);
        var entity = All<Transform>(restored).Single();

        restored.Add(entity, new Velocity { Y = 3 });
        That(restored.Get<Velocity>(entity).Y, Is.EqualTo(3));
        That(restored.IsAlive(entity), Is.True);

        restored.Remove<Velocity>(entity);
        restored.Destroy(entity);
        That(restored.IsAlive(entity), Is.False);
        That(restored.Size, Is.EqualTo(0));
    }

    [Test]
    public void ARestoredWorldIsNotTheSavedWorld()
    {
        var world = World.Create();
        var entity = world.Create(new Transform { X = 1 });
        var restored = Restore(world);

        restored.Set(All<Transform>(restored).Single(), new Transform { X = 99 });

        That(world.Get<Transform>(entity).X, Is.EqualTo(1));
        That(All<Transform>(restored).Single().WorldId, Is.EqualTo(restored.Id));
    }

    [Test]
    public void ALargeWorldIsRestored()
    {
        var world = World.Create();
        var entities = new Entity[50_000];
        var signature = new Signature(typeof(Transform), typeof(Velocity));
        world.Create(entities.AsSpan(), in signature, entities.Length);

        var restored = Restore(world);

        That(restored.Size, Is.EqualTo(50_000));
        That(All<Transform>(restored).All(restored.IsAlive), Is.True);
    }

    [Test]
    public void ASingleEntityIsRestoredIntoAnotherWorld()
    {
        var world = World.Create();
        var entity = world.Create(new Transform { X = 4 }, new MetaData { Name = "x" });

        var target = World.Create();
        var restored = _serializer.Deserialize(target, _serializer.Serialize(world, entity));

        That(target.IsAlive(restored), Is.True);
        That(target.Get<Transform>(restored).X, Is.EqualTo(4));
        That(target.Get<MetaData>(restored).Name, Is.EqualTo("x"));
    }

    [Test]
    public void StreamsAndBufferWritersWriteTheSameAsBytes()
    {
        var world = World.Create();
        var entity = world.Create(new Transform { X = 2 });

        using var stream = new MemoryStream();
        _serializer.Serialize(stream, world);
        var writer = new ArrayBufferWriter<byte>();
        _serializer.Serialize(writer, world);

        That(stream.ToArray(), Is.EqualTo(_serializer.Serialize(world)));
        That(writer.WrittenSpan.ToArray(), Is.EqualTo(_serializer.Serialize(world)));

        stream.Position = 0;
        That(_serializer.Deserialize(stream).Size, Is.EqualTo(1));

        using var entityStream = new MemoryStream();
        _serializer.Serialize(entityStream, world, entity);
        var entityWriter = new ArrayBufferWriter<byte>();
        _serializer.Serialize(entityWriter, world, entity);

        That(entityStream.ToArray(), Is.EqualTo(_serializer.Serialize(world, entity)));
        That(entityWriter.WrittenSpan.ToArray(), Is.EqualTo(_serializer.Serialize(world, entity)));

        entityStream.Position = 0;
        That(_serializer.Deserialize(entityStream, World.Create()).Id, Is.EqualTo(0));
    }

    [Test]
    public void SavingAnEntityThatDoesNotExistIsRefused()
    {
        var world = World.Create();
        var entity = world.Create(new Transform());
        world.Destroy(entity);

        Throws<ArgumentException>(() => _serializer.Serialize(world, entity));
    }

    [Test]
    public void OneSerializerWorksOnSeveralThreads()
    {
        var world = World.Create();
        for (var index = 0; index < 500; index++)
        {
            world.Create(new Transform { X = index }, new MetaData { Name = index.ToString() });
        }

        var sizes = Enumerable.Range(0, 8).AsParallel().Select(_ => Restore(world).Size).ToArray();

        That(sizes, Is.All.EqualTo(500));
    }
}

public class BinaryRestoredWorldTests : RestoredWorldTests
{
    public BinaryRestoredWorldTests() : base(new ArchBinarySerializer())
    {
    }
}

public class JsonRestoredWorldTests : RestoredWorldTests
{
    public JsonRestoredWorldTests() : base(new ArchJsonSerializer())
    {
    }
}
