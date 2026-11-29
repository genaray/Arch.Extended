using Arch.Core;
using Arch.System;
using BenchmarkDotNet.Attributes;

namespace Arch.Extended.Benchmarks;

/// <summary>
///     Where an entity is, the component the generated query writes.
/// </summary>
public struct Position { public float X, Y; }

/// <summary>
///     How far an entity moves per second, the component the generated query reads.
/// </summary>
public struct Velocity { public float X, Y; }

/// <summary>
///     A system with generated queries, used to measure the generated iteration code.
/// </summary>
public partial class MovementSystem : BaseSystem<World, float>
{
    /// <summary>
    ///     Creates a new <see cref="MovementSystem"/>.
    /// </summary>
    /// <param name="world">The <see cref="World"/> whose entities move.</param>
    public MovementSystem(World world) : base(world) { }

    /// <summary>
    ///     Moves an entity by its velocity. The query that calls it for every entity is generated.
    /// </summary>
    /// <param name="time">The time that passed, in seconds.</param>
    /// <param name="position">The position that is changed.</param>
    /// <param name="velocity">The velocity that is read.</param>
    [Query]
    public void Move([Data] in float time, ref Position position, in Velocity velocity)
    {
        position.X += velocity.X * time;
        position.Y += velocity.Y * time;
    }
}

/// <summary>
///     Measures the generated sequential query over a large amount of entities.
/// </summary>
[MemoryDiagnoser]
public class QueryBenchmarks
{
    private World _world = null!;
    private MovementSystem _system = null!;

    /// <summary>
    ///     How many entities the world holds.
    /// </summary>
    [Params(10_000, 100_000)]
    public int EntityCount { get; set; }

    /// <summary>
    ///     Creates a world with <see cref="EntityCount"/> moving entities.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _world = World.Create();
        for (var index = 0; index < EntityCount; index++)
        {
            _world.Create(new Position(), new Velocity { X = 1, Y = 1 });
        }

        _system = new MovementSystem(_world);
    }

    /// <summary>
    ///     Destroys the world.
    /// </summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        World.Destroy(_world);
    }

    /// <summary>
    ///     Runs the generated query over all entities, on one thread.
    /// </summary>
    [Benchmark]
    public void SequentialQuery()
    {
        var delta = 0.016f;
        _system.Update(in delta);
    }
}
