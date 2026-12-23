using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

/// <summary>
///     Reference-less struct with a nested struct field that holds an <see cref="Entity"/>.
/// </summary>
public record struct TargetContainer
{
    public int Before;
    public Target Target;
    public int After;
}

/// <summary>
///     Reference-less struct with a nullable <see cref="Entity"/>.
/// </summary>
public record struct OptionalTarget
{
    public int Before;
    public Entity? Entity;
    public int After;
}

/// <summary>
///     Reference-less struct with two <see cref="Entity"/> fields, one of them inside a nested struct.
/// </summary>
public record struct TwoTargets
{
    public int Before;
    public Target First;
    public Entity Second;
    public int After;
}

/// <summary>
///     Reference-less struct with a constructor that sets four bytes immediately before the <see cref="Entity"/> to -1.
/// </summary>
public record struct PrefilledTarget()
{
    public long First;
    public int Second = -1;
    public Entity Entity;
}

/// <summary>
///     Reference-less struct with a nullable struct field whose constructor sets a field to -1.
/// </summary>
public record struct OptionalPrefilledTarget
{
    public int Before;
    public PrefilledTarget? Target;
    public int After;
}

/// <summary>
///     Reference-less struct with a constructor that sets its first 12 bytes (<see cref="Entity"/> size) to -1.
/// </summary>
public record struct Prefilled()
{
    public long First = -1;
    public int Second = -1;
}

/// <summary>
///     Reference-less struct with an explicit layout but no overlapping fields.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public record struct ExplicitTarget
{
    [FieldOffset(0)]
    public int Before;

    [FieldOffset(4)]
    public Entity Entity;

    [FieldOffset(16)]
    public int After;
}

/// <summary>
///     Reference-less struct with an explicit layout and overlapping fields.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public record struct EntityWithOverlap
{
    [FieldOffset(0)]
    public Entity Entity;

    [FieldOffset(0)]
    public Prefilled Prefilled;
}

/// <summary>
///     Reference-less inline array of structs that hold an <see cref="Entity"/>.
/// </summary>
[InlineArray(Length)]
public struct TargetArray
{
    public const int Length = 3;
    private Target _element;
}

/// <summary>
///     Reference-less inline array of structs without an <see cref="Entity"/>.
/// </summary>
[InlineArray(Length)]
public struct VelocityArray
{
    public const int Length = 4;
    private Velocity _element;
}

/// <summary>
///     Reference-less struct with an <see cref="Entity"/> then an inline array without one.
/// </summary>
public record struct TargetWithVelocities
{
    public Entity Entity;
    public VelocityArray Velocities;
}

/// <summary>
///     Reference-less struct with four bool fields before an <see cref="Entity"/>. A bool is one byte in managed
///     memory but four bytes when marshaled.
/// </summary>
public record struct FlaggedTarget
{
    public bool First;
    public bool Second;
    public bool Third;
    public bool Fourth;
    public Entity Entity;
}

