using System.Runtime.CompilerServices;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.Core.Extensions.Dangerous;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     Checks, one by one, what <see cref="WorldRestorer"/> and <see cref="WorldExport"/> assume about the version of Arch they run with, see their remarks. If an upgrade of Arch changes one of these,
///     the test of it fails with what changed, instead of a restored world that fails somewhere else later. This class has the assumptions that do not depend on a format,
///     <see cref="RestoredArchCompatibilityTests"/> the ones about restored worlds. What <see cref="RestoredWorldTests"/> checks already is not repeated.
/// </summary>
public class ArchCompatibilityTests
{
    public const int SmallChunkSize = 1024;
    public const int SmallChunkEntityCount = 10;

    /// <summary>
    ///     A world with chunks that are not of the default size, so that worlds have many of them.
    /// </summary>
    public static World SmallChunksWorld()
    {
        return World.Create(chunkSizeInBytes: SmallChunkSize, minimumAmountOfEntitiesPerChunk: SmallChunkEntityCount);
    }

    [Test]
    public void TheCapacityOfAChunkIsWhatANewArchetypeOfTheSameTypesWouldHave()
    {
        foreach (var world in new[] { World.Create(), SmallChunksWorld() })
        {
            world.Create(new Transform());
            world.Create(new Transform(), new Velocity());
            world.Create(new MetaData());
            world.Create(new Marker());
            world.Create(default(SmallPayload), new Transform());
            world.Create(default(LargePayload));
            world.Create();

            for (var index = 0; index < world.Archetypes.Count; index++)
            {
                var archetype = world.Archetypes[index];
                var types = archetype.Signature.Components.ToArray();
                var created = DangerousArchetypeExtensions.CreateArchetype(world.BaseChunkSize, world.BaseChunkEntityCount, types);

                That(archetype.GetChunk(0).Capacity, Is.EqualTo(created.EntitiesPerChunk),
                    $"the capacity written for a chunk of {string.Join(", ", types.Select(type => type.Type.Name))} in a world of {world.BaseChunkSize} bytes is not what Archetype.EntitiesPerChunk gives for them");
            }
        }
    }

    [Test]
    public void TheSizeOfAComponentTypeIsTheSizeOfItsStruct()
    {
        That(Component<Transform>.ComponentType.ByteSize, Is.EqualTo(Unsafe.SizeOf<Transform>()), "ComponentType.ByteSize of a struct of two floats");
        That(Component<MetaData>.ComponentType.ByteSize, Is.EqualTo(Unsafe.SizeOf<MetaData>()), "ComponentType.ByteSize of a struct that holds a reference");
        That(Component<Marker>.ComponentType.ByteSize, Is.EqualTo(Unsafe.SizeOf<Marker>()), "ComponentType.ByteSize of a struct without fields, which data saved before would be refused for if it changes");
        That(Component<LargePayload>.ComponentType.ByteSize, Is.EqualTo(Unsafe.SizeOf<LargePayload>()), "ComponentType.ByteSize of a large struct");
    }
}

/// <summary>
///     The assumptions of <see cref="ArchCompatibilityTests"/> that are about restored worlds, for both formats.
/// </summary>
public abstract class RestoredArchCompatibilityTests
{
    private readonly IArchSerializer _serializer;

    protected RestoredArchCompatibilityTests(IArchSerializer serializer)
    {
        _serializer = serializer;
    }

    private World Restore(World world)
    {
        return _serializer.Deserialize(_serializer.Serialize(world));
    }

    private static Dictionary<float, Entity> ByTransform(World world)
    {
        var entities = new Dictionary<float, Entity>();
        world.Query(new QueryDescription().WithAll<Transform>(), (Entity entity, ref Transform transform) => entities.Add(transform.X, entity));
        return entities;
    }

