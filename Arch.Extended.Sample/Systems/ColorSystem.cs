using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended;

/// <summary>
///     The color system modifies the color of each sprite slowly.
///     It only touches <see cref="Sprite"/>, so a parallel group runs it at the same time as the <see cref="MovementSystem"/>.
/// </summary>
public partial class ColorSystem : BaseSystem<World, GameTime>
{
    private const double ColorsPerMillisecond = 0.08;

    /// <summary>
    ///     Creates a <see cref="ColorSystem"/> instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/> used.</param>
    public ColorSystem(World world) : base(world) { }

    /// <summary>
    ///     Changes the color of a sprite.
    /// </summary>
    /// <param name="time">The <see cref="GameTime"/>, passed by the generated query.</param>
    /// <param name="sprite">The <see cref="Sprite"/> of the entity.</param>
    [Query]
    public void ChangeColor([Data] GameTime time, ref Sprite sprite)
    {
        var step = (byte)(time.ElapsedGameTime.TotalMilliseconds * ColorsPerMillisecond);
        sprite.Color.R += step;
        sprite.Color.G += step;
        sprite.Color.B += step;
    }
}
