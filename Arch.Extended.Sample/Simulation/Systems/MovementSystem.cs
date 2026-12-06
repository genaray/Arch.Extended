using System.Runtime.InteropServices;
using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;
using NumericsVector = global::System.Numerics.Vector<float>;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="MovementSystem"/> class
///     moves all particles by their velocity. It can do so in four ways, see <see cref="MovementMode"/>, to compare what each of them costs.
/// </summary>
/// <remarks>
///     <see cref="Move"/> and <see cref="MoveInParallel"/> are written as plain methods that work on one particle. The source generator turns each of them into a query
///     that goes through all matching entities and calls the method, <c>MoveQuery</c> and <c>MoveInParallelQuery</c>. The components are the parameters of the method,
///     so there is no query description to write and no loop either.
/// </remarks>
public sealed partial class MovementSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private static readonly QueryDescription MovingParticles = new QueryDescription().WithAll<Position, Velocity>();

    private readonly ForEach<Position, Velocity> _moveDelegate;
    private float _deltaSeconds;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MovementSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public MovementSystem(World world) : base(world)
    {
        _moveDelegate = (ref Position position, ref Velocity velocity) => position.Value += velocity.Value * _deltaSeconds;
    }

    /// <summary>
    ///     How the particles are moved.
    /// </summary>
    public MovementMode Mode { get; set; } = MovementMode.SimdChunkQuery;

    /// <inheritdoc />
    public string Name => $"MOVEMENT ({Describe(Mode)})";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        _deltaSeconds = input.DeltaSeconds;

        switch (Mode)
        {
            case MovementMode.DelegateQuery:
                World.Query(in MovingParticles, _moveDelegate);
                break;
            case MovementMode.GeneratedQuery:
                MoveQuery(World, _deltaSeconds);
                break;
            case MovementMode.GeneratedParallelQuery:
                MoveInParallelQuery(World, _deltaSeconds);
                break;
            default:
                var simdJob = new SimdMoveJob(_deltaSeconds);
                World.InlineChunkQuery<SimdMoveJob, Position, Velocity>(in MovingParticles, ref simdJob);
                break;
        }
    }

    /// <summary>
    ///     Moves one particle. Called by the generated <c>MoveQuery</c> for every entity that has a position and a velocity.
    /// </summary>
    [Query(AutoRun = false)]
    private static void Move([Data] float deltaSeconds, ref Position position, in Velocity velocity)
    {
        position.Value += velocity.Value * deltaSeconds;
    }

    /// <summary>
    ///     Moves one particle, on all cores. Called by the generated <c>MoveInParallelQuery</c>.
    /// </summary>
    [Query(Parallel = true, AutoRun = false)]
    private static void MoveInParallel([Data] float deltaSeconds, ref Position position, in Velocity velocity)
    {
        position.Value += velocity.Value * deltaSeconds;
    }

    private static string Describe(MovementMode mode)
    {
        return mode switch
        {
            MovementMode.DelegateQuery => "DELEGATE QUERY",
            MovementMode.GeneratedQuery => "GENERATED QUERY",
            MovementMode.GeneratedParallelQuery => "GENERATED PARALLEL QUERY",
            _ => "SIMD CHUNK QUERY"
        };
    }

    /// <summary>
    ///     The <see cref="SimdMoveJob"/> struct
    ///     moves all particles of a chunk. The positions and velocities are floats next to each other in memory, so they are processed a whole vector at a time.
    /// </summary>
    private readonly struct SimdMoveJob : IChunkForEach<Position, Velocity>
    {
        private readonly float _deltaSeconds;

        public SimdMoveJob(float deltaSeconds)
        {
            _deltaSeconds = deltaSeconds;
        }

        public void Update(Span<Position> positions, Span<Velocity> velocities)
        {
            var coordinates = MemoryMarshal.Cast<Position, float>(positions);
            var speeds = MemoryMarshal.Cast<Velocity, float>(velocities);

            var delta = new NumericsVector(_deltaSeconds);
            var width = NumericsVector.Count;

            var index = 0;
            for (; index <= coordinates.Length - width; index += width)
            {
                var moved = new NumericsVector(coordinates.Slice(index)) + (new NumericsVector(speeds.Slice(index)) * delta);
                moved.CopyTo(coordinates.Slice(index));
            }

            // The few floats that do not fill a whole vector.
            for (; index < coordinates.Length; index++)
            {
                coordinates[index] += speeds[index] * _deltaSeconds;
            }
        }
    }
}