    [Test]
    public void TheChunkLayoutOfAWorldAndOfItsArchetypesIsKept()
    {
        var world = ArchCompatibilityTests.SmallChunksWorld();
        for (var index = 0; index < 1000; index++)
        {
            world.Create(new Transform { X = index }, new Velocity());
        }

        var restored = Restore(world);

        That(restored.BaseChunkSize, Is.EqualTo(ArchCompatibilityTests.SmallChunkSize), "World.Create(chunkSizeInBytes, ...) and World.BaseChunkSize");
        That(restored.BaseChunkEntityCount, Is.EqualTo(ArchCompatibilityTests.SmallChunkEntityCount), "World.Create(..., minimumAmountOfEntitiesPerChunk) and World.BaseChunkEntityCount");
        That(restored.Archetypes[0].ChunkCount, Is.EqualTo(world.Archetypes[0].ChunkCount).And.GreaterThan(1), "Archetype.ChunkCount after DangerousArchetypeExtensions.SetCount and SetChunks");
        That(restored.Archetypes[0].EntitiesPerChunk, Is.EqualTo(world.Archetypes[0].EntitiesPerChunk), "Archetype.EntitiesPerChunk");
        That(restored.Archetypes[0].EntityCount, Is.EqualTo(1000), "Archetype.EntityCount after DangerousArchetypeExtensions.SetEntities");
    }

    [Test]
    public void IdsThatAreFreeAreGivenOutInTheSameOrderAndThenNewOnesFollow()
    {
        var world = World.Create();
        var entities = Enumerable.Range(0, 20).Select(index => world.Create(new Transform { X = index })).ToArray();
        foreach (var index in new[] { 13, 2, 7, 19, 0, 8, 3 })
        {
            world.Destroy(entities[index]);
        }

        var restored = Restore(world);

        var expected = Enumerable.Range(0, 12).Select(_ => world.Create(new Transform())).Select(entity => (entity.Id, entity.Version)).ToArray();
        var actual = Enumerable.Range(0, 12).Select(_ => restored.Create(new Transform())).Select(entity => (entity.Id, entity.Version)).ToArray();
        That(actual, Is.EqualTo(expected), "DangerousWorldExtensions.GetRecycledEntityIds and SetRecycledEntityIds keep the order in which ids are given out again");
    }

    [Test]
    public void AnEntityThatIsDestroyedAfterRestoringComesBackWithTheNextVersion()
    {
        var restored = Restore(NumberedWorld(5));
        var entity = ByTransform(restored)[3];

        restored.Destroy(entity);
        var next = restored.Create(new Transform());

        That(restored.IsAlive(entity), Is.False, "World.IsAlive of an entity of the entity table that was set with DangerousWorldExtensions.GetEntityDataArray");
        That(next.Id, Is.EqualTo(entity.Id), "the id of the destroyed entity is given out again");
        That(next.Version, Is.EqualTo(entity.Version + 1), "EntityData.Version of the entity before it was destroyed");
    }

    [Test]
    public void EntitiesOfSeveralArchetypesFindTheirArchetypeAgain()
    {
        var world = World.Create();
        var entities = new[] { world.Create(new Transform { X = 1 }), world.Create(new Transform(), new Velocity()), world.Create(new Marker()) };
        var restored = Restore(world);

        foreach (var entity in entities)
        {
            That(restored.GetArchetype(entity).Signature, Is.EqualTo(world.GetArchetype(entity).Signature), "EntityData.ArchetypeId is the Archetype.Id that DangerousWorldExtensions.SetArchetypes gives in the order of the list");
        }
    }

    [Test]
    public void ARestoredArchetypeIsFoundAgainByItsSignature()
    {
        var world = World.Create();
        world.Create(new Transform());
        world.Create(new Transform(), new Velocity());
        world.Create(new Marker());
        var restored = Restore(world);

        That(restored.Capacity, Is.EqualTo(world.Capacity), "World.Capacity after DangerousWorldExtensions.SetArchetypes");

        restored.Create(new Transform(), new Velocity());
        restored.Create(new Marker());

        That(restored.Archetypes.Count, Is.EqualTo(3), "DangerousWorldExtensions.SetArchetypes makes the world find an archetype by its signature, or it makes a second one");
        That(restored.Size, Is.EqualTo(5), "World.Size after DangerousWorldExtensions.SetArchetypes and two new entities");
    }

