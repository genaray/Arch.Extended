namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="ExcessChunksRule"/> class
///     reports archetypes that keep far more chunks than their entities need. Arch does not give chunks back when entities are destroyed,
///     so a world that once held many entities, for example in a level that was left, keeps the memory.
/// </summary>
public sealed class ExcessChunksRule : IAdvisorRule
{
    private const int WarningFactor = 8;

    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ExcessChunksRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public ExcessChunksRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-EXCESS-CHUNKS";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var excess = context.Snapshot.Archetypes
            .Select(archetype => (Archetype: archetype, Bytes: ExcessBytes(archetype)))
            .Where(item => item.Bytes >= _options.SignificantBytes)
            .OrderByDescending(item => item.Bytes)
            .ToArray();

        if (excess.Length == 0)
        {
            yield break;
        }

        var total = excess.Sum(item => item.Bytes);
        var examples = string.Join("; ", excess.Take(RuleText.ExampleCount).Select(item => $"[{item.Archetype.Label}] {SpareChunks(item.Archetype)} spare of {item.Archetype.ChunkCount}"));

        yield return new Finding(
            Id,
            total >= _options.SignificantBytes * WarningFactor ? FindingSeverity.Warning : FindingSeverity.Info,
            "World",
            $"{excess.Length} {RuleText.Plural(excess.Length, "archetype keeps", "archetypes keep")} chunks that no entity needs anymore and hold {ByteFormatter.Format(total)}, for example {examples}.",
            "Arch does not give chunks back when entities are destroyed. Call World.TrimExcess() when a lot of entities were destroyed for good, for example when a level is left.");
    }

    /// <summary>
    ///     The chunks that would be empty if the entities were packed into as few chunks as possible.
    /// </summary>
    private static int SpareChunks(ArchetypeSnapshot archetype)
    {
        if (archetype.EntitiesPerChunk <= 0)
        {
            return 0;
        }

        var needed = (archetype.EntityCount + archetype.EntitiesPerChunk - 1) / archetype.EntitiesPerChunk;
        return Math.Max(0, archetype.ChunkCount - needed);
    }

    /// <summary>
    ///     The bytes of the spare chunks of an archetype, zero if there are fewer than <see cref="AdvisorOptions.ExcessChunks"/> of them.
    /// </summary>
    private long ExcessBytes(ArchetypeSnapshot archetype)
    {
        var spare = SpareChunks(archetype);
        return spare >= _options.ExcessChunks ? (long)spare * archetype.ChunkSizeBytes : 0;
    }
}