/// <summary>
///     Reference-less inline array of structs with different managed and marshaled sizes.
/// </summary>
[InlineArray(Length)]
public struct FlaggedTargetArray
{
    public const int Length = 3;
    private FlaggedTarget _element;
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
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
    }

    [Test]
    public void NestedEntitiesPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        world.Create(new TargetContainer { Target = new Target { Entity = target }, Before = 7, After = 3 });

        var restored = Restore(world);
        world.Set(target, new Transform { X = 2 });

        var pointing = restored.Get<TargetContainer>(All<TargetContainer>(restored).Single());
        var pointedAt = pointing.Target.Entity;
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
        That(pointedAt.Get<Transform>().X, Is.EqualTo(1));
        That(pointing.Before, Is.EqualTo(7));
        That(pointing.After, Is.EqualTo(3));
    }

    [Test]
    public void NullableEntitiesPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var pointing = world.Create(new OptionalTarget { Entity = target, Before = 7, After = 3 });
        var pointingAtNothing = world.Create(new OptionalTarget { Before = 5, After = 4 });

        var restored = Restore(world);
        world.Set(target, new Transform { X = 2 });

        var restoredPointing = restored.Get<OptionalTarget>(pointing);
        var pointedAt = restoredPointing.Entity!.Value;
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
        That(pointedAt.Get<Transform>().X, Is.EqualTo(1));
        That(restoredPointing.Before, Is.EqualTo(7));
        That(restoredPointing.After, Is.EqualTo(3));

        var restoredPointingAtNothing = restored.Get<OptionalTarget>(pointingAtNothing);
        That(restoredPointingAtNothing.Entity, Is.Null);
        That(restoredPointingAtNothing.Before, Is.EqualTo(5));
        That(restoredPointingAtNothing.After, Is.EqualTo(4));
    }

    [Test]
    public void NullableEntitiesInStructsWithConstructorsStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var pointing = world.Create(new OptionalPrefilledTarget
        {
            Before = 7,
            Target = new PrefilledTarget { First = 5, Second = 6, Entity = target },
            After = 3
        });

        var restored = Restore(world);
        world.Set(target, new Transform { X = 2 });

        var restoredPointing = restored.Get<OptionalPrefilledTarget>(pointing);
        var restoredTarget = restoredPointing.Target!.Value;
        That(restoredPointing.Before, Is.EqualTo(7));
        That(restoredPointing.After, Is.EqualTo(3));
        That(restoredTarget.Entity.WorldId, Is.EqualTo(restored.Id));
        That(restoredTarget.Entity.Get<Transform>().X, Is.EqualTo(1));
        That(restoredTarget.First, Is.EqualTo(5));
        That(restoredTarget.Second, Is.EqualTo(6));
    }

    [Test]
    public void NullableEntityComponentsPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var pointing = world.Create<Entity?>(target);
        var pointingAtNothing = world.Create<Entity?>(null);

        var restored = Restore(world);
        world.Set(target, new Transform { X = 2 });

        var pointedAt = restored.Get<Entity?>(pointing)!.Value;
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
        That(pointedAt.Get<Transform>().X, Is.EqualTo(1));
        That(restored.Get<Entity?>(pointingAtNothing), Is.Null);
    }

    [Test]
    public void ComponentsWithTwoEntitiesStillPointAtBoth()
    {
        var world = World.Create();
        var first = world.Create(new Transform { X = 1 });
        var second = world.Create(new Transform { X = 10 });
        var pointing = world.Create(
            new TwoTargets { Before = 7, First = new Target { Entity = first }, Second = second, After = 3 });

        var restored = Restore(world);
        world.Set(first, new Transform { X = 2 });
        world.Set(second, new Transform { X = 20 });

        var restoredPointing = restored.Get<TwoTargets>(pointing);
        That(restoredPointing.First.Entity.WorldId, Is.EqualTo(restored.Id));
        That(restoredPointing.First.Entity.Get<Transform>().X, Is.EqualTo(1));
        That(restoredPointing.Second.WorldId, Is.EqualTo(restored.Id));
        That(restoredPointing.Second.Get<Transform>().X, Is.EqualTo(10));
        That(restoredPointing.Before, Is.EqualTo(7));
        That(restoredPointing.After, Is.EqualTo(3));
    }

    [Test]
    public void ExplicitLayoutEntitiesPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var pointing = world.Create(new ExplicitTarget { Entity = target, Before = 7, After = 3 });

        var restored = Restore(world);
        world.Set(target, new Transform { X = 2 });

        var restoredPointing = restored.Get<ExplicitTarget>(pointing);
        That(restoredPointing.Entity.WorldId, Is.EqualTo(restored.Id));
        That(restoredPointing.Entity.Get<Transform>().X, Is.EqualTo(1));
        That(restoredPointing.Before, Is.EqualTo(7));
        That(restoredPointing.After, Is.EqualTo(3));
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
    public void ASingleNestedEntityIsRestoredIntoAnotherWorld()
    {
        var world = World.Create();
        var entity = world.Create(new Transform { X = 1 });
        var pointing = world.Create(new Target { Entity = entity });
        var target = World.Create();
        var restored = _serializer.Deserialize(target, _serializer.Serialize(world, pointing));

        That(target.Get<Target>(restored).Entity.WorldId, Is.EqualTo(target.Id));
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

    [Test]
    public void EntitiesLoadedOnSeveralThreadsPointIntoTheirOwnWorlds()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        for (var index = 0; index < 20_000; index++)
        {
            world.Create(new TargetContainer { Target = new Target { Entity = target } });
        }

        var bytes = _serializer.Serialize(world);

        // Run 8 parallel threads over 16 new deserialized worlds, and count the wrong entity world ids.
        var wrongWorldIds = Enumerable.Range(0, 16).AsParallel().WithDegreeOfParallelism(8).Select(_ =>
        {
            var restored = _serializer.Deserialize(bytes);
            var count = All<TargetContainer>(restored)
                .Count(entity => restored.Get<TargetContainer>(entity).Target.Entity.WorldId != restored.Id);
            World.Destroy(restored);
            return count;
        }).Sum();

        That(wrongWorldIds, Is.EqualTo(0));
    }
}

