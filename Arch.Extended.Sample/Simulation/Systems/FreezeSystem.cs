using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="FreezeSystem"/> class
///     freezes the particles around the pointer and thaws them again.
/// </summary>
/// <remarks>
///     Freezing moves a particle to another archetype: it loses its <see cref="Velocity"/> and gains a <see cref="Frozen"/>. The query methods do that right inside the query that visits the particle,
///     which <c>[StructuralChange]</c> allows. The color that <see cref="Freeze"/> writes after the change still reaches the particle, Arch carries it over to the new archetype.
///     Only components that are passed as <c>ref</c> are carried over, the others can not have changed and cost nothing.
/// </remarks>
public sealed partial class FreezeSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private const float RadiusSquared = SimulationSettings.FreezeRadius * SimulationSettings.FreezeRadius;

    private static readonly Color IceColor = new(190, 235, 255);

    /// <summary>
    ///     Initializes a new instance of the <see cref="FreezeSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public FreezeSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "FREEZE";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        if (input.Freeze)
        {
            FreezeQuery(World, input.Pointer);
        }

        if (input.Thaw)
        {
            ThawQuery(World, input.Pointer);
        }
    }

    /// <summary>
    ///     Freezes a particle if it is close enough to the center.
    /// </summary>
    [Query(AutoRun = false), StructuralChange]
    private void Freeze([Data] Vector2 center, in Entity entity, in Position position, in Velocity velocity, ref Tint tint)
    {
        if (Vector2.DistanceSquared(position.Value, center) > RadiusSquared)
        {
            return;
        }

        World.Add(entity, new Frozen { Velocity = velocity.Value });
        World.Remove<Velocity>(entity);

        // Written after the entity moved, and still reaches it.
        tint.Value = IceColor;
    }

    /// <summary>
    ///     Thaws a frozen particle if it is close enough to the center.
    /// </summary>
    [Query(AutoRun = false), StructuralChange]
    private void Thaw([Data] Vector2 center, in Entity entity, in Position position, in Frozen frozen)
    {
        if (Vector2.DistanceSquared(position.Value, center) > RadiusSquared)
        {
            return;
        }

        World.Add(entity, new Velocity { Value = frozen.Velocity });
        World.Remove<Frozen>(entity);
    }
}