    [Test]
    public void ARestoredChunkThatIsFullGrowsLikeTheOriginal()
    {
        var world = ArchCompatibilityTests.SmallChunksWorld();
        world.Create(new Transform());
        var capacity = world.Archetypes[0].EntitiesPerChunk;
        for (var index = 1; index < capacity; index++)
        {
            world.Create(new Transform());
        }

        var restored = Restore(world);
        world.Create(new Transform());
        restored.Create(new Transform());

        That(restored.Archetypes[0].ChunkCount, Is.EqualTo(world.Archetypes[0].ChunkCount), "Archetype.ChunkCount after an entity was created in a chunk that was restored full");
        That(restored.Archetypes[0].EntityCount, Is.EqualTo(capacity + 1), "Archetype.EntityCount");

        var entities = new List<Entity>();
        restored.Query(new QueryDescription().WithAll<Transform>(), (Entity entity) => entities.Add(entity));
        That(entities, Has.Count.EqualTo(capacity + 1), "World.Query visits every chunk of the archetype");
        That(entities.All(restored.IsAlive), Is.True);
    }

    [Test]
    public void EntitiesOfRestoredChunksCanBeMovedAndDestroyedWithoutMixingThemUp()
    {
        var restored = Restore(NumberedWorld(1000, ArchCompatibilityTests.SmallChunksWorld()));
        var entities = ByTransform(restored);

        foreach (var (_, entity) in entities.Where(pair => pair.Key % 3 == 0))
        {
            restored.Destroy(entity);
        }

        foreach (var (number, entity) in entities.Where(pair => pair.Key % 3 != 0 && pair.Key % 5 == 0))
        {
            restored.Add(entity, new Velocity { Y = number });
        }

        foreach (var (number, entity) in entities.Where(pair => pair.Key % 3 != 0 && pair.Key % 10 == 0))
        {
            restored.Remove<Velocity>(entity);
        }

        foreach (var (number, entity) in entities)
        {
            if (number % 3 == 0)
            {
                That(restored.IsAlive(entity), Is.False, $"entity {number} was destroyed");
                continue;
            }

            That(restored.IsAlive(entity), Is.True, $"entity {number} is alive: EntityData of the entity table, its Slot with the place in its chunk and the index of its chunk");
            That(restored.Get<Transform>(entity).X, Is.EqualTo(number), $"the Transform of entity {number}, which is found through its Slot");
            That(restored.Has<Velocity>(entity), Is.EqualTo(number % 5 == 0 && number % 10 != 0), $"the Velocity of entity {number}");
        }

        That(restored.Size, Is.EqualTo(entities.Count(pair => pair.Key % 3 != 0)));
    }

    [Test]
    public void AnEntityWithoutComponentsIsRestored()
    {
        var world = World.Create();
        world.Create();

        var restored = Restore(world);

        That(restored.Size, Is.EqualTo(1), "an archetype of no component types: DangerousArchetypeExtensions.CreateArchetype, GetLookupArray and CreateChunk with none");
    }

    private static World NumberedWorld(int count, World? world = null)
    {
        world ??= World.Create();
        for (var index = 0; index < count; index++)
        {
            world.Create(new Transform { X = index });
        }

        return world;
    }
}

public class BinaryRestoredArchCompatibilityTests : RestoredArchCompatibilityTests
{
    public BinaryRestoredArchCompatibilityTests() : base(new ArchBinarySerializer())
    {
    }
}

public class JsonRestoredArchCompatibilityTests : RestoredArchCompatibilityTests
{
    public JsonRestoredArchCompatibilityTests() : base(new ArchJsonSerializer())
    {
    }
}
