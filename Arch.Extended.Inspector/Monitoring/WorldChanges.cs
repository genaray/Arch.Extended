using Arch.Core;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="WorldChanges"/> class
///     counts the structural changes of a world: every entity that is created, destroyed or moved to another archetype.
/// </summary>
/// <remarks>
///     The count only ever grows. Compare two readings to learn how much changed in between. It is cheap, it adds up one number per archetype.
/// </remarks>
public static class WorldChanges
{
    /// <summary>
    ///     Counts the changes since the world exists.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <returns>How many entities were created, destroyed or moved in or out of an archetype.</returns>
    public static long Count(World world)
    {
        var total = 0L;
        foreach (var archetype in world.Archetypes.AsSpan())
        {
            total += archetype.Version;
        }

        return total;
    }
}