public class BinaryRestoredWorldTests : RestoredWorldTests
{
    public BinaryRestoredWorldTests() : base(new ArchBinarySerializer())
    {
    }

    [Test]
    public void EntityOverlappingStructWithConstructorIsNotUpdated()
    {
        var world = World.Create();
        var numbers = world.Create(new EntityWithOverlap { Prefilled = new Prefilled { First = 42, Second = 7 } });

        var serializer = new ArchBinarySerializer();
        var restored = serializer.Deserialize(serializer.Serialize(world));

        var restoredNumbers = restored.Get<EntityWithOverlap>(numbers).Prefilled;
        That(restoredNumbers.First, Is.EqualTo(42));
        That(restoredNumbers.Second, Is.EqualTo(7));
    }

    [Test]
    public void InlineArrayEntitiesPointingAtEntitiesStillPointAtThem()
    {
        var world = World.Create();
        var targets = new TargetArray();
        for (var index = 0; index < TargetArray.Length; index++)
        {
            targets[index] = new Target { Entity = world.Create(new Transform { X = index }) };
        }

        var pointing = world.Create(targets);

        var serializer = new ArchBinarySerializer();
        var restored = serializer.Deserialize(serializer.Serialize(world));
        for (var index = 0; index < TargetArray.Length; index++)
        {
            world.Set(targets[index].Entity, new Transform { X = 10 });
        }

        var restoredTargets = restored.Get<TargetArray>(pointing);
        for (var index = 0; index < TargetArray.Length; index++)
        {
            That(restoredTargets[index].Entity.WorldId, Is.EqualTo(restored.Id));
            That(restoredTargets[index].Entity.Get<Transform>().X, Is.EqualTo(index));
        }
    }

    [Test]
    public void InlineArraysWithoutEntitiesAfterAnEntityAreNotUpdated()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var component = new TargetWithVelocities { Entity = target };
        for (var index = 0; index < VelocityArray.Length; index++)
        {
            component.Velocities[index] = new Velocity { X = index + 1, Y = -index - 1 };
        }

        var pointing = world.Create(component);

        var serializer = new ArchBinarySerializer();
        var restored = serializer.Deserialize(serializer.Serialize(world));

        var restoredComponent = restored.Get<TargetWithVelocities>(pointing);
        That(restoredComponent.Entity.WorldId, Is.EqualTo(restored.Id));
        for (var index = 0; index < VelocityArray.Length; index++)
        {
            That(restoredComponent.Velocities[index], Is.EqualTo(component.Velocities[index]));
        }
    }

    [Test]
    public void InlineArrayEntitiesAfterBoolsStillPointAtThem()
    {
        var world = World.Create();
        var targets = new FlaggedTargetArray();
        for (var index = 0; index < FlaggedTargetArray.Length; index++)
        {
            targets[index] = new FlaggedTarget { Entity = world.Create(new Transform { X = index }) };
        }

        var pointing = world.Create(targets);

        var serializer = new ArchBinarySerializer();
        var restored = serializer.Deserialize(serializer.Serialize(world));

        var restoredTargets = restored.Get<FlaggedTargetArray>(pointing);
        for (var index = 0; index < FlaggedTargetArray.Length; index++)
        {
            That(restoredTargets[index].Entity.WorldId, Is.EqualTo(restored.Id));
        }
    }
}

public class JsonRestoredWorldTests : RestoredWorldTests
{
    public JsonRestoredWorldTests() : base(new ArchJsonSerializer())
    {
    }

    [Test]
    public void EntitiesSavedWithAWorldIdPointIntoTheRestoredWorld()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var pointing = world.Create(new Target { Entity = target });
        var serializer = new ArchJsonSerializer();
        var oldStyleJson = CreateOldStyleJson(serializer, world, target);
        var restored = serializer.FromJson(oldStyleJson);

        var pointedAt = restored.Get<Target>(pointing).Entity;
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
    }

    /// <summary>
    ///     Older versions of Arch.Persistence included the world id of each entity when serializing. This function
    ///     returns an example of such JSON.
    /// </summary>
    private static string CreateOldStyleJson(ArchJsonSerializer serializer, World world, Entity target)
    {
        var json = serializer.ToJson(world);
        var entityJson = $"{{\"id\":{target.Id},\"version\":{target.Version}}}";
        if (!json.Contains(entityJson))
        {
            throw new InvalidOperationException("Expected entity JSON not found.");
        }

        var oldStyleEntityJson = $"{{\"id\":{target.Id},\"world_id\":{world.Id},\"version\":{target.Version}}}";
        return json.Replace(entityJson, oldStyleEntityJson);
    }
}
