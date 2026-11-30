using Arch.Bus;
using Arch.Core;
using Microsoft.Xna.Framework.Input;

namespace Arch.Extended;

/// <summary>
///     Static event receivers of the eventbus, which react to events without knowing who sends them.
/// </summary>
public static partial class KeyboardEvents
{
    /// <summary>
    ///     Stops all entities if the delete key was pressed, by removing their velocity.
    /// </summary>
    /// <param name="keyboardEvent">The event.</param>
    [Event(order: 1)]
    public static void OnDeleteStopEntities(ref (World world, KeyboardState state) keyboardEvent)
    {
        if (!keyboardEvent.state.IsKeyDown(Keys.Delete))
        {
            return;
        }

        var withVelocity = new QueryDescription().WithAll<Velocity>();
        keyboardEvent.world.Remove<Velocity>(in withVelocity);
    }
}
