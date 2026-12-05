using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="LifetimeSystem"/> class
///     lets particles with a <see cref="Lifetime"/> fade away and destroys them when it is over.
/// </summary>
/// <remarks>
///     This system has nothing but a query method, everything else is generated: the query, the <c>Update</c> that runs it every frame and the description of the components
///     the system reads and writes, which lets a <see cref="ParallelGroup{T}"/> know what can run at the same time. The method takes the <see cref="FrameInput"/> the system gets
///     as its <c>[Data]</c>, which is why the generated <c>Update</c> can pass it along.
///     It is a structural query, the method destroys the entity it visits while the query iterates.
/// </remarks>
[UpdateAfter(typeof(ColorSystem))]
[UpdateAfter(typeof(SpeedStatisticsSystem))]
[UpdateAfter(typeof(CentroidSystem))]
public sealed partial class LifetimeSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private static readonly Color Glow = new(255, 190, 90);

    /// <summary>
    ///     Initializes a new instance of the <see cref="LifetimeSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public LifetimeSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "LIFETIME";

    /// <summary>
    ///     Ages one particle, fades it and destroys it when it is dead.
    /// </summary>
    [Query, StructuralChange]
    private void Age([Data] in FrameInput input, in Entity entity, ref Lifetime lifetime, ref Tint tint)
    {
        lifetime.Remaining -= input.DeltaSeconds;
        if (lifetime.Remaining <= 0f)
        {
            World.Destroy(entity);
            return;
        }

        tint.Value = Color.Lerp(Color.Transparent, Glow, lifetime.Remaining / lifetime.Total);
    }
}
