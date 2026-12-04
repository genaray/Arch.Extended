using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="ForceSystem"/> class
///     pulls particles towards the pointer or pushes them away from it.
/// </summary>
/// <remarks>
///     A parallel query: <c>Parallel = true</c> makes the generated method hand the work to all cores. The query method has to be static, since it runs inside of a job,
///     and its <c>[Data]</c> parameters are copied into that job, which is why the pointer and the strength are passed in and not read from fields.
///     The system overrides <see cref="BaseSystem{W, T}.Update"/> to only run the query while the user pulls or pushes, so the query is not run automatically.
/// </remarks>
public sealed partial class ForceSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private const float CoreRadiusSquared = SimulationSettings.PointerCoreRadius * SimulationSettings.PointerCoreRadius;
    private const float TopSpeedSquared = SimulationSettings.TopSpeed * SimulationSettings.TopSpeed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ForceSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public ForceSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "FORCE";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        if (!input.Attract && !input.Repel)
        {
            return;
        }

        var direction = input.Attract ? 1f : -1f;
        PullQuery(World, input.Pointer, direction * SimulationSettings.PointerStrength * input.DeltaSeconds);
    }

    /// <summary>
    ///     Accelerates a particle by a force that gets weaker with the distance, and keeps it below the top speed.
    /// </summary>
    [Query(Parallel = true, AutoRun = false)]
    private static void Pull([Data] Vector2 pointer, [Data] float strength, in Position position, ref Velocity velocity)
    {
        var toPointer = pointer - position.Value;
        var distanceSquared = MathF.Max(toPointer.LengthSquared(), CoreRadiusSquared);
        velocity.Value += toPointer / distanceSquared * strength;

        var speedSquared = velocity.Value.LengthSquared();
        if (speedSquared > TopSpeedSquared)
        {
            velocity.Value *= SimulationSettings.TopSpeed / MathF.Sqrt(speedSquared);
        }
    }
}
