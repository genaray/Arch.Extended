namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="ChunkSizeRule"/> class
///     checks the chunk sizes against the cache. Arch iterates chunk by chunk, so a chunk that fits into the L1 cache is read from memory only once per pass.
/// </summary>
public sealed class ChunkSizeRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ChunkSizeRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public ChunkSizeRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-CHUNK-SIZE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;
        var l1Bytes = _options.Topology.L1DataBytes;

        if (snapshot.BaseChunkSizeBytes > l1Bytes)
        {
            yield return new Finding(
                Id,
                FindingSeverity.Warning,
                "World",
                $"Chunks are {ByteFormatter.Format(snapshot.BaseChunkSizeBytes)}, more than the {ByteFormatter.Format(l1Bytes)} L1 data cache.",
                "Create the world with a chunk size that fits into L1, so a chunk stays cached while a query works on it.");
        }

        var oversized = snapshot.Archetypes
            .Where(archetype => archetype.EntityCount > 0
                                && snapshot.BaseChunkSizeBytes > 0
                                && archetype.ChunkSizeBytes > snapshot.BaseChunkSizeBytes)
            .OrderByDescending(archetype => archetype.ChunkSizeBytes)
            .ToArray();

        if (oversized.Length == 0)
        {
            yield break;
        }

        var examples = string.Join("; ", oversized.Take(RuleText.ExampleCount).Select(archetype =>
            $"[{archetype.Label}] {ByteFormatter.Format(archetype.ChunkSizeBytes)} chunks for {archetype.BytesPerEntity} B per entity"));

        yield return new Finding(
            Id,
            FindingSeverity.Info,
            "World",
            $"{oversized.Length} {RuleText.Plural(oversized.Length, "archetype", "archetypes")} had to grow chunks beyond the base size of {ByteFormatter.Format(snapshot.BaseChunkSizeBytes)}, for example {examples}.",
            "The components of these archetypes are large. Split them so the chunks fit into L1 again.");
    }
}
