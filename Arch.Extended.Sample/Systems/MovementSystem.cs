using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended;

/// <summary>
///     The movement system makes the entities move and bounce at the edges of the viewport.
///     Both queries run in the update phase, in the order stated with <see cref="QueryAttribute.Order"/>.
/// </summary>
public partial class MovementSystem : BaseSystem<World, GameTime>
{
    private readonly Rectangle _viewport;

    /// <summary>
    ///     Creates a <see cref="MovementSystem"/> instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/> used.</param>
    /// <param name="viewport">The viewport the entities must not leave.</param>
    public MovementSystem(World world, Rectangle viewport) : base(world)
    {
        _viewport = viewport;
    }

    /// <summary>
    ///     Moves an entity by its velocity.
    ///     Is called for each entity by the generated <c>MoveQuery</c>, which a parallel group knows reads <see cref="Velocity"/> and writes <see cref="Position"/>.
    /// </summary>
    /// <param name="time">The <see cref="GameTime"/>, passed by the generated query.</param>
    /// <param name="position">The <see cref="Position"/> of the entity.</param>
    /// <param name="velocity">The <see cref="Velocity"/> of the entity.</param>
    [Query(Order = 0)]
    public void Move([Data] GameTime time, ref Position position, in Velocity velocity)
    {
        position.Vector2 += (float)time.ElapsedGameTime.TotalMilliseconds * velocity.Vector2;
    }

    /// <summary>
    ///     Reverses the velocity of an entity that reached an edge of the viewport.
    /// </summary>
    /// <param name="position">The <see cref="Position"/> of the entity.</param>
    /// <param name="velocity">The <see cref="Velocity"/> of the entity.</param>
    [Query(Order = 1)]
    public void Bounce(in Position position, ref Velocity velocity)
    {
        if (position.Vector2.X <= _viewport.Left || position.Vector2.X >= _viewport.Right)
        {
            velocity.Vector2.X = -velocity.Vector2.X;
        }

        if (position.Vector2.Y <= _viewport.Top || position.Vector2.Y >= _viewport.Bottom)
        {
            velocity.Vector2.Y = -velocity.Vector2.Y;
        }
    }
}
