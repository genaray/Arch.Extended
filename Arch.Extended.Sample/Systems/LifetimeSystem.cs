using Arch.Buffer;
using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended;

/// <summary>
///     The lifetime system destroys entities whose <see cref="Lifetime"/> ran out.
///     Destroying entities while they are iterated is not safe, so the system records it in the <see cref="CommandBuffer"/> of the system instead.
///     The generated query plays the buffer back when it is done, a parallel group does it right before a system that runs alone and when the phase ends.
/// </summary>
public partial class LifetimeSystem : BaseSystem<World, GameTime>
{
    /// <summary>
    ///     Creates a <see cref="LifetimeSystem"/> instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/> used.</param>
    public LifetimeSystem(World world) : base(world) { }

    /// <summary>
    ///     Counts the lifetime of an entity down and records its destruction once it is over.
    /// </summary>
    /// <param name="time">The <see cref="GameTime"/>, passed by the generated query.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="lifetime">The <see cref="Lifetime"/> of the entity.</param>
    /// <param name="buffer">The <see cref="CommandBuffer"/> of this system, provided by the generated query.</param>
    [Query]
    public void CountDown([Data] GameTime time, in Entity entity, ref Lifetime lifetime, CommandBuffer buffer)
    {
        lifetime.Seconds -= (float)time.ElapsedGameTime.TotalSeconds;
        if (lifetime.Seconds <= 0)
        {
            buffer.Destroy(in entity);
        }
    }
}
