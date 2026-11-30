using System.Diagnostics;
using Arch.Core;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     Damages valid data in random places, always the same ones, and checks that the result is either a world or a <see cref="PersistenceException"/>:
///     no other exception, no hang and no allocation out of proportion to the data.
/// </summary>
public class FuzzTests
{
    private const int Iterations = 3000;
    private const int MaximumAllocatedBytes = 256 * 1024 * 1024;
    private const int MaximumMilliseconds = 10_000;

    private readonly ArchBinarySerializer _binary = new();
    private readonly ArchJsonSerializer _json = new();

    private static World WorldToDamage()
    {
        var world = World.Create();
        var entities = new List<Entity>();
        for (var index = 0; index < 300; index++)
        {
            entities.Add(world.Create(new Transform { X = index, Y = -index }, new MetaData { Name = $"entity {index}" }));
            world.Create(new Velocity { X = index, Y = 1 }, new Target { Entity = entities[index] });
        }

        world.Destroy(entities[7]);
        world.Create(new Marker());
        return world;
    }

    [Test]
    public void DamagedBinaryDataIsAWorldOrAPersistenceException()
    {
        var bytes = _binary.Serialize(WorldToDamage());

        Fuzz(bytes, 1, damaged => _binary.Deserialize(damaged));
    }

    [Test]
    public void DamagedJsonIsAWorldOrAPersistenceException()
    {
        var bytes = _json.Serialize(WorldToDamage());

        Fuzz(bytes, 2, damaged => _json.Deserialize(damaged));
    }

    [Test]
    public void DamagedBinaryEntitiesAreAnEntityOrAPersistenceException()
    {
        var world = WorldToDamage();
        var bytes = _binary.Serialize(world, world.Archetypes[0].GetChunk(0).Entity(0));

        Fuzz(bytes, 3, damaged => LoadEntity(_binary, damaged));
    }

    [Test]
    public void DamagedJsonEntitiesAreAnEntityOrAPersistenceException()
    {
        var world = WorldToDamage();
        var bytes = _json.Serialize(world, world.Archetypes[0].GetChunk(0).Entity(0));

        Fuzz(bytes, 4, damaged => LoadEntity(_json, damaged));
    }

    private static World LoadEntity(IArchSerializer serializer, byte[] damaged)
    {
        var world = World.Create();
        try
        {
            serializer.Deserialize(world, damaged);
            return world;
        }
        catch
        {
            World.Destroy(world);
            throw;
        }
    }

    /// <summary>
    ///     Loads many versions of the data, in each of which one to four bytes were changed. The same ones every time, since the seed is fixed.
    /// </summary>
    private static void Fuzz(byte[] valid, int seed, Func<byte[], World> load)
    {
        var random = new Random(seed);
        var stopwatch = Stopwatch.StartNew();

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var damaged = (byte[])valid.Clone();
            for (var flips = random.Next(1, 5); flips > 0; flips--)
            {
                damaged[random.Next(damaged.Length)] ^= (byte)random.Next(1, 256);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                World.Destroy(load(damaged));
            }
            catch (PersistenceException)
            {
            }
            catch (Exception exception)
            {
                Fail($"Seed {seed}, iteration {iteration}: {exception}");
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            That(allocated, Is.LessThan(MaximumAllocatedBytes), $"Seed {seed}, iteration {iteration}");
        }

        That(stopwatch.ElapsedMilliseconds, Is.LessThan(MaximumMilliseconds), $"{Iterations} damaged versions took too long");
    }
}
