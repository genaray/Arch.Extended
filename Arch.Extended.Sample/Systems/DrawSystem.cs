using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Arch.Extended;

/// <summary>
///     The draw system draws the sprite of each entity at its position.
///     It is its own system since monogame differentiates between update and draw.
/// </summary>
public partial class DrawSystem : BaseSystem<World, GameTime>
{
    private readonly SpriteBatch _batch;

    /// <summary>
    ///     Creates a <see cref="DrawSystem"/> instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/> used.</param>
    /// <param name="batch">The <see cref="SpriteBatch"/> used for drawing.</param>
    public DrawSystem(World world, SpriteBatch batch) : base(world)
    {
        _batch = batch;
    }

    /// <summary>
    ///     Starts the <see cref="SpriteBatch"/> before the entities are drawn.
    /// </summary>
    /// <param name="time">The <see cref="GameTime"/>.</param>
    public override void BeforeUpdate(in GameTime time)
    {
        _batch.Begin();
    }

    /// <summary>
    ///     Draws an entity.
    /// </summary>
    /// <param name="position">The <see cref="Position"/> of the entity.</param>
    /// <param name="sprite">The <see cref="Sprite"/> of the entity.</param>
    [Query]
    public void Draw(in Position position, in Sprite sprite)
    {
        _batch.Draw(sprite.Texture2D, position.Vector2, sprite.Color);
    }

    /// <summary>
    ///     Ends the <see cref="SpriteBatch"/> after all entities were drawn.
    /// </summary>
    /// <param name="time">The <see cref="GameTime"/>.</param>
    public override void AfterUpdate(in GameTime time)
    {
        _batch.End();
    }
}
