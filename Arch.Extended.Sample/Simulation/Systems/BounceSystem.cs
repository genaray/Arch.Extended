using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="BounceSystem"/> class
///     keeps the particles on the screen: when one leaves it, it is put back and reflected.
/// </summary>
/// <remarks>
///     Systems are ordered with <see cref="UpdateAfterAttribute"/>: a particle must have moved before it is checked, whatever order the systems were added to the group in.
/// </remarks>
[UpdateAfter(typeof(MovementSystem))]
public sealed partial class BounceSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="BounceSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public BounceSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "BOUNCE";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        var bounds = input.Bounds;
        ReflectQuery(World, new Vector2(bounds.Left, bounds.Top), new Vector2(bounds.Right, bounds.Bottom));
    }

    /// <summary>
    ///     Reflects one particle at the edges of the area, on all cores.
    /// </summary>
    [Query(Parallel = true, AutoRun = false)]
    private static void Reflect([Data] Vector2 min, [Data] Vector2 max, ref Position position, ref Velocity velocity)
    {
        if (position.Value.X < min.X)
        {
            position.Value.X = min.X;
            velocity.Value.X = MathF.Abs(velocity.Value.X);
        }
        else if (position.Value.X > max.X)
        {
            position.Value.X = max.X;
            velocity.Value.X = -MathF.Abs(velocity.Value.X);
        }

        if (position.Value.Y < min.Y)
        {
            position.Value.Y = min.Y;
            velocity.Value.Y = MathF.Abs(velocity.Value.Y);
        }
        else if (position.Value.Y > max.Y)
        {
            position.Value.Y = max.Y;
            velocity.Value.Y = -MathF.Abs(velocity.Value.Y);
        }
    }
}
