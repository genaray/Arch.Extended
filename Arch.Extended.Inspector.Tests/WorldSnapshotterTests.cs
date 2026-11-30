using System.Runtime.CompilerServices;
using Arch.Core;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class WorldSnapshotterTests
{
    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void EmptyWorldHasNothingAllocated()
    {
        var snapshot = WorldSnapshotter.Capture(_world);

        Assert.That(snapshot.WorldId, Is.EqualTo(_world.Id));
        Assert.That(snapshot.Archetypes, Is.Empty);
        Assert.That(snapshot.EntityCount, Is.Zero);
        Assert.That(snapshot.AllocatedBytes, Is.Zero);
        Assert.That(snapshot.FillRatio, Is.EqualTo(1d));
    }

    [Test]
    public void CountsEntitiesPerArchetype()
    {
        Spawn(3, new Position(), new Velocity());
        Spawn(2, new Position());

        var snapshot = WorldSnapshotter.Capture(_world);

        Assert.That(snapshot.EntityCount, Is.EqualTo(5));
        Assert.That(snapshot.Archetypes.Select(archetype => archetype.EntityCount), Is.EquivalentTo(new[] { 3, 2 }));
    }

    [Test]
    public void SumsTheEntityHandleAndAllComponentsPerEntity()
    {
        Spawn(10, new Position(), new Velocity());

        var archetype = WorldSnapshotter.Capture(_world).Archetypes.Single();

        Assert.That(archetype.BytesPerEntity, Is.EqualTo(Unsafe.SizeOf<Entity>() + Unsafe.SizeOf<Position>() + Unsafe.SizeOf<Velocity>()));
        Assert.That(archetype.UsedBytes, Is.EqualTo(10L * archetype.BytesPerEntity));
        Assert.That(archetype.AllocatedBytes, Is.GreaterThanOrEqualTo(archetype.UsedBytes));
        Assert.That(archetype.WastedBytes, Is.EqualTo(archetype.AllocatedBytes - archetype.UsedBytes));
    }

    [Test]
    public void ReportsChunkFill()
    {
        Spawn(5000, new Position(), new Velocity());

        var archetype = WorldSnapshotter.Capture(_world).Archetypes.Single();

        Assert.That(archetype.ChunkCount, Is.GreaterThan(1));
        Assert.That(archetype.FullChunkCount, Is.GreaterThanOrEqualTo(archetype.ChunkCount - 1));
        Assert.That(archetype.EmptyChunkCount, Is.Zero);
        Assert.That(archetype.EntityCapacity, Is.GreaterThanOrEqualTo(5000));
        Assert.That(archetype.FillRatio, Is.InRange(0.5d, 1d));
    }

    [Test]
    public void ReportsHowManyEntitiesEveryChunkHolds()
    {
        Spawn(5000, new Position(), new Velocity());

        var archetype = WorldSnapshotter.Capture(_world).Archetypes.Single();

        Assert.That(archetype.ChunkEntityCounts, Has.Count.EqualTo(archetype.ChunkCount));
        Assert.That(archetype.ChunkEntityCounts.Sum(), Is.EqualTo(5000));
        Assert.That(archetype.ChunkEntityCounts.Take(archetype.ChunkCount - 1), Is.All.EqualTo(archetype.EntitiesPerChunk), "all but the last chunk are full");
        Assert.That(archetype.ChunkEntityCounts, Is.All.LessThanOrEqualTo(archetype.EntitiesPerChunk));
    }

    [Test]
    public void AnArchetypeWithoutCapturedChunksHasNone()
    {
        var archetype = new ArchetypeSnapshot(0, Array.Empty<ComponentInfo>(), 0, 0, 0, 0, 0, 0);

        Assert.That(archetype.ChunkEntityCounts, Is.Empty);
    }

    [Test]
    public void ReportsTheChunkSizeAndTheStructuralChanges()
    {
        var entities = new List<Entity>();
        for (var index = 0; index < 10; index++)
        {
            entities.Add(_world.Create(new Position()));
        }

        foreach (var entity in entities.Take(4))
        {
            _world.Destroy(entity);
        }

        var snapshot = WorldSnapshotter.Capture(_world);
        var archetype = snapshot.Archetypes.Single();

        Assert.That(snapshot.BaseChunkSizeBytes, Is.EqualTo(_world.BaseChunkSize));
        Assert.That(archetype.ChunkSizeBytes, Is.EqualTo(_world.BaseChunkSize));
        Assert.That(archetype.EntitiesPerChunk, Is.GreaterThan(0));
        Assert.That(archetype.Version, Is.EqualTo(14));
        Assert.That(snapshot.StructuralChanges, Is.EqualTo(14));
    }

    [Test]
    public void AggregatesComponentUsageOverArchetypes()
    {
        Spawn(3, new Position(), new Velocity());
        Spawn(2, new Position());

        var usages = WorldSnapshotter.Capture(_world).Components;
        var position = usages.Single(usage => usage.Component.Type == typeof(Position));
        var velocity = usages.Single(usage => usage.Component.Type == typeof(Velocity));

        Assert.That(position.ArchetypeCount, Is.EqualTo(2));
        Assert.That(position.EntityCount, Is.EqualTo(5));
        Assert.That(position.UsedBytes, Is.EqualTo(5L * Unsafe.SizeOf<Position>()));
        Assert.That(velocity.ArchetypeCount, Is.EqualTo(1));
        Assert.That(velocity.EntityCount, Is.EqualTo(3));
    }

    [Test]
    public void OrdersComponentsByAllocatedMemory()
    {
        Spawn(10, new Position(), new Big());

        var usages = WorldSnapshotter.Capture(_world).Components;

        Assert.That(usages.Select(usage => usage.Component.Type), Is.EqualTo(new[] { typeof(Big), typeof(Position) }));
    }

    [Test]
    public void DescribesTheComponentLayout()
    {
        Spawn(1, new Named(), new PaddedBetweenLongs());

        var components = WorldSnapshotter.Capture(_world).Components.Select(usage => usage.Component).ToDictionary(component => component.Type);

        Assert.That(components[typeof(Named)].ContainsReferences, Is.True);
        Assert.That(components[typeof(PaddedBetweenLongs)].ContainsReferences, Is.False);
        Assert.That(components[typeof(PaddedBetweenLongs)].ReorderSavings, Is.EqualTo(8));
    }

    private void Spawn<T0>(int count, in T0 component)
    {
        for (var index = 0; index < count; index++)
        {
            _world.Create(component);
        }
    }

    private void Spawn<T0, T1>(int count, in T0 first, in T1 second)
    {
        for (var index = 0; index < count; index++)
        {
            _world.Create(first, second);
        }
    }
}
