namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ArchetypeChurn"/> record
///     tells how often one archetype changed structurally between two snapshots.
/// </summary>
/// <param name="Label">The readable name of the archetype.</param>
/// <param name="Changes">The amount of entities created, destroyed or moved in or out.</param>
/// <param name="ChangesPerSecond">The same, per second.</param>
public sealed record ArchetypeChurn(string Label, long Changes, double ChangesPerSecond);

/// <summary>
///     The <see cref="WorldChurn"/> record
///     tells how much the structure of a world changed between two snapshots.
///     Structural changes, such as creating entities or adding and removing components, move data between chunks and are far more expensive than reading or writing components.
/// </summary>
/// <param name="Interval">The time between the two snapshots.</param>
/// <param name="Changes">The amount of structural changes of all archetypes.</param>
/// <param name="ChangesPerSecond">The same, per second.</param>
/// <param name="Archetypes">The archetypes that changed, the busiest first.</param>
public sealed record WorldChurn(TimeSpan Interval, long Changes, double ChangesPerSecond, IReadOnlyList<ArchetypeChurn> Archetypes)
{
    /// <summary>
    ///     Compares two snapshots of the same world.
    /// </summary>
    /// <param name="previous">The earlier <see cref="WorldSnapshot"/>.</param>
    /// <param name="current">The later <see cref="WorldSnapshot"/>.</param>
    /// <returns>The <see cref="WorldChurn"/>, or <c>null</c> if the snapshots are not apart in time.</returns>
    public static WorldChurn? Between(WorldSnapshot previous, WorldSnapshot current)
    {
        var interval = current.CapturedAt - previous.CapturedAt;
        if (interval <= TimeSpan.Zero)
        {
            return null;
        }

        var seconds = interval.TotalSeconds;
        var versions = previous.Archetypes.ToDictionary(archetype => archetype.Key, archetype => archetype.Version);
        var archetypes = new List<ArchetypeChurn>();
        var total = 0L;

        foreach (var archetype in current.Archetypes)
        {
            var changes = ChangesSince(versions, archetype);
            if (changes == 0)
            {
                continue;
            }

            total += changes;
            archetypes.Add(new ArchetypeChurn(archetype.Label, changes, changes / seconds));
        }

        archetypes.Sort((left, right) => right.Changes.CompareTo(left.Changes));
        return new WorldChurn(interval, total, total / seconds, archetypes);
    }

    /// <summary>
    ///     How many structural changes an archetype went through since the previous snapshot, identified by its key because positions can shift.
    /// </summary>
    private static long ChangesSince(Dictionary<string, long> previousVersions, ArchetypeSnapshot archetype)
    {
        if (!previousVersions.TryGetValue(archetype.Key, out var before) || before > archetype.Version)
        {
            // New archetype, or one that was removed and created again, so everything counts.
            return archetype.Version;
        }

        return archetype.Version - before;
    }
}
